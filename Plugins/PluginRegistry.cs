using System.Reflection;
using VoiceHub.Configuration;
using VoiceHub.Core;
using VoiceHub.Plugins.Asr;
using VoiceHub.Plugins.Outputs;

namespace VoiceHub.Plugins;

public interface IVoiceHubPluginModule
{
    string Id { get; }
    void Register(PluginRegistry registry);
}

public sealed class PluginRegistry
{
    private readonly Dictionary<string, Func<AsrOptions, IAsrPlugin>> _asrFactories = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Func<VoiceHubOptions, IOutputPlugin?>> _outputFactories = new(StringComparer.OrdinalIgnoreCase);

    public static PluginRegistry CreateDefault()
    {
        var registry = new PluginRegistry();
        registry.AddAsr("windows", options => new WindowsAsrPlugin(options));
        registry.AddAsr("vosk", options => new VoskAsrPlugin(options));
        registry.AddAsr("sherpa", options => new SherpaOnnxAsrPlugin(options));
        registry.AddAsr("sherpa-onnx", options => new SherpaOnnxAsrPlugin(options));
        registry.AddAsr("paraformer", options => new SherpaOnnxAsrPlugin(options));
        registry.AddOutput("bili_voice", options => options.Outputs.BiliVoice.Enabled
            ? new BiliVoiceOutputPlugin(options.Outputs.BiliVoice)
            : null);
        registry.AddOutput("echo_live", options => options.Outputs.EchoLive.Enabled
            ? new EchoLiveOutputPlugin(options.Outputs.EchoLive)
            : null);
        return registry;
    }

    public void AddAsr(string id, Func<AsrOptions, IAsrPlugin> factory)
    {
        _asrFactories[id] = factory;
    }

    public void AddOutput(string id, Func<VoiceHubOptions, IOutputPlugin?> factory)
    {
        _outputFactories[id] = factory;
    }

    public IAsrPlugin CreateAsr(string id, AsrOptions options)
    {
        if (!_asrFactories.TryGetValue(id, out var factory))
        {
            throw new InvalidOperationException($"Unknown ASR plugin: {id}");
        }
        return factory(options);
    }

    public IReadOnlyList<IOutputPlugin> CreateOutputs(VoiceHubOptions options)
    {
        return _outputFactories.Values
            .Select(factory => factory(options))
            .Where(plugin => plugin is not null)
            .Cast<IOutputPlugin>()
            .ToList();
    }

    public void LoadExternalModules(string directory)
    {
        if (!Directory.Exists(directory)) return;
        foreach (var path in Directory.EnumerateFiles(directory, "*.dll", SearchOption.TopDirectoryOnly))
        {
            try
            {
                var assembly = Assembly.LoadFrom(Path.GetFullPath(path));
                foreach (var type in assembly.GetTypes())
                {
                    if (type.IsAbstract || type.IsInterface || type.GetConstructor(Type.EmptyTypes) is null) continue;
                    if (!typeof(IVoiceHubPluginModule).IsAssignableFrom(type)) continue;
                    if (Activator.CreateInstance(type) is IVoiceHubPluginModule module)
                    {
                        module.Register(this);
                        RuntimeLog.Info($"Loaded plugin module: {module.Id} ({Path.GetFileName(path)})");
                    }
                }
            }
            catch (ReflectionTypeLoadException ex)
            {
                RuntimeLog.Warn($"Failed to load plugin assembly {Path.GetFileName(path)}: {string.Join("; ", ex.LoaderExceptions.Where(x => x is not null).Select(x => x!.Message))}");
            }
            catch (Exception ex)
            {
                RuntimeLog.Warn($"Failed to load plugin assembly {Path.GetFileName(path)}: {ex.Message}");
            }
        }
    }
}
