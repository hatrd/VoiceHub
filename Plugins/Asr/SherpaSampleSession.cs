using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading.Channels;
using NAudio.Wave;
using VoiceHub.Configuration;
using VoiceHub.Core;

namespace VoiceHub.Plugins.Asr;

internal sealed class SherpaSampleSession
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };
    private readonly string _directory;
    private readonly Channel<Sample> _queue = Channel.CreateBounded<Sample>(16);
    private readonly Task _writer;
    private readonly MemoryStream _pcm = new();
    private int _activation;
    private int _sequence;
    private DateTimeOffset _startedAt;

    private SherpaSampleSession(string directory)
    {
        _directory = directory;
        _writer = Task.Run(WriteSamplesAsync);
    }

    public static SherpaSampleSession? Open(AsrOptions options, string model, string decoding, string[] hotwords)
    {
        if (!options.SaveSherpaSamples) return null;
        try
        {
            var now = DateTimeOffset.Now;
            var directory = Path.Combine(Path.GetFullPath(options.SampleDirectory, AppContext.BaseDirectory),
                $"{now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}");
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "session.json"), JsonSerializer.Serialize(new
            {
                startedAt = now, engine = "sherpa-onnx", model, decoding, hotwords,
                requestedHotwords = options.SherpaHotwords, hotwordScore = options.SherpaHotwordScore,
                microphoneDeviceId = options.MicrophoneDeviceId,
                activationMode = options.ActivationMode, bufferMilliseconds = options.BufferMilliseconds,
                provider = options.SherpaProvider, sampleRate = 16000,
            }, Json));
            RuntimeLog.Info($"直播复盘目录：{directory}");
            return new SherpaSampleSession(directory);
        }
        catch (Exception ex)
        {
            RuntimeLog.Error("直播样本目录创建失败。", ex);
            return null;
        }
    }

    public void BeginActivation() => _activation++;

    public void Append(byte[] buffer, int count)
    {
        if (_pcm.Length == 0) _startedAt = DateTimeOffset.Now.AddSeconds(-count / 32000d);
        _pcm.Write(buffer, 0, count);
    }

    public void Finish(string recognizedText, string boundary)
    {
        if (_pcm.Length == 0) return;
        var sample = new Sample(++_sequence, _activation, _startedAt, _pcm.ToArray(), recognizedText, boundary);
        _pcm.SetLength(0);
        if (!_queue.Writer.TryWrite(sample))
            RuntimeLog.Warn($"直播样本写入队列已满，第 {sample.Sequence} 段未保存。");
    }

    public Task CloseAsync()
    {
        _queue.Writer.TryComplete();
        return _writer;
    }

    private async Task WriteSamplesAsync()
    {
        await foreach (var sample in _queue.Reader.ReadAllAsync())
        {
            var stem = Path.Combine(_directory, sample.Sequence.ToString("D6"));
            try
            {
                using (var wav = new WaveFileWriter(stem + ".wav.tmp", new WaveFormat(16000, 16, 1)))
                    wav.Write(sample.Pcm, 0, sample.Pcm.Length);
                File.Move(stem + ".wav.tmp", stem + ".wav");
                File.WriteAllText(stem + ".json.tmp", JsonSerializer.Serialize(new
                {
                    audioFile = Path.GetFileName(stem) + ".wav", activation = sample.Activation,
                    startedAt = sample.StartedAt, durationMs = sample.Pcm.Length / 32d,
                    boundary = sample.Boundary, recognizedText = sample.Text, correctedText = (string?)null,
                }, Json));
                File.Move(stem + ".json.tmp", stem + ".json");
            }
            catch (Exception ex)
            {
                RuntimeLog.Error($"直播样本 {stem} 写入失败。", ex);
            }
        }
    }

    private sealed record Sample(int Sequence, int Activation, DateTimeOffset StartedAt,
        byte[] Pcm, string Text, string Boundary);
}
