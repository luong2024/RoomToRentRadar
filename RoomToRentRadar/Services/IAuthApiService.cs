using Refit;

namespace RoomToRentRadar.Services;

// Wire contract matches RegisterRequestDto and AuthResponseDto on backend T17.1.
public sealed record LoginRequest(string Email, string Password);
public sealed record RegisterRequest(string Email, string Password, string FullName, string Phone, string Role);
public sealed class AuthResponse
{
    public string? Token { get; set; }
    public string? AccessToken { get; set; }
}

public interface IAuthApiService
{
    [Post("/api/v1/auth/login")]
    Task<AuthResponse> LoginAsync([Body] LoginRequest request);
    [Post("/api/v1/auth/register")]
    Task<AuthResponse> RegisterAsync([Body] RegisterRequest request);
}
