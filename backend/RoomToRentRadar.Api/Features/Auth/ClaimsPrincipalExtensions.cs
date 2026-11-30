using System.Security.Claims;

namespace RoomToRentRadar.Api.Features.Auth;

internal static class ClaimsPrincipalExtensions
{
    public static Guid GetUserId(this ClaimsPrincipal principal)
        => Guid.Parse(principal.FindFirst(ClaimTypes.NameIdentifier)!.Value);

    public static string GetDisplayName(this ClaimsPrincipal principal)
        => principal.FindFirstValue(ClaimTypes.Name) ?? string.Empty;
}
