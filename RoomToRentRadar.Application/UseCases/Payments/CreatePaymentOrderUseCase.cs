using System.Globalization;
using RoomToRentRadar.Application.Mappers;
using RoomToRentRadar.Application.Payments;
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
/// <c>operationId: createPaymentOrder</c> (UC-53, BR-PAY-01..05): creates a room-deposit order with
/// attempt #1 and a 15-minute exclusive room hold in one transaction; an idempotent replay returns the
/// existing order without a checkout action; launch material is minted locally with no provider call.
/// </summary>
public sealed class CreatePaymentOrderUseCase : ICreatePaymentOrderUseCase
{
    private readonly IUserRepository _userRepository;
    private readonly IRoomRepository _roomRepository;
    private readonly IPaymentOrderRepository _paymentOrderRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IPaymentProviderPort _paymentProvider;
    private readonly IClock _clock;

    public CreatePaymentOrderUseCase(
        IUserRepository userRepository,
        IRoomRepository roomRepository,
        IPaymentOrderRepository paymentOrderRepository,
        IUnitOfWork unitOfWork,
        IPaymentProviderPort paymentProvider,
        IClock clock)
    {
        ArgumentNullException.ThrowIfNull(userRepository);
        ArgumentNullException.ThrowIfNull(roomRepository);
        ArgumentNullException.ThrowIfNull(paymentOrderRepository);
        ArgumentNullException.ThrowIfNull(unitOfWork);
        ArgumentNullException.ThrowIfNull(paymentProvider);
        ArgumentNullException.ThrowIfNull(clock);

        _userRepository = userRepository;
        _roomRepository = roomRepository;
        _paymentOrderRepository = paymentOrderRepository;
        _unitOfWork = unitOfWork;
        _paymentProvider = paymentProvider;
        _clock = clock;
    }

    public async Task<CreatePaymentOrderResult> ExecuteAsync(
        CreatePaymentOrderCommand command,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        var payerUserId = RequirePayerUserId(command.PayerUserId);
        var idempotencyKey = RequireIdempotencyKey(command.IdempotencyKey);
        var request = command.Request
            ?? throw new DomainValidationException(
                "Payment order request is required.",
                ProblemCodes.ValidationFailed);
        var purpose = ParsePurposeType(request.PurposeType);
        var roomId = RequireRoomId(request.RoomId);
        var now = _clock.UtcNow;
        var requestFingerprint = PaymentLaunchTokenService.ComputeRequestFingerprint(purpose, roomId);

        CreatePaymentOrderResult? outcome = null;
        try
        {
            await _unitOfWork.ExecuteAsync(
                async innerCt =>
                {
                    outcome = await CreateOrReplayAsync(
                        payerUserId,
                        idempotencyKey,
                        roomId,
                        command.PublicBaseUrl,
                        requestFingerprint,
                        now,
                        innerCt).ConfigureAwait(false);
                },
                ct).ConfigureAwait(false);
        }
        catch (PaymentConflictException ex) when (ex.ErrorCode == ProblemCodes.PaymentIdempotencyConflict)
        {
            var replayed = await _paymentOrderRepository
                .GetByIdempotencyAsync(payerUserId, idempotencyKey, ct)
                .ConfigureAwait(false);
            if (replayed is not null &&
                string.Equals(replayed.RequestFingerprint, requestFingerprint, StringComparison.Ordinal))
            {
                return CreateReplayResult(replayed);
            }

            throw;
        }

        return outcome
            ?? throw new InvalidOperationException("Payment order creation finished without a result.");
    }

    private async Task<CreatePaymentOrderResult> CreateOrReplayAsync(
        string payerUserId,
        string idempotencyKey,
        string roomId,
        string publicBaseUrl,
        string requestFingerprint,
        DateTime now,
        CancellationToken ct)
    {
        var payer = await _userRepository.GetByIdAsync(payerUserId, ct).ConfigureAwait(false);
        PaymentPayerEligibilityGuard.EnsureEligible(payer, now);

        var existing = await _paymentOrderRepository
            .GetByIdempotencyAsync(payerUserId, idempotencyKey, ct)
            .ConfigureAwait(false);
        if (existing is not null)
        {
            if (string.Equals(existing.RequestFingerprint, requestFingerprint, StringComparison.Ordinal))
            {
                return CreateReplayResult(existing);
            }

            throw new PaymentConflictException(
                $"Idempotency key '{idempotencyKey}' was already used with a different payment order request.",
                ProblemCodes.PaymentIdempotencyConflict);
        }

        var room = await GetDepositableRoomAsync(roomId, now, ct).ConfigureAwait(false);
        await EnsureNoActiveHoldsAsync(roomId, payerUserId, ct).ConfigureAwait(false);

        var orderId = Guid.NewGuid().ToString("N");
        var rawLaunchToken = PaymentLaunchTokenService.GenerateRawToken();
        var launchTokenHash = PaymentLaunchTokenService.HashToken(rawLaunchToken);
        var orderExpiresAtUtc = now.AddMinutes(PaymentOrder.HoldDurationMinutes);
        var launchTokenExpiresAtUtc = PaymentLaunchTokenService.ComputeLaunchTokenExpiry(now, orderExpiresAtUtc);

        var order = PaymentOrder.CreateRoomDeposit(
            id: orderId,
            payerUserId: payerUserId,
            roomId: roomId,
            amountVnd: room.DepositVnd,
            provider: _paymentProvider.Provider,
            idempotencyKey: idempotencyKey,
            requestFingerprint: requestFingerprint,
            firstAttemptId: Guid.NewGuid().ToString("N"),
            launchTokenHash: launchTokenHash,
            launchTokenExpiresAtUtc: launchTokenExpiresAtUtc,
            utcNow: now);

        await _paymentOrderRepository.AddAsync(order, ct).ConfigureAwait(false);

        var checkoutAction = PaymentLaunchTokenService.CreateCheckoutAction(
            publicBaseUrl,
            rawLaunchToken,
            launchTokenExpiresAtUtc);
        return new CreatePaymentOrderResult(
            PaymentMapper.ToDetail(order, checkoutAction),
            order.Version,
            IsIdempotentReplay: false);
    }

    private async Task<Room> GetDepositableRoomAsync(string roomId, DateTime now, CancellationToken ct)
    {
        var room = await _roomRepository.GetByIdAsync(roomId, ct).ConfigureAwait(false);
        if (room is null || room.Status != ListingStatus.Available || room.DepositVnd <= 0)
        {
            throw new PaymentConflictException(
                $"Room '{roomId}' is not depositable.",
                ProblemCodes.RoomNotDepositable);
        }

        var landlord = await _userRepository.GetByIdAsync(room.LandlordId, ct).ConfigureAwait(false);
        if (landlord is null ||
            landlord.Role != UserRole.Landlord ||
            !landlord.IsVerified ||
            landlord.IsLockedOut(now))
        {
            throw new PaymentConflictException(
                $"Room '{roomId}' is not depositable because its landlord is not eligible.",
                ProblemCodes.RoomNotDepositable);
        }

        return room;
    }

    private async Task EnsureNoActiveHoldsAsync(string roomId, string payerUserId, CancellationToken ct)
    {
        var roomHasActiveOrder = await _paymentOrderRepository
            .HasActiveOrderForRoomAsync(roomId, excludePaymentOrderId: null, ct)
            .ConfigureAwait(false);
        if (roomHasActiveOrder)
        {
            throw new PaymentConflictException(
                $"Another active payment order already holds room '{roomId}'.",
                ProblemCodes.RoomDepositInProgress);
        }

        var payerHasActiveOrder = await _paymentOrderRepository
            .HasActiveOrderForPayerAsync(payerUserId, ct)
            .ConfigureAwait(false);
        if (payerHasActiveOrder)
        {
            throw new PaymentConflictException(
                $"Payer '{payerUserId}' already has an active payment order.",
                ProblemCodes.ActivePaymentOrderExists);
        }
    }

    private static CreatePaymentOrderResult CreateReplayResult(PaymentOrder existing) =>
        new(
            PaymentMapper.ToDetail(existing, checkoutAction: null),
            existing.Version,
            IsIdempotentReplay: true);

    private static string RequirePayerUserId(string? value)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            throw new DomainValidationException("Payer user id is required.", ProblemCodes.ValidationFailed);
        }

        return trimmed;
    }

    private static string RequireIdempotencyKey(string? value)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > PaymentOrder.IdempotencyKeyMaxLength)
        {
            throw new DomainValidationException(
                $"Idempotency key must be 1..{PaymentOrder.IdempotencyKeyMaxLength} characters.",
                ProblemCodes.ValidationFailed);
        }

        return trimmed;
    }

    private static string RequireRoomId(string? value)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            throw new DomainValidationException("Room id is required.", ProblemCodes.ValidationFailed);
        }

        return trimmed;
    }

    private static PaymentPurposeType ParsePurposeType(string? rawPurposeType)
    {
        var trimmed = rawPurposeType?.Trim();
        if (string.IsNullOrEmpty(trimmed) ||
            int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out _) ||
            !Enum.TryParse<PaymentPurposeType>(trimmed, ignoreCase: false, out var purpose) ||
            !Enum.IsDefined(purpose) ||
            !string.Equals(purpose.ToString(), trimmed, StringComparison.Ordinal))
        {
            throw new DomainValidationException(
                "Unsupported payment purpose type.",
                ProblemCodes.PaymentInvalidPurpose);
        }

        return purpose;
    }
}
