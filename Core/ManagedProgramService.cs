using System.Diagnostics;
using VoiceHub.Configuration;

namespace VoiceHub.Core;

public sealed class ManagedProgramService : IAsyncDisposable
{
    private readonly IReadOnlyDictionary<string, ManagedProgramOptions> _programs;
    private readonly Dictionary<string, Process> _startedProcesses = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _sync = new();
    private bool _disposed;

    public ManagedProgramService(IReadOnlyDictionary<string, ManagedProgramOptions> programs)
    {
        _programs = programs;
    }

    public IReadOnlyList<ManagedProgramSnapshot> GetSnapshots()
    {
        return _programs
            .OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
            .Select(x => new ManagedProgramSnapshot(
                x.Key,
                x.Value.Enabled,
                x.Value.AutoStart,
                IsRunning(x.Key, x.Value),
                ResolveDisplayPath(x.Value)))
            .ToList();
    }

    public async Task StartAutoProgramsAsync(CancellationToken cancellationToken)
    {
        foreach (var pair in _programs.Where(x => x.Value.Enabled && x.Value.AutoStart))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (pair.Value.StartupDelaySeconds > 0)
            {
                await Task.Delay(TimeSpan.FromSeconds(pair.Value.StartupDelaySeconds), cancellationToken);
            }
            await StartAsync(pair.Key, cancellationToken);
        }
    }

    public async Task StartAllAsync(CancellationToken cancellationToken)
    {
        foreach (var id in _programs.Where(x => x.Value.Enabled).Select(x => x.Key))
        {
            cancellationToken.ThrowIfCancellationRequested();
            await StartAsync(id, cancellationToken);
        }
    }

    public Task<bool> StartAsync(string id, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!_programs.TryGetValue(id, out var options))
        {
            RuntimeLog.Warn($"Unknown managed program: {id}");
            return Task.FromResult(false);
        }
        if (!options.Enabled)
        {
            RuntimeLog.Warn($"Managed program is disabled: {id}");
            return Task.FromResult(false);
        }
        if (IsRunning(id, options))
        {
            RuntimeLog.Info($"Managed program is already running: {id}");
            return Task.FromResult(true);
        }

        try
        {
            var workingDirectory = ResolveWorkingDirectory(options);
            var fileName = ResolveFileName(options, workingDirectory);
            if (!LooksLikeUri(fileName) && !File.Exists(fileName))
            {
                throw new FileNotFoundException("Program entry point does not exist.", fileName);
            }

            var startInfo = new ProcessStartInfo
            {
                FileName = fileName,
                WorkingDirectory = workingDirectory,
                Arguments = options.Arguments,
                UseShellExecute = options.UseShellExecute,
                CreateNoWindow = !options.UseShellExecute && options.WindowStyle == "hidden",
                WindowStyle = ParseWindowStyle(options.WindowStyle),
            };
            var process = Process.Start(startInfo)
                ?? throw new InvalidOperationException("Process.Start returned no process handle.");
            lock (_sync)
            {
                if (_startedProcesses.Remove(id, out var previous)) previous.Dispose();
                _startedProcesses[id] = process;
            }
            RuntimeLog.Info($"Managed program started: {id} ({fileName})");
            return Task.FromResult(true);
        }
        catch (Exception ex)
        {
            RuntimeLog.Error($"Managed program failed to start: {id}.", ex);
            return Task.FromResult(false);
        }
    }

    public ValueTask DisposeAsync()
    {
        if (_disposed) return ValueTask.CompletedTask;
        _disposed = true;
        lock (_sync)
        {
            foreach (var process in _startedProcesses.Values) process.Dispose();
            _startedProcesses.Clear();
        }
        return ValueTask.CompletedTask;
    }

    private bool IsRunning(string id, ManagedProgramOptions options)
    {
        lock (_sync)
        {
            if (_startedProcesses.TryGetValue(id, out var process))
            {
                try
                {
                    if (!process.HasExited) return true;
                }
                catch
                {
                }
                process.Dispose();
                _startedProcesses.Remove(id);
            }
        }

        if (string.IsNullOrWhiteSpace(options.ProcessName)) return false;
        var processName = Path.GetFileNameWithoutExtension(options.ProcessName);
        try
        {
            var processes = Process.GetProcessesByName(processName);
            var running = processes.Length > 0;
            foreach (var process in processes) process.Dispose();
            return running;
        }
        catch
        {
            return false;
        }
    }

    private static string ResolveWorkingDirectory(ManagedProgramOptions options)
    {
        var configured = Environment.ExpandEnvironmentVariables(options.WorkingDirectory);
        var path = string.IsNullOrWhiteSpace(configured) ? AppContext.BaseDirectory : configured;
        return Path.GetFullPath(path);
    }

    private static string ResolveFileName(ManagedProgramOptions options, string workingDirectory)
    {
        var configured = Environment.ExpandEnvironmentVariables(options.FileName);
        if (string.IsNullOrWhiteSpace(configured)) throw new InvalidOperationException("Program fileName is empty.");
        if (LooksLikeUri(configured) || Path.IsPathRooted(configured)) return configured;
        return Path.GetFullPath(Path.Combine(workingDirectory, configured));
    }

    private static string ResolveDisplayPath(ManagedProgramOptions options)
    {
        try { return ResolveFileName(options, ResolveWorkingDirectory(options)); }
        catch { return options.FileName; }
    }

    private static bool LooksLikeUri(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && !uri.IsFile;

    private static ProcessWindowStyle ParseWindowStyle(string value) => value switch
    {
        "hidden" => ProcessWindowStyle.Hidden,
        "minimized" => ProcessWindowStyle.Minimized,
        "maximized" => ProcessWindowStyle.Maximized,
        _ => ProcessWindowStyle.Normal,
    };
}

public sealed record ManagedProgramSnapshot(
    string Id,
    bool Enabled,
    bool AutoStart,
    bool IsRunning,
    string FileName);
