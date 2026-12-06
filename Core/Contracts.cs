namespace VoiceHub.Core;

public enum AsrResultKind
{
    Interim,
    Final,
}

public enum OutputStatus
{
    Pending,
    Playing,
    Done,
    Cancelled,
    Failed,
}

public sealed record AsrResult(
    string Text,
    string Engine,
    AsrResultKind Kind = AsrResultKind.Final,
    DateTimeOffset? Timestamp = null);

public sealed record DispatchJob(
    string Id,
    string Text,
    string SourceEngine,
    DateTimeOffset CreatedAt);

public sealed record OutputSubmission(
    string PluginId,
    string? ExternalKey = null);

public sealed record OutputStatusUpdate(
    string PluginId,
    string? ExternalKey,
    OutputStatus Status,
    string? Error = null,
    DateTimeOffset? Timestamp = null);

public sealed class JobSnapshot
{
    public required DispatchJob Job { get; init; }
    public Dictionary<string, OutputStatus> Outputs { get; } = new(StringComparer.OrdinalIgnoreCase);
}

public interface IAsrPlugin : IAsyncDisposable
{
    string Id { get; }
    event EventHandler<AsrResult>? ResultProduced;
    Task StartAsync(CancellationToken cancellationToken);
    Task StopAsync(CancellationToken cancellationToken);
}

public interface IAsrInputControl
{
    bool InputEnabled { get; }
    void SetInputEnabled(bool enabled);
}

public interface IAsrSampleSessionControl
{
    bool StartNewSampleSession();
}

public interface IOutputPlugin : IAsyncDisposable
{
    string Id { get; }
    event EventHandler<OutputStatusUpdate>? StatusChanged;
    Task StartAsync(CancellationToken cancellationToken);
    Task<OutputSubmission> SubmitAsync(DispatchJob job, CancellationToken cancellationToken);
    Task CancelAsync(DispatchJob job, CancellationToken cancellationToken);
}
