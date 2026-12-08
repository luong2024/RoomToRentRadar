namespace RoomToRentRadar.Ports.Contracts.Requests.Admin;

/// <summary>
/// Query of <c>operationId: listPendingLandlords</c> (GET /api/admin/landlords, UC-40, BR-ADM-01).
/// </summary>
public sealed record ListPendingLandlordsQuery(
    int PageNumber = 1,
    int PageSize = 20);
