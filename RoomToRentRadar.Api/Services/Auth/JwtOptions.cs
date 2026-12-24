namespace RoomToRentRadar.Api.Services.Auth;

public sealed class JwtOptions
{
    public const string SectionName = "Jwt";
    public const string DefaultDevSigningKey = "RoomToRentRadar-Group3-Dev-Jwt-Signing-Key-2026-DoNotUseInProd!";

    public string Issuer { get; set; } = "RoomToRentRadar.Api";
    public string Audience { get; set; } = "RoomToRentRadar.Clients";
    /// <summary>
    /// Để trống trong appsettings.json. Development tự dùng khoá dev; Staging/Production BẮT BUỘC đặt
    /// biến môi trường <c>Jwt__SigningKey</c> (>= 32 byte) hoặc <c>dotnet user-secrets set "Jwt:SigningKey" "..."</c>.
    /// </summary>
    public string SigningKey { get; set; } = DefaultDevSigningKey;
    public int ExpirationHours { get; set; } = 24;
}
