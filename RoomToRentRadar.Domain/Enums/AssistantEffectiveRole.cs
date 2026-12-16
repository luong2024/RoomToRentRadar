namespace RoomToRentRadar.Domain.Enums;

/// <summary>
/// Effective security role resolved strictly from JWT ClaimsPrincipal for AI Assistant requests (BR-AI-01, US17 AC1).
/// </summary>
public enum AssistantEffectiveRole
{
    Guest = 0,
    Student = 1,
    Landlord = 2,
    Admin = 3
}
