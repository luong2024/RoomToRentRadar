using RoomToRentRadar.Ports.Contracts.Requests.Auth;
using RoomToRentRadar.Ports.Contracts.Responses.Auth;

namespace RoomToRentRadar.Client.Adapters.Abstractions;

public interface IAuthGateway
{
    Task<AuthTokensDto> LoginAsync(LoginRequest request, CancellationToken ct = default);
    Task<RegisterResultDto> RegisterAsync(RegisterUserRequest request, CancellationToken ct = default);
    Task<AuthTokensDto> VerifyEmailAsync(VerifyEmailRequest request, CancellationToken ct = default);
    Task<ResendVerificationResultDto> ResendEmailVerificationAsync(ResendEmailVerificationRequest request, CancellationToken ct = default);
    Task<GoogleLoginResultDto> LoginWithGoogleAsync(GoogleLoginRequest request, CancellationToken ct = default);
    Task<AuthTokensDto> RefreshTokenAsync(RefreshTokenRequest request, CancellationToken ct = default);
    Task RevokeTokenAsync(RevokeTokenRequest request, string? bearerToken = null, CancellationToken ct = default);
    Task<UserProfileDto> GetCurrentUserProfileAsync(string? bearerToken = null, CancellationToken ct = default);
}

