using RoomToRentRadar.Application.Mappers;
using RoomToRentRadar.Application.Payments;
using RoomToRentRadar.Application.UseCases.Admin;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Payments;
using RoomToRentRadar.Ports.Contracts.Responses.Payments;
using RoomToRentRadar.Ports.Inbound.UseCases.Payments;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadar.Ports.Outbound.Transactions;

namespace RoomToRentRadar.Application.UseCases.Payments;

/// <summary>
/// <c>operationId: cancelPaymentOrder</c> (UC-54, BR-PAY-12): checks every attempt's provider order detail
/// outside the transaction (a CAPTURED or contradictory outcome blocks cancellation with 409, an outage is
/// 503), then cancels atomically under strong <c>If-Match</c> and ownership scoping with no checkout action.
/// </summary>
public sealed class CancelPaymentOrderUseCase : ICancelPaymentOrderUseCase
{
    private readonly IUserRepository _userRepository;
    private readonly IPaymentOrderRepository _paymentOrderRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IPaymentProviderPort _paymentProvider;
    private readonly IClock _clock;

    public CancelPaymentOrderUseCase(
        IUserRepository userRepository,
        IPaymentOrderRepository paymentOrderRepository,
        IUnitOfWork unitOfWork,
        IPaymentProviderPort paymentProvider,
        IClock clock)
    {
        ArgumentNullException.ThrowIfNull(userRepository);
        ArgumentNullException.ThrowIfNull(paymentOrderRepository);
        ArgumentNullException.ThrowIfNull(unitOfWork);
        ArgumentNullException.ThrowIfNull(paymentProvider);
        ArgumentNullException.ThrowIfNull(clock);

        _userRepository = userRepository;
        _paymentOrderRepository = paymentOrderRepository;
        _unitOfWork = unitOfWork;
        _paymentProvider = paymentProvider;
        _clock = clock;
    }

    public async Task<VersionedPaymentResult<PaymentOrderDetailDto>> ExecuteAsync(
        CancelPaymentOrderCommand command,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        var payerUserId = RequireNonEmpty(command.PayerUserId, "Payer user id is required.");
        var paymentOrderId = RequireNonEmpty(command.PaymentOrderId, "Payment order id is required.");

        var payer = await _userRepository.GetByIdAsync(payerUserId, ct).ConfigureAwait(false);
        PaymentPayerEligibilityGuard.EnsureEligible(payer, _clock.UtcNow);

        var expectedVersion = StrongIfMatchParser.ParseRequiredVersion(command.IfMatch);

        var order = await _paymentOrderRepository
            .GetOwnedByIdAsync(paymentOrderId, payerUserId, ct)
            .ConfigureAwait(false)
            ?? throw new EntityNotFoundException(ProblemCodes.NotFound);

        if (order.Version != expectedVersion)
        {
            throw new EtagMismatchException(
                $"If-Match '\"{expectedVersion}\"' does not match the current payment order version {order.Version}.");
        }

        if (order.Status is not (PaymentOrderStatus.Created or PaymentOrderStatus.Pending))
        {
            throw new PaymentConflictException(
                $"Payment order '{order.Id}' cannot be cancelled from status {order.Status}.",
                ProblemCodes.PaymentInvalidState);
        }

        await EnsureProviderNotCapturedAsync(order, ct).ConfigureAwait(false);

        VersionedPaymentResult<PaymentOrderDetailDto>? outcome = null;
        await _unitOfWork.ExecuteAsync(
            async innerCt =>
            {
                var reloaded = await _paymentOrderRepository
                    .GetOwnedByIdAsync(paymentOrderId, payerUserId, innerCt)
                    .ConfigureAwait(false)
                    ?? throw new EntityNotFoundException(ProblemCodes.NotFound);

                if (reloaded.Version != expectedVersion)
                {
                    throw new EtagMismatchException(
                        $"If-Match '\"{expectedVersion}\"' does not match the current payment order version {reloaded.Version}.");
                }

                reloaded.Cancel(_clock.UtcNow);
                await _paymentOrderRepository.UpdateAsync(reloaded, innerCt).ConfigureAwait(false);

                outcome = new VersionedPaymentResult<PaymentOrderDetailDto>(
                    PaymentMapper.ToDetail(reloaded, checkoutAction: null),
                    reloaded.Version);
            },
            ct).ConfigureAwait(false);

        return outcome
            ?? throw new InvalidOperationException("Payment order cancellation finished without a result.");
    }

    private async Task EnsureProviderNotCapturedAsync(PaymentOrder order, CancellationToken ct)
    {
        foreach (var attempt in order.Attempts)
        {
            var lookup = await _paymentProvider
                .LookupOrderAsync(attempt.ProviderOrderRef, ct)
                .ConfigureAwait(false);
            if (lookup.Outcome is PaymentProviderLookupOutcome.Captured or PaymentProviderLookupOutcome.Contradictory)
            {
                throw new PaymentConflictException(
                    "Provider reports the payment was already captured or contradictory.",
                    ProblemCodes.PaymentInvalidState);
            }
        }
    }

    private static string RequireNonEmpty(string? value, string message)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            throw new DomainValidationException(message, ProblemCodes.ValidationFailed);
        }

        return trimmed;
    }
}
