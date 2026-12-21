using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Payments;
using RoomToRentRadar.Ports.Contracts.Responses.Payments;
using RoomToRentRadar.Ports.Inbound.UseCases.Payments;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.Payments;

public sealed class ListLandlordDepositReceiptsUseCase : IListLandlordDepositReceiptsUseCase
{
    private readonly IPaymentOrderRepository _paymentOrderRepository;

    public ListLandlordDepositReceiptsUseCase(IPaymentOrderRepository paymentOrderRepository)
    {
        ArgumentNullException.ThrowIfNull(paymentOrderRepository);
        _paymentOrderRepository = paymentOrderRepository;
    }

    public async Task<PagedResult<LandlordDepositReceiptDto>> ExecuteAsync(
        ListLandlordDepositReceiptsQuery query,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        var landlordUserId = query.LandlordUserId?.Trim();
        if (string.IsNullOrEmpty(landlordUserId))
        {
            throw new DomainValidationException("Landlord user id is required.", ProblemCodes.ValidationFailed);
        }

        var page = PageRequest.Validate(query.PageNumber, query.PageSize);
        return await _paymentOrderRepository
            .ListLandlordReceiptsAsync(landlordUserId, page.PageNumber, page.PageSize, ct)
            .ConfigureAwait(false);
    }
}
