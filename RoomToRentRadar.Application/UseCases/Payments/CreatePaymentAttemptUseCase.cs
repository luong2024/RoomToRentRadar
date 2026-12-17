using RoomToRentRadar.Application.Mappers;
using RoomToRentRadar.Application.Payments;
using RoomToRentRadar.Application.UseCases.Admin;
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
/// <c>operationId: createPaymentAttempt</c> (UC-54, BR-PAY-07): mints the next checkout attempt (max 3)
/// with a fresh one-time launch action inside one transaction; DB-only plus local token creation (no
/// outbound provider call), guarded by payer eligibility, ownership, strong <c>If-Match</c> and aggregate state.
/// </summary>
public sealed class CreatePaymentAttemptUseCase : ICreatePaymentAttemptUseCase
{
    private readonly IUserRepository _userRepository;
    private readonly IPaymentOrderRepository _paymentOrderRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IClock _clock;

    public CreatePaymentAttemptUseCase(
        IUserRepository userRepository,
        IPaymentOrderRepository paymentOrderRepository,
        IUnitOfWork unitOfWork,
        IClock clock)
    {
        ArgumentNullException.ThrowIfNull(userRepository);
        ArgumentNullException.ThrowIfNull(paymentOrderRepository);
        ArgumentNullException.ThrowIfNull(unitOfWork);
        ArgumentNullException.ThrowIfNull(clock);

        _userRepository = userRepository;
        _paymentOrderRepository = paymentOrderRepository;
        _unitOfWork = unitOfWork;
        _clock = clock;
    }

    public async Task<VersionedPaymentResult<PaymentOrderDetailDto>> ExecuteAsync(
        CreatePaymentAttemptCommand command,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        var payerUserId = RequireNonEmpty(command.PayerUserId, "Payer user id is required.");
        var paymentOrderId = RequireNonEmpty(command.PaymentOrderId, "Payment order id is required.");

        var payer = await _userRepository.GetByIdAsync(payerUserId, ct).ConfigureAwait(false);
        PaymentPayerEligibilityGuard.EnsureEligible(payer, _clock.UtcNow);

        var expectedVersion = StrongIfMatchParser.ParseRequiredVersion(command.IfMatch);

        VersionedPaymentResult<PaymentOrderDetailDto>? outcome = null;
        await _unitOfWork.ExecuteAsync(
            async innerCt =>
            {
                var order = await _paymentOrderRepository
                    .GetOwnedByIdAsync(paymentOrderId, payerUserId, innerCt)
                    .ConfigureAwait(false)
                    ?? throw new EntityNotFoundException(ProblemCodes.NotFound);

                if (order.Version != expectedVersion)
                {
                    throw new EtagMismatchException(
                        $"If-Match '\"{expectedVersion}\"' does not match the current payment order version {order.Version}.");
                }

                var now = _clock.UtcNow;
                var rawLaunchToken = PaymentLaunchTokenService.GenerateRawToken();
                var launchTokenHash = PaymentLaunchTokenService.HashToken(rawLaunchToken);
                var launchTokenExpiresAtUtc = PaymentLaunchTokenService.ComputeLaunchTokenExpiry(
                    now,
                    order.ExpiresAtUtc);

                order.CreateNextAttempt(
                    Guid.NewGuid().ToString("N"),
                    launchTokenHash,
                    launchTokenExpiresAtUtc,
                    now);

                await _paymentOrderRepository.UpdateAsync(order, innerCt).ConfigureAwait(false);

                var checkoutAction = PaymentLaunchTokenService.CreateCheckoutAction(
                    command.PublicBaseUrl,
                    rawLaunchToken,
                    launchTokenExpiresAtUtc);
                outcome = new VersionedPaymentResult<PaymentOrderDetailDto>(
                    PaymentMapper.ToDetail(order, checkoutAction),
                    order.Version);
            },
            ct).ConfigureAwait(false);

        return outcome
            ?? throw new InvalidOperationException("Payment attempt creation finished without a result.");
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
