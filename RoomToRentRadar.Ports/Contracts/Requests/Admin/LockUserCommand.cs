namespace RoomToRentRadar.Ports.Contracts.Requests.Admin;

/// <summary>
/// Input of <c>operationId: lockUser</c> (POST /api/admin/users/{userId}/lock, UC-45, BR-ADM-02).
/// <see cref="IfMatch"/> is the raw strong <c>If-Match</c> header (ADR-012).
/// </summary>
public sealed record LockUserCommand(
    string AdminUserId,
    string TargetUserId,
    string? IfMatch,
    ReasonRequest? Request);
