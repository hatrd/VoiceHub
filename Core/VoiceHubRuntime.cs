using VoiceHub.Configuration;
using VoiceHub.Plugins;

namespace VoiceHub.Core;

public enum VoiceHubRuntimeState
{
    Stopped,
    Starting,
    Running,
    Stopping,
    Faulted,
}

public sealed class VoiceHubRuntime : IAsyncDisposable
{
    private readonly SemaphoreSlim _lifecycleGate = new(1, 1);
    private ManagedProgramService? _managedPrograms;
    private VoiceHubScheduler? _scheduler;
    private IAsrPlugin? _asr;
    private CancellationTokenSource? _shutdown;
    private bool _disposed;

    public VoiceHubRuntimeState State { get; private set; } = VoiceHubRuntimeState.Stopped;

    public event EventHandler<VoiceHubRuntimeState>? StateChanged;
    public event EventHandler<JobSnapshot>? JobChanged;

    public async Task StartAsync(VoiceHubOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        await _lifecycleGate.WaitAsync(cancellationToken);
        try
        {
            ThrowIfDisposed();
            if (State is VoiceHubRuntimeState.Running or VoiceHubRuntimeState.Starting) return;

            SetState(VoiceHubRuntimeState.Starting);
            options.Normalize();
            _shutdown = new CancellationTokenSource();
            var registry = PluginRegistry.CreateDefault();
            registry.LoadExternalModules(Path.Combine(AppContext.BaseDirectory, "plugins"));
            _asr = registry.CreateAsr(options.Asr.Engine, options.Asr);
            var outputs = registry.CreateOutputs(options);
            _managedPrograms = new ManagedProgramService(options.ManagedPrograms);
            _scheduler = new VoiceHubScheduler(
                _asr,
                outputs,
                options.Scheduler,
                options.Outputs.EchoLive.WaitForBiliVoicePlaying,
                options.Asr.StartsInputEnabled);
            _scheduler.JobChanged += SchedulerJobChanged;

            using var startup = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken,
                _shutdown.Token);
            await _managedPrograms.StartAutoProgramsAsync(startup.Token);
            await _scheduler.StartAsync(startup.Token);
            SetState(VoiceHubRuntimeState.Running);
            RuntimeLog.Info("VoiceHub runtime started.");
        }
        catch
        {
            await StopCoreAsync();
            SetState(VoiceHubRuntimeState.Faulted);
            throw;
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        await _lifecycleGate.WaitAsync(cancellationToken);
        try
        {
            if (State == VoiceHubRuntimeState.Stopped) return;
            SetState(VoiceHubRuntimeState.Stopping);
            await StopCoreAsync();
            SetState(VoiceHubRuntimeState.Stopped);
            RuntimeLog.Info("VoiceHub runtime stopped.");
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    public async Task RestartAsync(VoiceHubOptions options, CancellationToken cancellationToken = default)
    {
        await StopAsync(cancellationToken);
        await StartAsync(options, cancellationToken);
    }

    public IReadOnlyList<ManagedProgramSnapshot> GetProgramSnapshots() =>
        _managedPrograms?.GetSnapshots() ?? Array.Empty<ManagedProgramSnapshot>();

    public Task<bool> StartProgramAsync(string id, CancellationToken cancellationToken = default) =>
        _managedPrograms?.StartAsync(id, cancellationToken) ?? Task.FromResult(false);

    public bool SetAsrInputEnabled(bool enabled)
    {
        var scheduler = _scheduler;
        if (scheduler is null) return false;

        if (!enabled && _asr is IAsrInputControl disableControl)
        {
            // Let the ASR flush the utterance captured before release while the scheduler is still open.
            disableControl.SetInputEnabled(false);
        }

        scheduler.SetAsrInputEnabled(enabled);
        if (enabled && _asr is IAsrInputControl enableControl)
        {
            enableControl.SetInputEnabled(true);
        }
        return true;
    }

    public bool IsAsrInputEnabled => _scheduler?.AsrInputEnabled ?? false;

    public bool StartNewSampleSession() =>
        _asr is IAsrSampleSessionControl control && control.StartNewSampleSession();

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        try { await StopAsync(); } catch { }
        _disposed = true;
        _lifecycleGate.Dispose();
    }

    private async Task StopCoreAsync()
    {
        _shutdown?.Cancel();
        if (_scheduler is not null)
        {
            _scheduler.JobChanged -= SchedulerJobChanged;
            try { await _scheduler.DisposeAsync(); } catch (Exception ex) { RuntimeLog.Error("Scheduler shutdown failed.", ex); }
        }
        if (_asr is not null)
        {
            try { await _asr.DisposeAsync(); } catch (Exception ex) { RuntimeLog.Error("ASR disposal failed.", ex); }
        }
        if (_managedPrograms is not null)
        {
            try { await _managedPrograms.DisposeAsync(); } catch (Exception ex) { RuntimeLog.Error("Program service shutdown failed.", ex); }
        }

        _scheduler = null;
        _asr = null;
        _managedPrograms = null;
        _shutdown?.Dispose();
        _shutdown = null;
    }

    private void SchedulerJobChanged(object? sender, JobSnapshot snapshot)
    {
        try { JobChanged?.Invoke(this, snapshot); } catch (Exception ex) { RuntimeLog.Error("Runtime job handler failed.", ex); }
    }

    private void SetState(VoiceHubRuntimeState state)
    {
        State = state;
        try { StateChanged?.Invoke(this, state); } catch { }
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);
}
