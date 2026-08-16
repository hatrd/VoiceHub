using VoiceHub.Configuration;

namespace VoiceHub.Core;

public sealed class VoiceHubScheduler : IAsyncDisposable
{
    private readonly IAsrPlugin _asr;
    private readonly IReadOnlyDictionary<string, IOutputPlugin> _outputs;
    private readonly SchedulerOptions _options;
    private readonly bool _waitForBiliVoicePlaying;
    private readonly SemaphoreSlim _dispatchSlots;
    private readonly object _sync = new();
    private readonly Dictionary<string, TrackedJob> _jobs = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _externalToJob = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<OutputStatusUpdate>> _unmatchedStatuses = new(StringComparer.OrdinalIgnoreCase);
    private readonly CancellationTokenSource _lifetime = new();
    private bool _asrInputEnabled;
    private bool _started;
    private bool _disposed;

    public VoiceHubScheduler(
        IAsrPlugin asr,
        IEnumerable<IOutputPlugin> outputs,
        SchedulerOptions options,
        bool waitForBiliVoicePlaying,
        bool asrInputEnabled = true)
    {
        _asr = asr;
        _outputs = outputs.ToDictionary(x => x.Id, StringComparer.OrdinalIgnoreCase);
        _options = options;
        _waitForBiliVoicePlaying = waitForBiliVoicePlaying;
        _asrInputEnabled = asrInputEnabled;
        _dispatchSlots = new SemaphoreSlim(Math.Clamp(options.MaxConcurrentDispatches, 1, 8));
    }

    public event EventHandler<JobSnapshot>? JobChanged;

    public bool AsrInputEnabled => Volatile.Read(ref _asrInputEnabled);

    public void SetAsrInputEnabled(bool enabled) => Volatile.Write(ref _asrInputEnabled, enabled);

    public IReadOnlyList<JobSnapshot> GetSnapshots()
    {
        lock (_sync)
        {
            return _jobs.Values.Select(x => CloneSnapshot(x.Snapshot)).ToList();
        }
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (_started) return;
        _started = true;
        foreach (var output in _outputs.Values)
        {
            output.StatusChanged += OutputStatusChanged;
            try
            {
                await output.StartAsync(cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                RuntimeLog.Error($"Output plugin could not start and will remain degraded: {output.Id}.", ex);
            }
        }
        _asr.ResultProduced += AsrResultProduced;
        try
        {
            await _asr.StartAsync(cancellationToken);
            RuntimeLog.Info($"ASR plugin started: {_asr.Id}");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            RuntimeLog.Error($"ASR plugin could not start; the Hub remains available: {_asr.Id}.", ex);
        }
        RuntimeLog.Info($"Voice pipeline initialized. asr={_asr.Id}, outputs={string.Join(",", _outputs.Keys)}");
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        _lifetime.Cancel();
        _asr.ResultProduced -= AsrResultProduced;
        try { await _asr.StopAsync(CancellationToken.None); } catch (Exception ex) { RuntimeLog.Error("ASR stop failed.", ex); }
        foreach (var output in _outputs.Values)
        {
            output.StatusChanged -= OutputStatusChanged;
            try { await output.DisposeAsync(); } catch (Exception ex) { RuntimeLog.Error($"Output dispose failed: {output.Id}.", ex); }
        }
    }

    private void AsrResultProduced(object? sender, AsrResult result)
    {
        if (!Volatile.Read(ref _asrInputEnabled)) return;
        if (result.Kind != AsrResultKind.Final || string.IsNullOrWhiteSpace(result.Text)) return;
        _ = DispatchAsync(result);
    }

    private async Task DispatchAsync(AsrResult result)
    {
        try
        {
            await _dispatchSlots.WaitAsync(_lifetime.Token);
            try
            {
                var job = new DispatchJob(
                    Guid.NewGuid().ToString("N"),
                    result.Text.Trim(),
                    result.Engine,
                    result.Timestamp ?? DateTimeOffset.UtcNow);
                var tracked = new TrackedJob(job);
                lock (_sync)
                {
                    foreach (var output in _outputs.Keys) tracked.Snapshot.Outputs[output] = OutputStatus.Pending;
                    _jobs[job.Id] = tracked;
                }
                Publish(tracked.Snapshot);

                var bili = _outputs.GetValueOrDefault("bili_voice");
                var echo = _outputs.GetValueOrDefault("echo_live");
                OutputSubmission? biliSubmission = null;

                if (bili is not null)
                {
                    try
                    {
                        biliSubmission = await bili.SubmitAsync(job, _lifetime.Token);
                        BindExternalKey(biliSubmission.ExternalKey, job.Id);
                        ApplyUnmatchedStatus(biliSubmission.ExternalKey);
                        _ = WatchBiliVoiceTimeoutAsync(job.Id, biliSubmission.ExternalKey);
                    }
                    catch (Exception ex)
                    {
                        SetOutputStatus(job.Id, bili.Id, OutputStatus.Failed, ex.Message);
                    }
                }

                if (echo is not null && (!_waitForBiliVoicePlaying || biliSubmission is null && bili is null))
                {
                    await SubmitEchoAsync(echo, job);
                }
                else if (echo is not null && biliSubmission is null)
                {
                    SetOutputStatus(job.Id, echo.Id, OutputStatus.Cancelled, "BiliVoice did not accept the task.");
                }
            }
            finally
            {
                _dispatchSlots.Release();
            }
        }
        catch (Exception ex)
        {
            RuntimeLog.Error("Dispatch failed.", ex);
        }
    }

    private async Task SubmitEchoAsync(IOutputPlugin echo, DispatchJob job)
    {
        TrackedJob? tracked;
        lock (_sync)
        {
            if (!_jobs.TryGetValue(job.Id, out tracked) || tracked.EchoSubmitted) return;
            tracked.EchoSubmitted = true;
        }

        try
        {
            await echo.SubmitAsync(job, _lifetime.Token);
        }
        catch (Exception ex)
        {
            SetOutputStatus(job.Id, echo.Id, OutputStatus.Failed, ex.Message);
        }
    }

    private void OutputStatusChanged(object? sender, OutputStatusUpdate update)
    {
        if (string.IsNullOrWhiteSpace(update.ExternalKey)) return;
        string? jobId;
        lock (_sync)
        {
            if (string.Equals(update.PluginId, "echo_live", StringComparison.OrdinalIgnoreCase) && _jobs.ContainsKey(update.ExternalKey))
            {
                jobId = update.ExternalKey;
            }
            else if (!_externalToJob.TryGetValue(update.ExternalKey, out jobId))
            {
                if (!_unmatchedStatuses.TryGetValue(update.ExternalKey, out var pending))
                {
                    pending = new List<OutputStatusUpdate>();
                    _unmatchedStatuses[update.ExternalKey] = pending;
                }
                if (pending.Count < 8) pending.Add(update);
                return;
            }
        }

        ApplyOutputStatus(jobId, update);
        if (string.Equals(update.PluginId, "bili_voice", StringComparison.OrdinalIgnoreCase))
        {
            _ = HandleBiliStatusAsync(jobId, update);
        }
    }

    private async Task HandleBiliStatusAsync(string jobId, OutputStatusUpdate update)
    {
        if (update.Status == OutputStatus.Playing)
        {
            var echo = _outputs.GetValueOrDefault("echo_live");
            if (echo is not null)
            {
                DispatchJob? job;
                lock (_sync) { job = _jobs.GetValueOrDefault(jobId)?.Snapshot.Job; }
                if (job is not null) await SubmitEchoAsync(echo, job);
            }
        }
        else if (update.Status is OutputStatus.Cancelled or OutputStatus.Failed)
        {
            JobSnapshot? snapshot = null;
            lock (_sync)
            {
                if (_jobs.TryGetValue(jobId, out var tracked) && !tracked.EchoSubmitted)
                {
                    tracked.Snapshot.Outputs["echo_live"] = OutputStatus.Cancelled;
                    snapshot = CloneSnapshot(tracked.Snapshot);
                }
            }
            if (snapshot is not null) Publish(snapshot);
        }
    }

    private async Task WatchBiliVoiceTimeoutAsync(string jobId, string? externalKey)
    {
        if (string.IsNullOrWhiteSpace(externalKey)) return;
        try { await Task.Delay(TimeSpan.FromSeconds(_options.TtsStatusTimeoutSeconds), _lifetime.Token); } catch { return; }
        JobSnapshot? snapshot = null;
        lock (_sync)
        {
            if (!_jobs.TryGetValue(jobId, out var tracked)) return;
            if (tracked.Snapshot.Outputs.GetValueOrDefault("bili_voice") == OutputStatus.Pending)
            {
                tracked.Snapshot.Outputs["bili_voice"] = OutputStatus.Failed;
                tracked.Snapshot.Outputs["echo_live"] = OutputStatus.Cancelled;
                snapshot = CloneSnapshot(tracked.Snapshot);
            }
        }
        if (snapshot is not null)
        {
            Publish(snapshot);
            RuntimeLog.Warn($"BiliVoice status timed out. job={jobId}, key={externalKey}");
        }
    }

    private void BindExternalKey(string? key, string jobId)
    {
        if (string.IsNullOrWhiteSpace(key)) return;
        lock (_sync) { _externalToJob[key] = jobId; }
    }

    private void ApplyUnmatchedStatus(string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return;
        List<OutputStatusUpdate>? updates;
        lock (_sync)
        {
            if (!_unmatchedStatuses.Remove(key, out updates)) return;
        }
        if (updates is not null)
        {
            string? jobId;
            lock (_sync) { _externalToJob.TryGetValue(key, out jobId); }
            if (jobId is not null)
            {
                foreach (var update in updates)
                {
                    ApplyOutputStatus(jobId, update);
                    if (string.Equals(update.PluginId, "bili_voice", StringComparison.OrdinalIgnoreCase))
                    {
                        _ = HandleBiliStatusAsync(jobId, update);
                    }
                }
            }
        }
    }

    private void SetOutputStatus(string jobId, string outputId, OutputStatus status, string? error = null)
    {
        ApplyOutputStatus(jobId, new OutputStatusUpdate(outputId, jobId, status, error, DateTimeOffset.UtcNow));
    }

    private void ApplyOutputStatus(string jobId, OutputStatusUpdate update)
    {
        JobSnapshot? snapshot = null;
        lock (_sync)
        {
            if (_jobs.TryGetValue(jobId, out var tracked))
            {
                tracked.Snapshot.Outputs[update.PluginId] = update.Status;
                snapshot = CloneSnapshot(tracked.Snapshot);
            }
        }
        if (snapshot is not null)
        {
            Publish(snapshot);
            RuntimeLog.Info($"Job status. job={jobId}, output={update.PluginId}, status={update.Status}{(string.IsNullOrWhiteSpace(update.Error) ? string.Empty : $", error={update.Error}")}");
        }
    }

    private void Publish(JobSnapshot snapshot)
    {
        try { JobChanged?.Invoke(this, snapshot); } catch (Exception ex) { RuntimeLog.Error("Job status handler failed.", ex); }
    }

    private static JobSnapshot CloneSnapshot(JobSnapshot source)
    {
        var clone = new JobSnapshot { Job = source.Job };
        foreach (var pair in source.Outputs) clone.Outputs[pair.Key] = pair.Value;
        return clone;
    }

    private sealed class TrackedJob
    {
        public TrackedJob(DispatchJob job)
        {
            Snapshot = new JobSnapshot { Job = job };
        }

        public JobSnapshot Snapshot { get; }
        public bool EchoSubmitted { get; set; }
    }
}
