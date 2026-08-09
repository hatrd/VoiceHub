using NAudio.Wave;
using VoiceHub.Core;

namespace VoiceHub.Plugins.Asr;

public static class AudioDeviceResolver
{
    public static IReadOnlyList<AudioInputDevice> GetDevices()
    {
        var devices = new List<AudioInputDevice>
        {
            new("default", "系统默认麦克风", true),
        };

        try
        {
            for (var index = 0; index < WaveIn.DeviceCount; index++)
            {
                var capabilities = WaveIn.GetCapabilities(index);
                var name = string.IsNullOrWhiteSpace(capabilities.ProductName)
                    ? $"麦克风 {index + 1}"
                    : capabilities.ProductName.Trim();
                devices.Add(new AudioInputDevice(index.ToString(), name, false));
            }
        }
        catch (Exception ex)
        {
            RuntimeLog.Warn($"Unable to enumerate microphone devices: {ex.Message}");
        }

        return devices;
    }

    public static int Resolve(string? configuredId)
    {
        var value = (configuredId ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(value) || string.Equals(value, "default", StringComparison.OrdinalIgnoreCase))
        {
            return -1;
        }

        if (int.TryParse(value, out var number) && number >= 0 && number < WaveIn.DeviceCount)
        {
            return number;
        }

        RuntimeLog.Warn($"Invalid microphone device '{value}', using the system default.");
        return -1;
    }
}

public sealed record AudioInputDevice(string Id, string Name, bool IsSystemDefault);
