namespace RoomToRentRadar.Ports.Contracts.Requests.Admin;

/// <summary>
/// Input of <c>operationId: acknowledgeListingChanges</c>
/// (POST /api/admin/rooms/{roomId}/acknowledge-changes, UC-41 A1; no body).
/// <see cref="IfMatch"/> is the raw strong <c>If-Match</c> header (ADR-012).
/// </summary>
public sealed record AcknowledgeListingChangesCommand(
    string AdminUserId,
    string RoomId,
    string? IfMatch);
