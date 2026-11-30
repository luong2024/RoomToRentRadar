using RoomToRentRadar.Shared.Auth;

namespace RoomToRentRadar.Services.Api;

public interface IAuthApiClient
{
    Task<LoginResponse?> LoginAsync(
        LoginRequest request,
        CancellationToken cancellationToken = default);

    Task<RegisterChallengeResponse> BeginRegistrationAsync(
        RegisterRequest request,
        CancellationToken cancellationToken = default);

    Task<LoginResponse> VerifyRegistrationAsync(
        VerifyRegistrationRequest request,
        CancellationToken cancellationToken = default);

    Task<LoginResponse?> DemoLoginAsync(CancellationToken cancellationToken = default);

    Task LogoutAsync(CancellationToken cancellationToken = default);
}
