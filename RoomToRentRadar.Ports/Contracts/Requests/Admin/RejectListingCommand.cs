namespace RoomToRentRadar.Ports.Contracts.Requests.Admin;

/// <summary>
/// Input of <c>operationId: rejectListing</c> (POST /api/admin/rooms/{roomId}/reject, UC-41).
/// <see cref="IfMatch"/> is the raw strong <c>If-Match</c> header (ADR-012).
/// </summary>
public sealed record RejectListingCommand(
    string AdminUserId,
    string RoomId,
    string? IfMatch,
    ReasonRequest? Request);
