namespace RoomToRentRadar.Services.Auth.Core;

public enum GoogleAuthClientStatus
{
    Succeeded,
    Cancelled,
    NotConfigured,
    Failed
}

public sealed record GoogleAuthClientResult(
    GoogleAuthClientStatus Status,
    string? IdToken = null,
    string? ErrorCode = null)
{
    public static GoogleAuthClientResult Succeeded(string idToken) =>
        new(GoogleAuthClientStatus.Succeeded, IdToken: idToken);

    public static GoogleAuthClientResult Cancelled() =>
        new(GoogleAuthClientStatus.Cancelled);

    public static GoogleAuthClientResult NotConfigured() =>
        new(GoogleAuthClientStatus.NotConfigured, ErrorCode: "GOOGLE_NOT_CONFIGURED");

    public static GoogleAuthClientResult Failed(string? errorCode = null) =>
        new(GoogleAuthClientStatus.Failed, ErrorCode: errorCode);
}

public interface IGoogleAuthClient
{
    bool IsConfigured { get; }
    Task<GoogleAuthClientResult> SignInAsync(CancellationToken ct = default);
}
