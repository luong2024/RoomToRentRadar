namespace RoomToRentRadar.Ports.Contracts.Requests.Admin;

/// <summary>
/// Input of <c>operationId: unlockUser</c> (POST /api/admin/users/{userId}/unlock, UC-45, BR-ADM-03).
/// <see cref="IfMatch"/> is the raw strong <c>If-Match</c> header (ADR-012).
/// </summary>
public sealed record UnlockUserCommand(
    string AdminUserId,
    string TargetUserId,
    string? IfMatch);
