namespace RoomToRentRadar.Ports.Contracts.Requests.Admin;

/// <summary>
/// Input of <c>operationId: approveListing</c> (POST /api/admin/rooms/{roomId}/approve, UC-41).
/// <see cref="IfMatch"/> is the raw strong <c>If-Match</c> header (ADR-012) and
/// <see cref="Request"/> may be null when the body is missing.
/// </summary>
public sealed record ApproveListingCommand(
    string AdminUserId,
    string RoomId,
    string? IfMatch,
    ApproveListingRequest? Request);
