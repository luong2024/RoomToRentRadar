namespace RoomToRentRadar.Services.Chat.Core;

public static class ChatNaming
{
    /// <summary>First letter of the first and last word, upper-cased ("Nguyễn Thị Hoa" → "NH").</summary>
    public static string Initials(string? displayName)
    {
        if (string.IsNullOrWhiteSpace(displayName))
        {
            return "?";
        }

        var parts = displayName.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var first = char.ToUpperInvariant(parts[0][0]);
        if (parts.Length == 1)
        {
            return first.ToString();
        }

        return string.Concat(first, char.ToUpperInvariant(parts[^1][0]));
    }

    /// <summary>Only absolute http(s) photo addresses are loaded; anything else shows the placeholder (BR-MED-05).</summary>
    public static Uri? ToHttpUri(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            ? uri
            : null;
}
