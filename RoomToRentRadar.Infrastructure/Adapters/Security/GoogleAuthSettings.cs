namespace RoomToRentRadar.Infrastructure.Adapters.Security;

public sealed class GoogleAuthSettings
{
    public const string SectionName = "GoogleAuth";
    public const string DefaultJwksUri = "https://www.googleapis.com/oauth2/v3/certs";
    public const string DefaultAllowedHostedDomain = "ictu.edu.vn";
    public const int DefaultJwksCacheMinutes = 60;

    public bool UseMockVerifier { get; set; } = false;
    public List<string> AllowedClientIds { get; set; } = new();
    public string JwksUri { get; set; } = DefaultJwksUri;
    public int JwksCacheMinutes { get; set; } = DefaultJwksCacheMinutes;
    public string AllowedHostedDomain { get; set; } = DefaultAllowedHostedDomain;
}
