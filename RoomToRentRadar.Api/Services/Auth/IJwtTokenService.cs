using System.Security.Claims;
using RoomToRentRadar.Api.Models;

namespace RoomToRentRadar.Api.Services.Auth;

public interface IJwtTokenService
{
    (string Token, DateTimeOffset ExpiresAt) CreateToken(UserAccountDocument user);
    ClaimsPrincipal? ValidateToken(string token);
}
