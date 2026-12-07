namespace RoomToRentRadar.Services.Auth.Core;

public sealed record GoogleAuthOptions(
    string ClientId,
    string RedirectUri)
{
    public const string AuthorizationEndpoint = "https://accounts.google.com/o/oauth2/v2/auth";
    public const string TokenEndpoint = "https://oauth2.googleapis.com/token";
    public const string DefaultRedirectPath = "/oauth2redirect";
    public const string DefaultScopes = "openid email profile";

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(ClientId)
        && !string.IsNullOrWhiteSpace(RedirectUri);

    public static string BuildDefaultRedirectUri(string applicationId) =>
        $"{applicationId.Trim()}:{DefaultRedirectPath}";
}
