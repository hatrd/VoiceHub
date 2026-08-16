using System.Globalization;
using System.Speech.AudioFormat;
using System.Speech.Recognition;
using NAudio.Wave;
using VoiceHub.Configuration;
using VoiceHub.Core;

namespace VoiceHub.Plugins.Asr;

public sealed class WindowsAsrPlugin : IAsrPlugin, IAsrInputControl
{
    private readonly AsrOptions _options;
    private readonly object _sync = new();
    private WaveInEvent? _waveIn;
    private SpeechRecognitionEngine? _engine;
    private PcmBufferedReadStream? _audioStream;
    private bool _recognitionStarted;
    private bool _inputEnabled;
    private bool _disposed;

    public WindowsAsrPlugin(AsrOptions options)
    {
        _options = options;
        _inputEnabled = options.StartsInputEnabled;
    }

    public string Id => "windows";
    public event EventHandler<AsrResult>? ResultProduced;

    public bool InputEnabled
    {
        get { lock (_sync) return _inputEnabled; }
    }

    public void SetInputEnabled(bool enabled)
    {
        lock (_sync)
        {
            _inputEnabled = enabled;
            if (!enabled) _audioStream?.Clear();
        }
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_sync)
        {
            if (_waveIn is not null || _engine is not null)
            {
                return Task.CompletedTask;
            }

            var deviceNumber = AudioDeviceResolver.Resolve(_options.MicrophoneDeviceId);
            SpeechRecognitionEngine? engine = null;
            PcmBufferedReadStream? audioStream = null;
            WaveInEvent? waveIn = null;

            try
            {
                var info = SelectRecognizerInfo();
                engine = info is null ? new SpeechRecognitionEngine() : new SpeechRecognitionEngine(info);
                audioStream = new PcmBufferedReadStream();
                engine.SpeechRecognized += EngineSpeechRecognized;
                engine.RecognizeCompleted += EngineRecognizeCompleted;
                engine.AudioSignalProblemOccurred += EngineAudioSignalProblemOccurred;
                engine.LoadGrammar(new DictationGrammar());
                engine.SetInputToAudioStream(
                    audioStream,
                    new SpeechAudioFormatInfo(EncodingFormat.Pcm, 16000, 16, 1, 32000, 2, null));

                waveIn = new WaveInEvent
                {
                    DeviceNumber = deviceNumber,
                    WaveFormat = new WaveFormat(16000, 16, 1),
                    BufferMilliseconds = Math.Clamp(_options.BufferMilliseconds, 40, 500),
                };
                waveIn.DataAvailable += WaveInDataAvailable;
                waveIn.RecordingStopped += WaveInRecordingStopped;
                waveIn.StartRecording();
                engine.RecognizeAsync(RecognizeMode.Multiple);

                _engine = engine;
                _audioStream = audioStream;
                _waveIn = waveIn;
                _recognitionStarted = true;
                RuntimeLog.Info($"Windows ASR started. recognizer={engine.RecognizerInfo?.Culture.Name ?? "unknown"}");
            }
            catch
            {
                Cleanup(engine, audioStream, waveIn);
                throw;
            }
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        SpeechRecognitionEngine? engine;
        PcmBufferedReadStream? stream;
        WaveInEvent? waveIn;
        var stopRecognition = false;

        lock (_sync)
        {
            engine = _engine;
            stream = _audioStream;
            waveIn = _waveIn;
            stopRecognition = _recognitionStarted;
            _engine = null;
            _audioStream = null;
            _waveIn = null;
            _recognitionStarted = false;
        }

        if (waveIn is not null)
        {
            try { waveIn.StopRecording(); } catch { }
            waveIn.DataAvailable -= WaveInDataAvailable;
            waveIn.RecordingStopped -= WaveInRecordingStopped;
            waveIn.Dispose();
        }

        if (engine is not null)
        {
            engine.SpeechRecognized -= EngineSpeechRecognized;
            engine.RecognizeCompleted -= EngineRecognizeCompleted;
            engine.AudioSignalProblemOccurred -= EngineAudioSignalProblemOccurred;
            stream?.Complete();
            if (stopRecognition)
            {
                try { engine.RecognizeAsyncCancel(); } catch { }
                try { engine.RecognizeAsyncStop(); } catch { }
            }
            engine.Dispose();
        }

        stream?.Dispose();
        return Task.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        await StopAsync(CancellationToken.None);
    }

    private void WaveInDataAvailable(object? sender, WaveInEventArgs e)
    {
        lock (_sync)
        {
            if (_inputEnabled) _audioStream?.Write(e.Buffer, 0, e.BytesRecorded);
        }
    }

    private void WaveInRecordingStopped(object? sender, StoppedEventArgs e)
    {
        lock (_sync)
        {
            _audioStream?.Complete();
        }
        if (e.Exception is not null)
        {
            RuntimeLog.Error("Windows ASR recording stopped with an error.", e.Exception);
        }
    }

    private void EngineSpeechRecognized(object? sender, SpeechRecognizedEventArgs e)
    {
        lock (_sync)
        {
            if (!_inputEnabled) return;
        }
        var text = e.Result?.Text?.Trim();
        if (!string.IsNullOrWhiteSpace(text))
        {
            ResultProduced?.Invoke(this, new AsrResult(text, Id, AsrResultKind.Final, DateTimeOffset.UtcNow));
        }
    }

    private void EngineRecognizeCompleted(object? sender, RecognizeCompletedEventArgs e)
    {
        lock (_sync) { _recognitionStarted = false; }
        if (e.Error is not null)
        {
            RuntimeLog.Error("Windows ASR recognition completed with an error.", e.Error);
        }
    }

    private static void EngineAudioSignalProblemOccurred(object? sender, AudioSignalProblemOccurredEventArgs e)
    {
        RuntimeLog.Warn($"Windows ASR audio signal problem: {e.AudioSignalProblem}");
    }

    private static RecognizerInfo? SelectRecognizerInfo()
    {
        try
        {
            var installed = SpeechRecognitionEngine.InstalledRecognizers().ToList();
            if (installed.Count == 0) return null;
            var culture = CultureInfo.CurrentUICulture;
            return installed.FirstOrDefault(x => string.Equals(x.Culture.Name, culture.Name, StringComparison.OrdinalIgnoreCase))
                ?? installed.FirstOrDefault(x => string.Equals(x.Culture.TwoLetterISOLanguageName, culture.TwoLetterISOLanguageName, StringComparison.OrdinalIgnoreCase))
                ?? installed[0];
        }
        catch
        {
            return null;
        }
    }

    private static void Cleanup(SpeechRecognitionEngine? engine, PcmBufferedReadStream? stream, WaveInEvent? waveIn)
    {
        try
        {
            if (waveIn is not null)
            {
                waveIn.Dispose();
            }
        }
        catch { }
        try { engine?.Dispose(); } catch { }
        try { stream?.Dispose(); } catch { }
    }

    private sealed class PcmBufferedReadStream : Stream
    {
        private readonly Queue<byte> _queue = new();
        private readonly object _sync = new();
        private readonly AutoResetEvent _dataSignal = new(false);
        private bool _completed;
        private bool _disposed;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }

        public override int Read(byte[] buffer, int offset, int count)
        {
            while (true)
            {
                lock (_sync)
                {
                    if (_disposed) return 0;
                    var available = Math.Min(count, _queue.Count);
                    if (available > 0)
                    {
                        for (var i = 0; i < available; i++) buffer[offset + i] = _queue.Dequeue();
                        return available;
                    }
                    if (_completed) return 0;
                }
                _dataSignal.WaitOne(120);
            }
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            if (buffer is null || count <= 0) return;
            lock (_sync)
            {
                if (_disposed || _completed) return;
                for (var i = 0; i < count; i++) _queue.Enqueue(buffer[offset + i]);
            }
            _dataSignal.Set();
        }

        public void Complete()
        {
            lock (_sync) { _completed = true; }
            _dataSignal.Set();
        }

        public void Clear()
        {
            lock (_sync) { _queue.Clear(); }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                lock (_sync)
                {
                    _disposed = true;
                    _completed = true;
                    _queue.Clear();
                }
                _dataSignal.Set();
                _dataSignal.Dispose();
            }
            base.Dispose(disposing);
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
