namespace VoiceHub.Configuration;

public static class BiliVoiceRoomRouting
{
    public static bool MatchesStatusChannel(string address, int roomId)
    {
        return roomId > 0 &&
            TryGetQueryValue(address, "room_id", out var queryRoom) &&
            queryRoom == roomId.ToString();
    }

    public static string? SynchronizeStatusChannel(string address, int roomId)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri)) return null;
        var builder = new UriBuilder(uri);
        var pairs = ParseQuery(builder.Query)
            .Where(x => !string.Equals(x.Key, "room_id", StringComparison.OrdinalIgnoreCase))
            .Append(new KeyValuePair<string, string>("room_id", roomId.ToString()));
        builder.Query = string.Join("&", pairs.Select(x =>
            $"{Uri.EscapeDataString(x.Key)}={Uri.EscapeDataString(x.Value)}"));
        return builder.Uri.AbsoluteUri;
    }

    private static bool TryGetQueryValue(string address, string name, out string value)
    {
        value = string.Empty;
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri)) return false;
        var pair = ParseQuery(uri.Query)
            .FirstOrDefault(x => string.Equals(x.Key, name, StringComparison.OrdinalIgnoreCase));
        if (string.IsNullOrWhiteSpace(pair.Key)) return false;
        value = pair.Value;
        return true;
    }

    private static IEnumerable<KeyValuePair<string, string>> ParseQuery(string query)
    {
        foreach (var part in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var pieces = part.Split('=', 2);
            var key = Uri.UnescapeDataString(pieces[0].Replace('+', ' '));
            var value = pieces.Length > 1 ? Uri.UnescapeDataString(pieces[1].Replace('+', ' ')) : string.Empty;
            if (!string.IsNullOrWhiteSpace(key)) yield return new KeyValuePair<string, string>(key, value);
        }
    }
}
