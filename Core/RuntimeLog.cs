namespace VoiceHub.Core;

public static class RuntimeLog
{
    public static event EventHandler<RuntimeLogEntry>? EntryWritten;

    public static void Info(string message) => Write("INFO", message);
    public static void Warn(string message) => Write("WARN", message);
    public static void Error(string message, Exception? exception = null) =>
        Write("ERROR", exception is null ? message : $"{message} {exception.Message}");

    private static void Write(string level, string message)
    {
        var entry = new RuntimeLogEntry(DateTimeOffset.Now, level, message);
        Console.WriteLine(entry.ToString());
        try { EntryWritten?.Invoke(null, entry); } catch { }
    }
}

public sealed record RuntimeLogEntry(DateTimeOffset Timestamp, string Level, string Message)
{
    public override string ToString() => $"[{Timestamp:yyyy-MM-dd HH:mm:ss}] [{Level}] {Message}";
}
