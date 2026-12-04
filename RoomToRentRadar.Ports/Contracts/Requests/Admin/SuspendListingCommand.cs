namespace RoomToRentRadar.Ports.Contracts.Requests.Admin;

/// <summary>
/// Input of <c>operationId: suspendListing</c> (POST /api/admin/rooms/{roomId}/suspend, UC-41).
/// <see cref="IfMatch"/> is the raw strong <c>If-Match</c> header (ADR-012).
/// </summary>
public sealed record SuspendListingCommand(
    string AdminUserId,
    string RoomId,
    string? IfMatch,
    ReasonRequest? Request);
