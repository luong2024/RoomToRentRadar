using RoomToRentRadar.Shared.Dtos;

namespace RoomToRentRadar.Api.Services.Auth;

public interface IAuthService
{
    Task<AuthResponseDto> RegisterAsync(RegisterRequestDto request, CancellationToken cancellationToken = default);
    Task<AuthResponseDto> LoginAsync(LoginRequestDto request, CancellationToken cancellationToken = default);
    Task<AuthUserDto?> GetCurrentUserAsync(string userId, CancellationToken cancellationToken = default);
}
