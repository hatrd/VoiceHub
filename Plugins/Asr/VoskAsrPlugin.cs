using Newtonsoft.Json.Linq;
using NAudio.Wave;
using Vosk;
using VoiceHub.Configuration;
using VoiceHub.Core;

namespace VoiceHub.Plugins.Asr;

public sealed class VoskAsrPlugin : IAsrPlugin, IAsrInputControl
{
    private readonly AsrOptions _options;
    private readonly object _sync = new();
    private Model? _model;
    private VoskRecognizer? _recognizer;
    private WaveInEvent? _waveIn;
    private string _loadedModelPath = string.Empty;
    private bool _inputEnabled;
    private bool _disposed;

    public VoskAsrPlugin(AsrOptions options)
    {
        _options = options;
        _inputEnabled = options.StartsInputEnabled;
    }

    public string Id => "vosk";
    public event EventHandler<AsrResult>? ResultProduced;

    public bool InputEnabled
    {
        get { lock (_sync) return _inputEnabled; }
    }

    public void SetInputEnabled(bool enabled)
    {
        lock (_sync) { _inputEnabled = enabled; }
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_sync)
        {
            if (_waveIn is not null) return Task.CompletedTask;
            var modelPath = (_options.VoskModelPath ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(modelPath) || !Directory.Exists(modelPath))
            {
                throw new InvalidOperationException("Vosk model directory does not exist.");
            }

            if (_model is null || !string.Equals(_loadedModelPath, modelPath, StringComparison.OrdinalIgnoreCase))
            {
                _recognizer?.Dispose();
                _model?.Dispose();
                _model = new Model(modelPath);
                _loadedModelPath = modelPath;
            }

            var deviceNumber = AudioDeviceResolver.Resolve(_options.MicrophoneDeviceId);
            _recognizer?.Dispose();
            _recognizer = new VoskRecognizer(_model, 16000.0f);
            _waveIn = new WaveInEvent
            {
                DeviceNumber = deviceNumber,
                WaveFormat = new WaveFormat(16000, 1),
                BufferMilliseconds = Math.Clamp(_options.BufferMilliseconds, 40, 500),
            };
            _waveIn.DataAvailable += WaveInDataAvailable;
            _waveIn.RecordingStopped += WaveInRecordingStopped;
            _waveIn.StartRecording();
            RuntimeLog.Info($"Vosk ASR started. model={modelPath}");
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        WaveInEvent? waveIn;
        lock (_sync)
        {
            waveIn = _waveIn;
            _waveIn = null;
        }

        if (waveIn is not null)
        {
            try { waveIn.StopRecording(); } catch { }
            waveIn.DataAvailable -= WaveInDataAvailable;
            waveIn.RecordingStopped -= WaveInRecordingStopped;
            waveIn.Dispose();
        }

        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        if (_disposed) return ValueTask.CompletedTask;
        _disposed = true;
        StopAsync(CancellationToken.None).GetAwaiter().GetResult();
        lock (_sync)
        {
            _recognizer?.Dispose();
            _model?.Dispose();
            _recognizer = null;
            _model = null;
        }
        return ValueTask.CompletedTask;
    }

    private void WaveInDataAvailable(object? sender, WaveInEventArgs e)
    {
        lock (_sync)
        {
            if (!_inputEnabled || _recognizer is null) return;
            try
            {
                if (_recognizer.AcceptWaveform(e.Buffer, e.BytesRecorded))
                {
                    EmitJson(_recognizer.Result());
                }
            }
            catch (Exception ex)
            {
                RuntimeLog.Error("Vosk audio callback failed.", ex);
            }
        }
    }

    private void WaveInRecordingStopped(object? sender, StoppedEventArgs e)
    {
        lock (_sync)
        {
            if (_recognizer is not null)
            {
                try { EmitJson(_recognizer.FinalResult()); } catch { }
            }
        }
        if (e.Exception is not null) RuntimeLog.Error("Vosk recording stopped with an error.", e.Exception);
    }

    private void EmitJson(string json)
    {
        try
        {
            lock (_sync)
            {
                if (!_inputEnabled) return;
            }
            var text = JObject.Parse(json)["text"]?.ToString()?.Trim();
            if (!string.IsNullOrWhiteSpace(text))
            {
                ResultProduced?.Invoke(this, new AsrResult(text, Id, AsrResultKind.Final, DateTimeOffset.UtcNow));
            }
        }
        catch (Exception ex)
        {
            RuntimeLog.Warn($"Vosk result payload was invalid: {ex.Message}");
        }
    }
}
