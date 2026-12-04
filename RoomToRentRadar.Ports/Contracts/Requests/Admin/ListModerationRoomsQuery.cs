namespace RoomToRentRadar.Ports.Contracts.Requests.Admin;

/// <summary>
/// Query of <c>operationId: listModerationRooms</c> (GET /api/admin/rooms, UC-41). <see cref="Queue"/>
/// is the raw lowercase wire value (<c>pending</c> | <c>rereview</c>) so the use case can whitelist it.
/// </summary>
public sealed record ListModerationRoomsQuery(
    string? Queue,
    int PageNumber = 1,
    int PageSize = 20);
