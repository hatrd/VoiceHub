using System.Text.Json.Serialization;

namespace VoiceHub.Configuration;

public sealed class VoiceHubOptions
{
    public AsrOptions Asr { get; set; } = new();
    public OutputOptions Outputs { get; set; } = new();
    public SchedulerOptions Scheduler { get; set; } = new();
    public Dictionary<string, ManagedProgramOptions> ManagedPrograms { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public void Normalize()
    {
        Asr ??= new AsrOptions();
        Outputs ??= new OutputOptions();
        Scheduler ??= new SchedulerOptions();
        ManagedPrograms ??= new Dictionary<string, ManagedProgramOptions>(StringComparer.OrdinalIgnoreCase);
        Asr.Engine = string.IsNullOrWhiteSpace(Asr.Engine) ? "sherpa-onnx" : Asr.Engine.Trim().ToLowerInvariant();
        Asr.MicrophoneDeviceId = string.IsNullOrWhiteSpace(Asr.MicrophoneDeviceId) ? "default" : Asr.MicrophoneDeviceId.Trim();
        Asr.ActivationMode = AsrActivationModes.Normalize(Asr.ActivationMode);
        Asr.ActivationKey = string.IsNullOrWhiteSpace(Asr.ActivationKey) ? "=" : Asr.ActivationKey.Trim();
        Asr.SherpaProvider = NormalizeProvider(Asr.SherpaProvider);
        Asr.SherpaDecodingMethod = Asr.SherpaDecodingMethod == "modified_beam_search"
            ? "modified_beam_search"
            : "greedy_search";
        Asr.SherpaNumThreads = Math.Clamp(Asr.SherpaNumThreads, 1, 16);
        Asr.BufferMilliseconds = Math.Clamp(Asr.BufferMilliseconds, 40, 500);
        Asr.SherpaHotwordScore = Math.Clamp(Asr.SherpaHotwordScore, 0.1m, 10m);
        Asr.SherpaHotwords = (Asr.SherpaHotwords ?? [])
            .Where(word => !string.IsNullOrWhiteSpace(word))
            .Select(word => word.Trim()).Distinct(StringComparer.Ordinal).ToArray();
        Asr.SampleDirectory = string.IsNullOrWhiteSpace(Asr.SampleDirectory)
            ? AsrOptions.DefaultSampleDirectory : Asr.SampleDirectory.Trim();

        Outputs.BiliVoice ??= new BiliVoiceOptions();
        Outputs.EchoLive ??= new EchoLiveOptions();
        Outputs.BiliVoice.EnqueueUrl = (Outputs.BiliVoice.EnqueueUrl ?? string.Empty).Trim();
        Outputs.BiliVoice.StatusWebSocketUrl = (Outputs.BiliVoice.StatusWebSocketUrl ?? string.Empty).Trim();
        Outputs.BiliVoice.Priority = string.Equals(Outputs.BiliVoice.Priority, "HIGH", StringComparison.OrdinalIgnoreCase)
            ? "HIGH"
            : "NORMAL";
        Outputs.BiliVoice.ConnectTimeoutSeconds = Math.Clamp(Outputs.BiliVoice.ConnectTimeoutSeconds, 1, 30);
        Outputs.BiliVoice.ReconnectDelaySeconds = Math.Clamp(Outputs.BiliVoice.ReconnectDelaySeconds, 1, 60);
        Outputs.EchoLive.WebSocketUrl = (Outputs.EchoLive.WebSocketUrl ?? string.Empty).Trim();
        Outputs.EchoLive.Username = (Outputs.EchoLive.Username ?? string.Empty).Trim();
        Outputs.EchoLive.ConnectTimeoutSeconds = Math.Clamp(Outputs.EchoLive.ConnectTimeoutSeconds, 1, 30);

        Scheduler.TtsStatusTimeoutSeconds = Math.Clamp(Scheduler.TtsStatusTimeoutSeconds, 5, 3600);
        Scheduler.MaxConcurrentDispatches = Math.Clamp(Scheduler.MaxConcurrentDispatches, 1, 8);

        ManagedPrograms = ManagedPrograms
            .Where(x => !string.IsNullOrWhiteSpace(x.Key) && x.Value is not null)
            .ToDictionary(
                x => x.Key.Trim(),
                x => NormalizeManagedProgram(x.Value),
                StringComparer.OrdinalIgnoreCase);
    }

    private static string NormalizeProvider(string? provider)
    {
        return (provider ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "cuda" => "cuda",
            "dml" => "dml",
            _ => "cpu",
        };
    }

    private static ManagedProgramOptions NormalizeManagedProgram(ManagedProgramOptions options)
    {
        options.FileName = (options.FileName ?? string.Empty).Trim();
        options.WorkingDirectory = (options.WorkingDirectory ?? string.Empty).Trim();
        options.Arguments = (options.Arguments ?? string.Empty).Trim();
        options.ProcessName = (options.ProcessName ?? string.Empty).Trim();
        options.StartupDelaySeconds = Math.Clamp(options.StartupDelaySeconds, 0, 120);
        options.WindowStyle = (options.WindowStyle ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "hidden" => "hidden",
            "minimized" => "minimized",
            "maximized" => "maximized",
            _ => "normal",
        };
        return options;
    }
}

public sealed class AsrOptions
{
    public string Engine { get; set; } = "sherpa-onnx";
    public string MicrophoneDeviceId { get; set; } = "default";
    public string ActivationMode { get; set; } = AsrActivationModes.Hold;
    public string ActivationKey { get; set; } = "=";
    public string VoskModelPath { get; set; } = string.Empty;
    public string SherpaModelPath { get; set; } = string.Empty;
    public string SherpaProvider { get; set; } = "cpu";
    public int SherpaNumThreads { get; set; } = 2;
    public string SherpaDecodingMethod { get; set; } = "greedy_search";
    public string[] SherpaHotwords { get; set; } = [];
    public decimal SherpaHotwordScore { get; set; } = 1.5m;
    public bool SaveSherpaSamples { get; set; }
    public string SampleDirectory { get; set; } = DefaultSampleDirectory;
    public static string DefaultSampleDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VoiceHub", "Sessions");
    public int BufferMilliseconds { get; set; } = 80;

    [JsonIgnore]
    public bool StartsInputEnabled => AsrActivationModes.IsAlways(ActivationMode);
}

public static class AsrActivationModes
{
    public const string Hold = "hold";
    public const string Toggle = "toggle";
    public const string Always = "always";

    public static string Normalize(string? mode) => (mode ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        Hold => Hold,
        Toggle => Toggle,
        _ => Hold,
    };

    public static bool IsAlways(string? mode) => string.Equals(Normalize(mode), Always, StringComparison.OrdinalIgnoreCase);
}

public sealed class OutputOptions
{
    public BiliVoiceOptions BiliVoice { get; set; } = new();
    public EchoLiveOptions EchoLive { get; set; } = new();
}

public sealed class BiliVoiceOptions
{
    public bool Enabled { get; set; }
    public string EnqueueUrl { get; set; } = "http://127.0.0.1:5176/api/tts/enqueue";
    public string StatusWebSocketUrl { get; set; } = "ws://127.0.0.1:5176/ws/danmaku?room_id=0";
    public int RoomId { get; set; }
    public string Priority { get; set; } = "HIGH";
    public int ConnectTimeoutSeconds { get; set; } = 5;
    public int ReconnectDelaySeconds { get; set; } = 3;
}

public sealed class EchoLiveOptions
{
    public bool Enabled { get; set; }
    public string WebSocketUrl { get; set; } = "ws://127.0.0.1:3000";
    public string Username { get; set; } = "VoiceHub";
    public bool WaitForBiliVoicePlaying { get; set; } = true;
    public int ConnectTimeoutSeconds { get; set; } = 5;
}

public sealed class SchedulerOptions
{
    public int TtsStatusTimeoutSeconds { get; set; } = 120;
    public int MaxConcurrentDispatches { get; set; } = 1;
}

public sealed class ManagedProgramOptions
{
    public bool Enabled { get; set; } = true;
    public bool AutoStart { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string WorkingDirectory { get; set; } = string.Empty;
    public string Arguments { get; set; } = string.Empty;
    public string ProcessName { get; set; } = string.Empty;
    public bool UseShellExecute { get; set; } = true;
    public int StartupDelaySeconds { get; set; }
    public string WindowStyle { get; set; } = "normal";
}
