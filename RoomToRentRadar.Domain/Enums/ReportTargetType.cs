namespace RoomToRentRadar.Domain.Enums;

/// <summary>Target kind of a moderation report, matching <c>ReportTargetType</c> in <c>docs/api/openapi.yaml</c> (US18).</summary>
public enum ReportTargetType
{
    Listing = 1,
    User = 2
}
