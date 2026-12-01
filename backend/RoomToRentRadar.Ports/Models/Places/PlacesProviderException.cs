namespace RoomToRentRadar.Ports.Models.Places;

/// <summary>
/// Provider failure signalled by an adapter: unconfigured key, timeout,
/// rate limiting, non-success response or an invalid payload. The use case turns
/// this into the stale/unavailable fallback (AC5). Messages never contain the
/// API key or request headers.
/// </summary>
public sealed class PlacesProviderException : Exception
{
    public PlacesProviderException(string code, string message, Exception? innerException = null)
        : base(message, innerException)
        => Code = code;

    public string Code { get; }
}
