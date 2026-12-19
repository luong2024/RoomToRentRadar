using RoomToRentRadar.Application.Payments;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Payments;
using RoomToRentRadar.Ports.Contracts.Responses.Payments;
using RoomToRentRadar.Ports.Inbound.UseCases.Payments;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.Payments;

/// <summary>
/// <c>operationId: listMyPaymentOrders</c> (UC-54, BR-PAY-15): offset-paged history scoped to the
/// authenticated payer after the shared payer eligibility check.
/// </summary>
public sealed class ListMyPaymentOrdersUseCase : IListMyPaymentOrdersUseCase
{
    private readonly IUserRepository _userRepository;
    private readonly IPaymentOrderRepository _paymentOrderRepository;
    private readonly IClock _clock;

    public ListMyPaymentOrdersUseCase(
        IUserRepository userRepository,
        IPaymentOrderRepository paymentOrderRepository,
        IClock clock)
    {
        ArgumentNullException.ThrowIfNull(userRepository);
        ArgumentNullException.ThrowIfNull(paymentOrderRepository);
        ArgumentNullException.ThrowIfNull(clock);

        _userRepository = userRepository;
        _paymentOrderRepository = paymentOrderRepository;
        _clock = clock;
    }

    public async Task<PagedResult<PaymentOrderSummaryDto>> ExecuteAsync(
        ListMyPaymentOrdersQuery query,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        var payerUserId = query.PayerUserId?.Trim();
        if (string.IsNullOrEmpty(payerUserId))
        {
            throw new DomainValidationException("Payer user id is required.", ProblemCodes.ValidationFailed);
        }

        var payer = await _userRepository.GetByIdAsync(payerUserId, ct).ConfigureAwait(false);
        PaymentPayerEligibilityGuard.EnsureEligible(payer, _clock.UtcNow);

        var page = PageRequest.Validate(query.PageNumber, query.PageSize);
        return await _paymentOrderRepository
            .ListByPayerAsync(payerUserId, page.PageNumber, page.PageSize, ct)
            .ConfigureAwait(false);
    }
}
