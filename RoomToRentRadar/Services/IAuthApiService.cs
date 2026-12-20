using Refit;

namespace RoomToRentRadar.Services;

// Provisional client contract pending the shared DTOs from US17/T17.1.
public sealed record LoginRequest(string Email, string Password);
public sealed record RegisterRequest(string Email, string Password, string DisplayName, string Role);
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
