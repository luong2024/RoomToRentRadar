using System.Security.Cryptography;
using System.Text;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Application.UseCases.Payments;

/// <summary>
/// Orchestrates sandbox deposit creation with authoritative server-side pricing,
/// atomic idempotency reservation, room capacity protection, and crash-safe gateway initiation.
/// </summary>
public sealed class CreateDepositTransactionUseCase : ICreateDepositTransactionUseCase
{
    private const int MaxIdempotencyKeyLength = 128;
    private const int MaxStatusUpdateRetries = 3;
    private static readonly TimeSpan IdempotencyLeaseDuration = TimeSpan.FromMinutes(2);

    private readonly IRoomReader _roomReader;
    private readonly IDepositTransactionRepository _repository;
    private readonly IDepositPaymentGateway _paymentGateway;
    private readonly TimeProvider _timeProvider;

    public CreateDepositTransactionUseCase(
        IRoomReader roomReader,
        IDepositTransactionRepository repository,
        IDepositPaymentGateway paymentGateway,
        TimeProvider timeProvider)
    {
        _roomReader = roomReader ?? throw new ArgumentNullException(nameof(roomReader));
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _paymentGateway = paymentGateway ?? throw new ArgumentNullException(nameof(paymentGateway));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    public async Task<CreateDepositTransactionResult> ExecuteAsync(
        CreateDepositTransactionCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (!_paymentGateway.IsEnabled)
        {
            throw new DepositGatewayUnavailableException(
                "deposit_payment_disabled",
                "Deposit payment feature is currently disabled.");
        }

        if (command.StudentId == Guid.Empty)
        {
            throw new DepositValidationException("invalid_student_id", "A valid authenticated student identifier is required.");
        }

        if (string.IsNullOrWhiteSpace(command.RoomId))
        {
            throw new DepositValidationException("room_id_required", "RoomId is required.", "roomId");
        }

        var normalizedKey = ValidateIdempotencyKey(command.IdempotencyKey);
        var normalizedRoomId = command.RoomId.Trim();
        var idempotencyKeyHash = ComputeSha256Hex(normalizedKey);
        var requestFingerprint = ComputeSha256Hex($"create-deposit|room:{normalizedRoomId}");

        var now = _timeProvider.GetUtcNow();
        var candidateId = Guid.NewGuid();
        var candidateCode = DepositTransaction.GenerateTransactionCode(candidateId, now);

        var reservation = await _repository.ReserveIdempotencyAsync(
            studentId: command.StudentId,
            idempotencyKeyHash: idempotencyKeyHash,
            requestFingerprint: requestFingerprint,
            candidateTransactionId: candidateId,
            candidateTransactionCode: candidateCode,
            roomId: normalizedRoomId,
            leaseExpiresAtUtc: now.Add(IdempotencyLeaseDuration),
            cancellationToken: cancellationToken);

        switch (reservation.Outcome)
        {
            case DepositIdempotencyReserveOutcome.FingerprintMismatch:
                throw new DepositConflictException(
                    "idempotency_key_conflict",
                    "The supplied Idempotency-Key was already used with a different deposit request payload.");

            case DepositIdempotencyReserveOutcome.InProgress:
                throw new DepositConflictException(
                    "request_in_progress",
                    "A deposit transaction request with this Idempotency-Key is already in progress. Please retry shortly.",
                    retryAfterSeconds: 5);

            case DepositIdempotencyReserveOutcome.ReplayExisting:
                var replayed = await _repository.GetByIdAsync(reservation.Record.TransactionId, cancellationToken)
                    ?? throw new DepositConflictException(
                        "request_in_progress",
                        "The prior deposit transaction is still finalizing. Please retry shortly.",
                        retryAfterSeconds: 5);

                if (replayed.StudentId != command.StudentId)
                {
                    throw new DepositAccessDeniedException("You are not authorized to access this deposit transaction.");
                }

                return new CreateDepositTransactionResult(replayed.ToDto(), IsIdempotentReplay: true);
        }

        DepositTransaction persistedTx;
        try
        {
            var room = await _roomReader.GetByIdAsync(normalizedRoomId, cancellationToken);
            if (room is null)
            {
                throw new NotFoundException($"Room '{normalizedRoomId}' was not found.");
            }

            ValidateRoomEligibility(room, command.StudentId);

            var depositAmountVnd = room.Deposit!.Value;
            var effectiveCapacity = room.AvailableRoomCount ?? 1;
            var createdAt = _timeProvider.GetUtcNow();
            var expiresAt = createdAt.Add(_paymentGateway.TransactionTtl);

            var initiatingTx = DepositTransaction.CreateInitiating(
                id: reservation.Record.TransactionId,
                transactionCode: reservation.Record.TransactionCode,
                studentId: command.StudentId,
                landlordId: room.LandlordId!.Value,
                roomId: room.Id,
                roomTitleSnapshot: room.Title,
                depositAmountVnd: depositAmountVnd,
                currency: DepositTransaction.DefaultCurrency,
                provider: _paymentGateway.ProviderName,
                environment: _paymentGateway.Environment,
                idempotencyKeyHash: idempotencyKeyHash,
                utcNow: createdAt,
                expiresAtUtc: expiresAt);

            var leaseStillActive = await _repository.IsIdempotencyLeaseActiveAsync(reservation.Record, cancellationToken);
            if (!leaseStillActive)
            {
                throw new DepositConflictException(
                    "request_in_progress",
                    "The idempotency reservation lease expired or was superseded by a newer request. Please retry shortly.",
                    retryAfterSeconds: 5);
            }

            var roomReservation = await _repository.CreateInitiatingWithRoomCapacityAsync(
                initiatingTx,
                effectiveCapacity,
                createdAt,
                cancellationToken);

            switch (roomReservation.Outcome)
            {
                case DepositRoomReservationOutcome.StudentAlreadyHasActiveDeposit:
                    throw new DepositConflictException(
                        "active_deposit_already_exists",
                        "You already have an active deposit transaction for this room.");

                case DepositRoomReservationOutcome.RoomCapacityReached:
                    throw new DepositConflictException(
                        "room_deposit_capacity_reached",
                        "This room currently has no remaining deposit reservation capacity.");

                case DepositRoomReservationOutcome.DuplicateTransaction:
                {
                    var duplicate = roomReservation.Transaction
                        ?? await _repository.GetByIdAsync(initiatingTx.Id, cancellationToken)
                        ?? initiatingTx;

                    var commitOutcome = await _repository.TryCommitIdempotencyAsync(reservation.Record, cancellationToken);
                    if (commitOutcome == DepositIdempotencyCommitOutcome.Committed)
                    {
                        if (duplicate.Status == DepositTransactionStatus.Initiating)
                        {
                            // This request won the atomic lease commit fence after a superseded request
                            // inserted the Initiating record without calling the gateway.
                            persistedTx = duplicate;
                            break;
                        }

                        return new CreateDepositTransactionResult(duplicate.ToDto(), IsIdempotentReplay: true);
                    }

                    // Lost lease: NEVER invoke the payment gateway.
                    var latest = await _repository.GetByIdAsync(initiatingTx.Id, cancellationToken) ?? duplicate;
                    if (latest.Status != DepositTransactionStatus.Initiating)
                    {
                        return new CreateDepositTransactionResult(latest.ToDto(), IsIdempotentReplay: true);
                    }

                    throw new DepositConflictException(
                        "request_in_progress",
                        "A newer request holds the idempotency reservation for this deposit transaction. Please retry shortly.",
                        retryAfterSeconds: 5);
                }

                case DepositRoomReservationOutcome.Reserved:
                {
                    persistedTx = roomReservation.Transaction ?? initiatingTx;
                    var commitOutcome = await _repository.TryCommitIdempotencyAsync(reservation.Record, cancellationToken);
                    if (commitOutcome != DepositIdempotencyCommitOutcome.Committed)
                    {
                        // Lost lease right after inserting Initiating: MUST NOT call the payment gateway.
                        var latest = await _repository.GetByIdAsync(persistedTx.Id, cancellationToken) ?? persistedTx;
                        if (latest.Status != DepositTransactionStatus.Initiating)
                        {
                            return new CreateDepositTransactionResult(latest.ToDto(), IsIdempotentReplay: true);
                        }

                        throw new DepositConflictException(
                            "request_in_progress",
                            "The idempotency reservation lease was superseded before gateway initiation. Please retry shortly.",
                            retryAfterSeconds: 5);
                    }

                    break;
                }

                default:
                    throw new InvalidOperationException($"Unexpected room reservation outcome '{roomReservation.Outcome}'.");
            }
        }
        catch
        {
            await _repository.AbandonIdempotencyAsync(reservation.Record, cancellationToken);
            throw;
        }

        // Phase 2: Invoke external Sandbox payment gateway strictly outside any DB transaction/lock.
        GatewayCreatePaymentResult gatewayResult;
        try
        {
            var orderInfo = BuildOrderInfo(persistedTx.RoomId, persistedTx.TransactionCode);
            gatewayResult = await _paymentGateway.CreatePaymentAsync(
                new GatewayCreatePaymentRequest(
                    TransactionId: persistedTx.Id,
                    TransactionCode: persistedTx.TransactionCode,
                    AmountVnd: persistedTx.DepositAmount.Amount,
                    Currency: persistedTx.DepositAmount.Currency,
                    OrderInfo: orderInfo,
                    ExpiresAtUtc: persistedTx.ExpiresAtUtc),
                cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Caller disconnected/cancelled: mark Unknown so reconciliation can verify provider state.
            persistedTx = await PersistInitiationUncertainAsync(
                persistedTx,
                "gateway_request_cancelled",
                "Gateway initiation was interrupted before confirmation; transaction requires reconciliation.",
                null,
                null,
                CancellationToken.None);
            throw;
        }
        catch (Exception)
        {
            // Timeout, network error, or unconfirmed gateway failure must NOT be treated as Failed.
            persistedTx = await PersistInitiationUncertainAsync(
                persistedTx,
                "gateway_timeout",
                "Payment gateway did not return a confirmed response in time; transaction requires reconciliation.",
                null,
                null,
                cancellationToken);
            return new CreateDepositTransactionResult(persistedTx.ToDto(), IsIdempotentReplay: false);
        }

        // Phase 3: Persist initiation result with ETag optimistic concurrency.
        persistedTx = gatewayResult.Outcome switch
        {
            GatewayCreateOutcome.Created when !string.IsNullOrWhiteSpace(gatewayResult.PaymentUrl) =>
                await PersistInitiationPendingAsync(persistedTx, gatewayResult, cancellationToken),

            GatewayCreateOutcome.DefiniteRejection =>
                await PersistInitiationDefiniteFailureAsync(persistedTx, gatewayResult, cancellationToken),

            _ =>
                await PersistInitiationUncertainAsync(
                    persistedTx,
                    gatewayResult.FailureCode ?? "gateway_uncertain",
                    gatewayResult.ProviderResponseMessage ?? "Gateway response was inconclusive; transaction requires reconciliation.",
                    gatewayResult.ProviderResponseCode,
                    gatewayResult.ProviderResponseMessage,
                    cancellationToken)
        };

        return new CreateDepositTransactionResult(persistedTx.ToDto(), IsIdempotentReplay: false);
    }

    private void ValidateRoomEligibility(Room room, Guid studentId)
    {
        if (!room.IsDisplayable)
        {
            throw new DepositValidationException(
                "room_not_eligible",
                "This room is not currently available and publicly visible for deposit.",
                "roomId");
        }

        if (room.LandlordId is null || room.LandlordId == Guid.Empty)
        {
            throw new DepositValidationException(
                "room_landlord_missing",
                "This room listing does not have an assigned landlord.",
                "roomId");
        }

        if (room.LandlordId.Value == studentId)
        {
            throw new DepositAccessDeniedException("A landlord cannot create a deposit transaction for their own room.");
        }

        if (room.AvailableRoomCount is <= 0)
        {
            throw new DepositConflictException(
                "room_unavailable",
                "This room listing currently has no available rooms remaining for deposit.");
        }

        if (room.Deposit is null || room.Deposit.Value <= 0m)
        {
            throw new DepositValidationException(
                "deposit_not_required",
                "This room does not require a positive deposit amount.",
                "roomId");
        }

        if (decimal.Truncate(room.Deposit.Value) != room.Deposit.Value)
        {
            throw new DepositValidationException(
                "invalid_deposit_amount",
                "Room deposit amount must be a whole VND value.",
                "amount");
        }

        if (room.Deposit.Value < _paymentGateway.MinAmountVnd || room.Deposit.Value > _paymentGateway.MaxAmountVnd)
        {
            throw new DepositValidationException(
                "deposit_amount_out_of_range",
                $"Deposit amount must be between {_paymentGateway.MinAmountVnd:N0} and {_paymentGateway.MaxAmountVnd:N0} VND for the configured sandbox gateway.",
                "amount");
        }
    }

    private async Task<DepositTransaction> PersistInitiationPendingAsync(
        DepositTransaction current,
        GatewayCreatePaymentResult gatewayResult,
        CancellationToken cancellationToken)
    {
        var candidate = current;
        for (var attempt = 0; attempt < MaxStatusUpdateRetries; attempt++)
        {
            var mutated = candidate.ApplyInitiationPaymentUrl(
                providerOrderId: string.IsNullOrWhiteSpace(gatewayResult.ProviderOrderId) ? candidate.TransactionCode : gatewayResult.ProviderOrderId,
                paymentUrl: gatewayResult.PaymentUrl!,
                providerResponseCode: gatewayResult.ProviderResponseCode,
                providerResponseMessage: gatewayResult.ProviderResponseMessage,
                utcNow: _timeProvider.GetUtcNow(),
                paymentQrPayload: gatewayResult.PaymentQrPayload);

            if (!mutated)
            {
                // Already terminal or Pending with an existing payment URL; preserve newer state without regression.
                return candidate;
            }

            if (await _repository.TryUpdateTransactionAsync(candidate, cancellationToken))
            {
                return candidate;
            }

            var reloaded = await _repository.GetByIdAsync(candidate.Id, cancellationToken);
            if (reloaded is null)
            {
                return candidate;
            }

            candidate = reloaded;
        }

        return candidate;
    }

    private async Task<DepositTransaction> PersistInitiationDefiniteFailureAsync(
        DepositTransaction current,
        GatewayCreatePaymentResult gatewayResult,
        CancellationToken cancellationToken)
    {
        var candidate = current;
        for (var attempt = 0; attempt < MaxStatusUpdateRetries; attempt++)
        {
            if (candidate.Status != DepositTransactionStatus.Initiating)
            {
                return candidate;
            }

            candidate.ApplyVerifiedFailure(
                failureCode: gatewayResult.FailureCode ?? "gateway_rejected",
                failureReason: gatewayResult.ProviderResponseMessage ?? "Sandbox payment gateway rejected payment initiation.",
                providerResponseCode: gatewayResult.ProviderResponseCode,
                providerResponseMessage: gatewayResult.ProviderResponseMessage,
                utcNow: _timeProvider.GetUtcNow());

            if (await _repository.TryUpdateTransactionAsync(candidate, cancellationToken))
            {
                return candidate;
            }

            var reloaded = await _repository.GetByIdAsync(candidate.Id, cancellationToken);
            if (reloaded is null)
            {
                return candidate;
            }

            candidate = reloaded;
        }

        return candidate;
    }

    private async Task<DepositTransaction> PersistInitiationUncertainAsync(
        DepositTransaction current,
        string reasonCode,
        string reason,
        string? providerResponseCode,
        string? providerResponseMessage,
        CancellationToken cancellationToken)
    {
        var candidate = current;
        for (var attempt = 0; attempt < MaxStatusUpdateRetries; attempt++)
        {
            if (candidate.IsTerminal || candidate.Status == DepositTransactionStatus.Pending)
            {
                return candidate;
            }

            candidate.MarkUnknown(
                reasonCode: reasonCode,
                reason: reason,
                providerResponseCode: providerResponseCode,
                providerResponseMessage: providerResponseMessage,
                utcNow: _timeProvider.GetUtcNow());

            if (await _repository.TryUpdateTransactionAsync(candidate, cancellationToken))
            {
                return candidate;
            }

            var reloaded = await _repository.GetByIdAsync(candidate.Id, cancellationToken);
            if (reloaded is null)
            {
                return candidate;
            }

            candidate = reloaded;
        }

        return candidate;
    }

    private static string ValidateIdempotencyKey(string? idempotencyKey)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            throw new DepositValidationException(
                "idempotency_key_required",
                "Idempotency-Key header is required when creating a deposit transaction.",
                "idempotencyKey");
        }

        var trimmed = idempotencyKey.Trim();
        if (trimmed.Length > MaxIdempotencyKeyLength)
        {
            throw new DepositValidationException(
                "invalid_idempotency_key",
                $"Idempotency-Key must not exceed {MaxIdempotencyKeyLength} characters.",
                "idempotencyKey");
        }

        foreach (var ch in trimmed)
        {
            if (ch < 0x21 || ch > 0x7E)
            {
                throw new DepositValidationException(
                    "invalid_idempotency_key",
                    "Idempotency-Key must contain only printable non-whitespace ASCII characters.",
                    "idempotencyKey");
            }
        }

        return trimmed;
    }

    private static string BuildOrderInfo(string roomId, string transactionCode) =>
        $"Room deposit {transactionCode} for {roomId}";

    private static string ComputeSha256Hex(string input) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input))).ToLowerInvariant();
}
