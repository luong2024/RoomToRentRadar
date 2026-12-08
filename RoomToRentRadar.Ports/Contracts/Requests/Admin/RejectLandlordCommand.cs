namespace RoomToRentRadar.Ports.Contracts.Requests.Admin;

/// <summary>
/// Input of <c>operationId: rejectLandlord</c> (POST /api/admin/landlords/{userId}/reject, UC-40, BR-ADM-01).
/// <see cref="IfMatch"/> is the raw strong <c>If-Match</c> header (ADR-012).
/// </summary>
public sealed record RejectLandlordCommand(
    string AdminUserId,
    string LandlordUserId,
    string? IfMatch,
    ReasonRequest? Request);
