namespace RoomToRentRadar.Ports.Contracts.Requests.Admin;

/// <summary>
/// Query of <c>operationId: listAdminUsers</c> (GET /api/admin/users, UC-45, BR-ADM-02..04).
/// <see cref="Role"/> and <see cref="Status"/> are raw wire values whitelisted by the use case.
/// </summary>
public sealed record ListAdminUsersQuery(
    string? Search = null,
    string? Role = null,
    string? Status = null,
    int PageNumber = 1,
    int PageSize = 20);
