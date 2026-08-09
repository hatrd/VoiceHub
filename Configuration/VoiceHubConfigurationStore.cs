using System.Text.Json;

namespace VoiceHub.Configuration;

public sealed class VoiceHubConfigurationStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    public VoiceHubConfigurationStore(string filePath)
    {
        FilePath = Path.GetFullPath(filePath);
    }

    public string FilePath { get; }

    public async Task<VoiceHubOptions> LoadAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(FilePath))
        {
            var defaults = new VoiceHubOptions();
            defaults.Normalize();
            return defaults;
        }

        await using var stream = File.OpenRead(FilePath);
        var options = await JsonSerializer.DeserializeAsync<VoiceHubOptions>(
            stream,
            SerializerOptions,
            cancellationToken) ?? new VoiceHubOptions();
        options.Normalize();
        return options;
    }

    public async Task SaveAsync(VoiceHubOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Normalize();

        var directory = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);

        var temporaryPath = FilePath + ".tmp";
        await using (var stream = new FileStream(
            temporaryPath,
            FileMode.Create,
            FileAccess.Write,
            FileShare.None,
            16 * 1024,
            FileOptions.Asynchronous))
        {
            await JsonSerializer.SerializeAsync(stream, options, SerializerOptions, cancellationToken);
        }

        File.Move(temporaryPath, FilePath, true);
    }
}
