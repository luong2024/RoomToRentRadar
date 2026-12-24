namespace RoomToRentRadar.Adapters.Outbound.Notifications;

public sealed record FcmCredentials(string ProjectId, string AccessToken);

/// <summary>
/// Resolves and caches Google OAuth2 Bearer tokens for FCM HTTP v1 (either from a Firebase Service Account JSON
/// via RS256 JWT exchange, or from a configured static Bearer token).
/// </summary>
public interface IFcmAccessTokenProvider
{
    /// <summary>
    /// Returns null for missing or invalid credentials. Transient OAuth HTTP and transport
    /// failures propagate as HttpRequestException; cancellation and timeouts propagate as OperationCanceledException.
    /// </summary>
    Task<FcmCredentials?> GetCredentialsAsync(CancellationToken cancellationToken = default);
}
