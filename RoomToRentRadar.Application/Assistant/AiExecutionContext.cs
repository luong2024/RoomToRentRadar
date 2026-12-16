using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Application.Assistant;

/// <summary>
/// Immutable execution context resolved exclusively from the server's verified JWT ClaimsPrincipal (BR-AI-01).
/// </summary>
public sealed record AiExecutionContext(
    string? UserId,
    AssistantEffectiveRole EffectiveRole,
    bool IsVerifiedLandlord,
    string Locale,
    string? CurrentRoute = null)
{
    public bool IsAuthenticated =>
        EffectiveRole != AssistantEffectiveRole.Guest && !string.IsNullOrWhiteSpace(UserId);

    public string NormalizedLocale =>
        string.Equals(Locale?.Trim(), "en", StringComparison.OrdinalIgnoreCase) ||
        (Locale?.Trim().StartsWith("en-", StringComparison.OrdinalIgnoreCase) ?? false)
            ? "en"
            : "vi";
}
