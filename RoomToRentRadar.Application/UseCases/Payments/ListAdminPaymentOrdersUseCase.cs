using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Payments;
using RoomToRentRadar.Ports.Contracts.Responses.Payments;
using RoomToRentRadar.Ports.Inbound.UseCases.Payments;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.Payments;

/// <summary>
/// <c>operationId: listAdminPaymentOrders</c> (UC-57, BR-PAY-15): offset-paged Admin queue of payment orders
/// with an optional whitelisted status filter.
/// </summary>
public sealed class ListAdminPaymentOrdersUseCase : IListAdminPaymentOrdersUseCase
{
    private readonly IPaymentOrderRepository _paymentOrderRepository;

    public ListAdminPaymentOrdersUseCase(IPaymentOrderRepository paymentOrderRepository)
    {
        ArgumentNullException.ThrowIfNull(paymentOrderRepository);
        _paymentOrderRepository = paymentOrderRepository;
    }

    public async Task<PagedResult<AdminPaymentOrderSummaryDto>> ExecuteAsync(
        ListAdminPaymentOrdersQuery query,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        // GUARDRAILS 1.5.1 whitelist: reject undefined or casted numeric statuses before querying.
        if (query.Status.HasValue && !Enum.IsDefined(query.Status.Value))
        {
            throw new DomainValidationException(
                $"Payment order status '{(int)query.Status.Value}' is not a recognized status.",
                ProblemCodes.ValidationFailed);
        }

        var page = PageRequest.Validate(query.PageNumber, query.PageSize);
        return await _paymentOrderRepository
            .ListAdminAsync(query.Status, page.PageNumber, page.PageSize, ct)
            .ConfigureAwait(false);
    }
}
