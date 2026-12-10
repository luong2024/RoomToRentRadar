namespace RoomToRentRadar.Domain.Enums;

/// <summary>Reasons for reporting a listing or user, matching <c>ReportReason</c> in <c>docs/api/openapi.yaml</c> (US12, US18, BR-RPT-01).</summary>
public enum ReportReason
{
    Scam = 1,
    IncorrectInformation = 2,
    AlreadyRented = 3,
    Duplicate = 4,
    InappropriateContent = 5,
    Other = 6,
    Harassment = 7,
    Spam = 8,
    FakeProfile = 9
}