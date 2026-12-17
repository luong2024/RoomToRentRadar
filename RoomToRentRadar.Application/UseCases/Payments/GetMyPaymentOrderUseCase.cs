using RoomToRentRadar.Application.Mappers;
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
/// <c>operationId: getMyPaymentOrder</c> (UC-54, BR-PAY-06/15): returns the owner's server-authoritative
/// payment order with its aggregate version and never exposes a checkout launch action.
/// </summary>
public sealed class GetMyPaymentOrderUseCase : IGetMyPaymentOrderUseCase
{
    private readonly IUserRepository _userRepository;
    private readonly IPaymentOrderRepository _paymentOrderRepository;
    private readonly IClock _clock;

    public GetMyPaymentOrderUseCase(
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

    public async Task<VersionedPaymentResult<PaymentOrderDetailDto>> ExecuteAsync(
        GetMyPaymentOrderQuery query,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        var payerUserId = query.PayerUserId?.Trim();
        var paymentOrderId = query.PaymentOrderId?.Trim();
        if (string.IsNullOrEmpty(payerUserId))
        {
            throw new DomainValidationException("Payer user id is required.", ProblemCodes.ValidationFailed);
        }

        if (string.IsNullOrEmpty(paymentOrderId))
        {
            throw new DomainValidationException("Payment order id is required.", ProblemCodes.ValidationFailed);
        }

        var payer = await _userRepository.GetByIdAsync(payerUserId, ct).ConfigureAwait(false);
        PaymentPayerEligibilityGuard.EnsureEligible(payer, _clock.UtcNow);

        var order = await _paymentOrderRepository
            .GetOwnedByIdAsync(paymentOrderId, payerUserId, ct)
            .ConfigureAwait(false)
            ?? throw new EntityNotFoundException(ProblemCodes.NotFound);

        return new VersionedPaymentResult<PaymentOrderDetailDto>(
            PaymentMapper.ToDetail(order, checkoutAction: null),
            order.Version);
    }
}
