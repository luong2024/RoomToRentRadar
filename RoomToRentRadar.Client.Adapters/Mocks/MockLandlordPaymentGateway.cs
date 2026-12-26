using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Responses.Payments;

namespace RoomToRentRadar.Client.Adapters.Mocks;

public sealed class MockLandlordPaymentGateway : ILandlordPaymentGateway
{
    private const int MaxPageSize = 50;

    public Task<PagedResult<LandlordDepositReceiptDto>> ListLandlordDepositReceiptsAsync(
        int pageNumber = 1,
        int pageSize = 20,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentOutOfRangeException.ThrowIfLessThan(pageNumber, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);

        var clampedPageSize = Math.Clamp(pageSize, 1, MaxPageSize);
        return Task.FromResult(new PagedResult<LandlordDepositReceiptDto>(
            Array.Empty<LandlordDepositReceiptDto>(),
            TotalCount: 0,
            PageNumber: pageNumber,
            PageSize: clampedPageSize));
    }
}
