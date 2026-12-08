namespace RoomToRentRadar.Ports.Contracts.Requests.Admin;

/// <summary>
/// Input of <c>operationId: approveLandlordAdmin</c> (POST /api/admin/landlords/{userId}/approve, UC-40, BR-ADM-01).
/// <see cref="IfMatch"/> is the raw strong <c>If-Match</c> header (ADR-012).
/// </summary>
public sealed record ApproveLandlordAdminCommand(
    string AdminUserId,
    string LandlordUserId,
    string? IfMatch);
