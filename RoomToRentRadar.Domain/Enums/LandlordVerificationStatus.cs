namespace RoomToRentRadar.Domain.Enums;

/// <summary>
/// Verification lifecycle for Landlord accounts (<c>BR-AUTH-03</c>, <c>BR-ADM-01</c>, <c>docs/erd.md</c> §4.2).
/// </summary>
public enum LandlordVerificationStatus
{
    Pending = 1,
    Approved = 2,
    Rejected = 3
}
