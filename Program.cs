using VoiceHub.Configuration;
using VoiceHub.Core;
using VoiceHub.UI;

namespace VoiceHub;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        var store = new VoiceHubConfigurationStore(Path.Combine(AppContext.BaseDirectory, "appsettings.json"));
        var runtime = new VoiceHubRuntime();
        try
        {
            Application.Run(new MainForm(store, runtime));
        }
        finally
        {
            runtime.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }
}
