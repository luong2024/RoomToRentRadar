namespace RoomToRentRadar.Infrastructure.Api;

/// <summary>
/// Normalizes backend-provided media URLs for local development environments where
/// loopback storage URLs (such as Azurite on 127.0.0.1/localhost) must be routed through
/// the active emulator or LAN host.
/// </summary>
public static class MediaUrlResolver
{
    public static string? ResolveImageUrl(string? rawUrl, Uri? apiBaseAddress = null)
    {
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            return null;
        }

        var trimmed = rawUrl.Trim();
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var mediaUri))
        {
            return trimmed;
        }

        var baseUri = apiBaseAddress ?? TryGetApiBaseAddress();
        if (baseUri is not null &&
            ApiConfiguration.IsLoopbackHost(mediaUri.Host) &&
            !string.Equals(mediaUri.Host, baseUri.Host, StringComparison.OrdinalIgnoreCase))
        {
            var rewritten = new UriBuilder(mediaUri)
            {
                Host = baseUri.Host
            };
            return rewritten.Uri.AbsoluteUri;
        }

        return mediaUri.AbsoluteUri;
    }

    private static Uri? TryGetApiBaseAddress()
    {
        try
        {
            return ApiConfiguration.GetBaseAddress();
        }
        catch
        {
            return null;
        }
    }
}
