namespace RoomToRentRadar.Ports.Contracts.Requests.Payments;

public sealed record ListLandlordDepositReceiptsQuery(
    string LandlordUserId,
    int PageNumber,
    int PageSize);
