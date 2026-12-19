namespace RoomToRentRadar.Ports.Contracts.Requests.Payments;

/// <summary>Input of <c>operationId: listLandlordDepositReceipts</c> (GET /api/landlord/payment-orders, UC-56, BR-PAY-15).</summary>
public sealed record ListLandlordDepositReceiptsQuery(
    string LandlordUserId,
    int PageNumber,
    int PageSize);
