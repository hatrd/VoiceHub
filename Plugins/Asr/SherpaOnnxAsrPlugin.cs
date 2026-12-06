using NAudio.Wave;
using System.Text;
using SherpaOnnx;
using VoiceHub.Configuration;
using VoiceHub.Core;

namespace VoiceHub.Plugins.Asr;

public sealed class SherpaOnnxAsrPlugin : IAsrPlugin, IAsrInputControl, IAsrSampleSessionControl
{
    private static readonly string[] BundledRoots =
    {
        Path.Combine(AppContext.BaseDirectory, "models", "sherpa-default"),
        Path.Combine(AppContext.BaseDirectory, "tools", "sherpa-default"),
    };

    private readonly AsrOptions _options;
    private readonly object _sync = new();
    private OnlineRecognizer? _recognizer;
    private OnlineStream? _stream;
    private WaveInEvent? _waveIn;
    private string _loadedModelPath = string.Empty;
    private string _loadedProvider = "cpu";
    private int _loadedThreads;
    private string _loadedDecoding = string.Empty;
    private string[] _loadedHotwords = [];
    private decimal _loadedHotwordScore;
    private SherpaSampleSession? _samples;
    private SherpaSampleSession? _nextSamples;
    private Task _previousSampleWrites = Task.CompletedTask;
    private string _lastText = string.Empty;
    private bool _inputEnabled;
    private bool _flushingRelease;
    private bool _disposed;

    public SherpaOnnxAsrPlugin(AsrOptions options)
    {
        _options = options;
        _inputEnabled = options.StartsInputEnabled;
    }

    public string Id => "sherpa-onnx";
    public event EventHandler<AsrResult>? ResultProduced;

    public bool StartNewSampleSession()
    {
        lock (_sync)
        {
            if (_samples is null) return false;
            _nextSamples ??= SherpaSampleSession.Open(_options, _loadedModelPath, _loadedDecoding, _loadedHotwords);
            if (_nextSamples is null) return false;
            if (!_inputEnabled) SwitchSampleSession();
            return true;
        }
    }

    private void SwitchSampleSession()
    {
        if (_nextSamples is null) return;
        var closing = _samples!.CloseAsync();
        _previousSampleWrites = _previousSampleWrites.IsCompleted ? closing : Task.WhenAll(_previousSampleWrites, closing);
        _samples = _nextSamples;
        _nextSamples = null;
        if (_inputEnabled) _samples.BeginActivation();
    }

    public bool InputEnabled
    {
        get { lock (_sync) return _inputEnabled; }
    }

    public void SetInputEnabled(bool enabled)
    {
        lock (_sync)
        {
            if (_inputEnabled == enabled) return;

            if (!enabled)
            {
                // Stop accepting new real audio, then drain the online stream with synthetic silence.
                _inputEnabled = false;
                _flushingRelease = true;
                try { FlushReleasedInput(); }
                finally { _flushingRelease = false; SwitchSampleSession(); }
                return;
            }

            _inputEnabled = enabled;
            _samples?.BeginActivation();
            if (_recognizer is not null && _stream is not null)
            {
                ResetInputStream();
            }
        }
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_sync)
        {
            if (_waveIn is not null) return Task.CompletedTask;
            var modelPath = ResolveModelDirectory(_options.SherpaModelPath);
            if (string.IsNullOrWhiteSpace(modelPath))
            {
                throw new InvalidOperationException("Sherpa-ONNX model directory does not exist.");
            }

            EnsureRecognizer(modelPath);
            _lastText = string.Empty;
            var deviceNumber = AudioDeviceResolver.Resolve(_options.MicrophoneDeviceId);
            _waveIn = new WaveInEvent
            {
                DeviceNumber = deviceNumber,
                WaveFormat = new WaveFormat(16000, 16, 1),
                BufferMilliseconds = Math.Clamp(_options.BufferMilliseconds, 40, 500),
            };
            _waveIn.DataAvailable += WaveInDataAvailable;
            _waveIn.RecordingStopped += WaveInRecordingStopped;
            _samples = SherpaSampleSession.Open(_options, modelPath, _loadedDecoding, _loadedHotwords);
            if (_inputEnabled) _samples?.BeginActivation();
            _waveIn.StartRecording();
            RuntimeLog.Info($"Sherpa-ONNX ASR started. model={modelPath}, provider={_loadedProvider}, threads={_loadedThreads}");
        }

        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        WaveInEvent? waveIn;
        Task sampleWrites;
        lock (_sync)
        {
            waveIn = _waveIn;
            _waveIn = null;
            if (_recognizer is not null && _stream is not null)
            {
                EmitFinalIfAny("stop");
                _recognizer.Reset(_stream);
            }
            _lastText = string.Empty;
            sampleWrites = Task.WhenAll(_previousSampleWrites, _samples?.CloseAsync() ?? Task.CompletedTask,
                _nextSamples?.CloseAsync() ?? Task.CompletedTask);
            _samples = null;
            _nextSamples = null;
        }

        if (waveIn is not null)
        {
            try { waveIn.StopRecording(); } catch { }
            waveIn.DataAvailable -= WaveInDataAvailable;
            waveIn.RecordingStopped -= WaveInRecordingStopped;
            waveIn.Dispose();
        }
        await sampleWrites.ConfigureAwait(false);
    }

    public ValueTask DisposeAsync()
    {
        if (_disposed) return ValueTask.CompletedTask;
        _disposed = true;
        StopAsync(CancellationToken.None).GetAwaiter().GetResult();
        lock (_sync)
        {
            _stream?.Dispose();
            _recognizer?.Dispose();
            _stream = null;
            _recognizer = null;
        }
        return ValueTask.CompletedTask;
    }

    private void WaveInDataAvailable(object? sender, WaveInEventArgs e)
    {
        lock (_sync)
        {
            if (sender != _waveIn || !_inputEnabled || _recognizer is null || _stream is null) return;
            try
            {
                var sampleCount = e.BytesRecorded / 2;
                if (sampleCount <= 0) return;
                var samples = new float[sampleCount];
                for (var i = 0; i < sampleCount; i++)
                {
                    var value = (short)(e.Buffer[i * 2] | (e.Buffer[i * 2 + 1] << 8));
                    samples[i] = value / 32768.0f;
                }

                _samples?.Append(e.Buffer, e.BytesRecorded);
                ProcessSamples(samples);
            }
            catch (Exception ex)
            {
                RuntimeLog.Error("Sherpa-ONNX audio callback failed.", ex);
            }
        }
    }

    private void WaveInRecordingStopped(object? sender, StoppedEventArgs e)
    {
        lock (_sync)
        {
            if (sender != _waveIn) return;
            EmitFinalIfAny("recordingStopped");
            if (_recognizer is not null && _stream is not null) _recognizer.Reset(_stream);
            _lastText = string.Empty;
        }
        if (e.Exception is not null) RuntimeLog.Error("Sherpa-ONNX recording stopped with an error.", e.Exception);
    }

    private void EmitFinalIfAny(string boundary)
    {
        if (!_inputEnabled && !_flushingRelease) return;
        _samples?.Finish(_lastText, boundary);
        if (string.IsNullOrWhiteSpace(_lastText)) return;
        var text = _lastText;
        _lastText = string.Empty;
        ResultProduced?.Invoke(this, new AsrResult(text, Id, AsrResultKind.Final, DateTimeOffset.UtcNow));
    }

    private void FlushReleasedInput()
    {
        if (_recognizer is null || _stream is null)
        {
            _lastText = string.Empty;
            return;
        }

        // Endpoint detection needs trailing silence. Feed it faster than real time so release stays responsive.
        var silence = new float[1600]; // 100 ms at 16 kHz
        var endpointReached = false;
        for (var index = 0; index < 20; index++)
        {
            endpointReached = ProcessSamples(silence);
            if (endpointReached) break;
        }

        if (!endpointReached) EmitFinalIfAny("release");
        ResetInputStream();
    }

    private bool ProcessSamples(float[] samples)
    {
        if (_recognizer is null || _stream is null) return false;

        _stream.AcceptWaveform(16000, samples);
        while (_recognizer.IsReady(_stream)) _recognizer.Decode(_stream);

        var text = _recognizer.GetResult(_stream).Text?.Trim();
        if (!string.IsNullOrWhiteSpace(text)) _lastText = text;
        if (!_recognizer.IsEndpoint(_stream)) return false;

        EmitFinalIfAny(_flushingRelease ? "release" : "endpoint");
        ResetInputStream();
        if (AsrActivationModes.IsAlways(_options.ActivationMode)) SwitchSampleSession();
        return true;
    }

    private void ResetInputStream()
    {
        if (_recognizer is not null && _stream is not null) _recognizer.Reset(_stream);
        _lastText = string.Empty;
    }

    private void EnsureRecognizer(string modelPath)
    {
        var paths = ResolveModelPaths(modelPath);
        var hotwords = SelectHotwords(paths);
        var provider = NormalizeProvider(_options.SherpaProvider);
        var decoding = hotwords.Length > 0 || _options.SherpaDecodingMethod == "modified_beam_search"
            ? "modified_beam_search"
            : "greedy_search";
        var threads = Math.Clamp(_options.SherpaNumThreads, 1, 16);
        var recreate = _recognizer is null || _stream is null ||
            !string.Equals(_loadedModelPath, modelPath, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(_loadedProvider, provider, StringComparison.OrdinalIgnoreCase) ||
            _loadedThreads != threads ||
            !_loadedHotwords.SequenceEqual(hotwords) ||
            _loadedHotwordScore != _options.SherpaHotwordScore ||
            !string.Equals(_loadedDecoding, decoding, StringComparison.OrdinalIgnoreCase);

        if (!recreate)
        {
            _recognizer!.Reset(_stream!);
            _lastText = string.Empty;
            return;
        }

        var config = new OnlineRecognizerConfig();
        config.FeatConfig.SampleRate = 16000;
        config.FeatConfig.FeatureDim = 80;
        if (paths.IsTransducer)
        {
            config.ModelConfig.Transducer.Encoder = paths.Encoder;
            config.ModelConfig.Transducer.Decoder = paths.Decoder;
            config.ModelConfig.Transducer.Joiner = paths.Joiner;
        }
        else
        {
            config.ModelConfig.Paraformer.Encoder = paths.ParaformerEncoder;
            config.ModelConfig.Paraformer.Decoder = paths.ParaformerDecoder;
        }
        config.ModelConfig.Tokens = paths.Tokens;
        config.ModelConfig.Provider = provider;
        config.ModelConfig.NumThreads = threads;
        config.DecodingMethod = decoding;
        config.MaxActivePaths = 4;
        config.EnableEndpoint = 1;
        config.Rule1MinTrailingSilence = 0.8F;
        config.Rule2MinTrailingSilence = 0.35F;
        config.Rule3MinUtteranceLength = 10.0F;

        var recognizer = CreateRecognizer(config, hotwords, (float)_options.SherpaHotwordScore);
        OnlineStream stream;
        try { stream = recognizer.CreateStream(); }
        catch { recognizer.Dispose(); throw; }
        _stream?.Dispose();
        _recognizer?.Dispose();
        _recognizer = recognizer;
        _stream = stream;
        _loadedModelPath = modelPath;
        _loadedProvider = provider;
        _loadedThreads = threads;
        _loadedDecoding = decoding;
        _loadedHotwords = hotwords;
        _loadedHotwordScore = _options.SherpaHotwordScore;
        _lastText = string.Empty;
    }

    private string[] SelectHotwords(SherpaModelPaths paths)
    {
        if (_options.SherpaHotwords.Length == 0) return [];
        if (!paths.IsTransducer)
        {
            RuntimeLog.Warn("当前 Sherpa 模型不支持 Transducer 热词。");
            return [];
        }

        var tokens = File.ReadLines(paths.Tokens)
            .Select(line => line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault())
            .ToHashSet(StringComparer.Ordinal);
        var accepted = new List<string>();
        foreach (var word in _options.SherpaHotwords)
        {
            // Native cjkchar biasing looks up each character in the token table.
            if (word.EnumerateRunes().All(rune => !Rune.IsWhiteSpace(rune) && tokens.Contains(rune.ToString()))
                && word.IndexOfAny([':', '#']) < 0)
                accepted.Add(word);
            else
                RuntimeLog.Warn($"热词未载入（含空格、保留符号或模型字表外字符）：{word}");
        }
        return accepted.ToArray();
    }

    private static OnlineRecognizer CreateRecognizer(OnlineRecognizerConfig config, string[] hotwords, float score)
    {
        if (hotwords.Length == 0) return new OnlineRecognizer(config);
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllLines(path, hotwords, new UTF8Encoding(false));
            config.ModelConfig.ModelingUnit = "cjkchar";
            config.HotwordsFile = path;
            config.HotwordsScore = score;
            var recognizer = new OnlineRecognizer(config);
            RuntimeLog.Info($"已载入 {hotwords.Length} 个中文热词，解码方式为 modified_beam_search。");
            return recognizer;
        }
        finally { File.Delete(path); }
    }

    private static string? ResolveModelDirectory(string? configuredPath)
    {
        var configured = (configuredPath ?? string.Empty).Trim();
        if (!string.IsNullOrWhiteSpace(configured) && Directory.Exists(configured)) return configured;
        foreach (var root in BundledRoots)
        {
            var found = FindModelDirectory(root);
            if (found is not null) return found;
        }
        return null;
    }

    private static string? FindModelDirectory(string root)
    {
        if (!Directory.Exists(root)) return null;
        var dirs = new[] { root }.Concat(Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories));
        foreach (var dir in dirs)
        {
            if (Directory.EnumerateFiles(dir, "tokens.txt", SearchOption.TopDirectoryOnly).Any() &&
                Directory.EnumerateFiles(dir, "*.onnx", SearchOption.TopDirectoryOnly).Any()) return dir;
        }
        return null;
    }

    private static SherpaModelPaths ResolveModelPaths(string modelDir)
    {
        var tokens = Directory.EnumerateFiles(modelDir, "tokens.txt", SearchOption.AllDirectories).FirstOrDefault()
            ?? throw new InvalidOperationException("Sherpa-ONNX model is missing tokens.txt.");
        var onnxFiles = Directory.EnumerateFiles(modelDir, "*.onnx", SearchOption.AllDirectories).ToList();
        if (onnxFiles.Count == 0) throw new InvalidOperationException("Sherpa-ONNX model contains no ONNX files.");
        static string Name(string path) => Path.GetFileNameWithoutExtension(path).ToLowerInvariant();

        var encoder = onnxFiles.FirstOrDefault(x => Name(x).Contains("encoder", StringComparison.Ordinal));
        var decoder = onnxFiles.FirstOrDefault(x => Name(x).Contains("decoder", StringComparison.Ordinal));
        var joiner = onnxFiles.FirstOrDefault(x => Name(x).Contains("joiner", StringComparison.Ordinal));
        if (joiner is not null)
        {
            if (encoder is null || decoder is null) throw new InvalidOperationException("Transducer model is missing encoder/decoder/joiner.");
            return new SherpaModelPaths(tokens, true, encoder, decoder, joiner, string.Empty, string.Empty);
        }
        if (encoder is null || decoder is null) throw new InvalidOperationException("Sherpa-ONNX model is missing encoder/decoder files.");
        return new SherpaModelPaths(tokens, false, string.Empty, string.Empty, string.Empty, encoder, decoder);
    }

    private static string NormalizeProvider(string? provider) => (provider ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        "cuda" => "cuda",
        "dml" => "dml",
        _ => "cpu",
    };

    private sealed record SherpaModelPaths(
        string Tokens,
        bool IsTransducer,
        string Encoder,
        string Decoder,
        string Joiner,
        string ParaformerEncoder,
        string ParaformerDecoder);
}
