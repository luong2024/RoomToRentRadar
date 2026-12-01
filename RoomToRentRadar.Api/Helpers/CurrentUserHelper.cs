using System.Diagnostics.CodeAnalysis;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Api.Helpers;

/// <summary>
/// Shared helper for extracting authenticated caller identity and role claims from <see cref="ClaimsPrincipal"/>.
/// </summary>
public static class CurrentUserHelper
{
    private const string RoleClaimType = "role";

    public static bool IsAuthenticated([NotNullWhen(true)] ClaimsPrincipal? principal) =>
        principal?.Identity?.IsAuthenticated == true;

    public static string? GetOptionalUserId(ClaimsPrincipal? principal)
    {
        if (!IsAuthenticated(principal))
        {
            return null;
        }

        var userId = principal.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? principal.FindFirstValue(JwtRegisteredClaimNames.Sub);

        return string.IsNullOrWhiteSpace(userId) ? null : userId.Trim();
    }

    public static string GetRequiredUserId(ClaimsPrincipal? principal)
    {
        if (!IsAuthenticated(principal))
        {
            throw new InvalidTokenException("User is not authenticated.");
        }

        var userId = GetOptionalUserId(principal);
        if (string.IsNullOrWhiteSpace(userId))
        {
            throw new InvalidTokenException("Authenticated token does not contain a subject identifier.");
        }

        return userId;
    }

    public static string? GetRole(ClaimsPrincipal? principal)
    {
        if (!IsAuthenticated(principal))
        {
            return null;
        }

        var role = principal.FindFirstValue(ClaimTypes.Role)
            ?? principal.FindFirstValue(RoleClaimType);

        return string.IsNullOrWhiteSpace(role) ? null : role.Trim();
    }
}
