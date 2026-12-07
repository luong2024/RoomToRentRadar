using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Services;

namespace RoomToRentRadar.Application.UseCases.Notifications;

/// <summary>
/// Orchestrates evaluating a newly published/verified room against active saved searches,
/// recovering quota-consumed undelivered alert records (independent of room lookback),
/// enforcing atomic state+ETag claims, bounded transient retries, displayability guards,
/// and per-candidate fault isolation (US07 / T07.2).
/// </summary>
public sealed class DispatchListingAlertsUseCase : IDispatchListingAlertsUseCase
{
    public static readonly TimeSpan StaleDispatchClaimWindow = TimeSpan.FromMinutes(5);

    private readonly IEvaluateListingAlertsUseCase _evaluateUseCase;
    private readonly IRoomReader _roomReader;
    private readonly ISavedSearchRepository _savedSearchRepository;
    private readonly ISavedSearchAlertLogRepository _alertLogRepository;
    private readonly IUserNotificationSettingsRepository _settingsRepository;
    private readonly IPushDeviceRepository _deviceRepository;
    private readonly IPushNotificationSender _pushSender;
    private readonly IAlertNotificationPayloadBuilder _payloadBuilder;
    private readonly SavedSearchAlertEvaluator _alertEvaluator;
    private readonly TimeProvider _timeProvider;

    public DispatchListingAlertsUseCase(
        IEvaluateListingAlertsUseCase evaluateUseCase,
        IRoomReader roomReader,
        ISavedSearchRepository savedSearchRepository,
        ISavedSearchAlertLogRepository alertLogRepository,
        IUserNotificationSettingsRepository settingsRepository,
        IPushDeviceRepository deviceRepository,
        IPushNotificationSender pushSender,
        IAlertNotificationPayloadBuilder payloadBuilder,
        TimeProvider? timeProvider = null,
        SavedSearchAlertEvaluator? alertEvaluator = null)
    {
        _evaluateUseCase = evaluateUseCase ?? throw new ArgumentNullException(nameof(evaluateUseCase));
        _roomReader = roomReader ?? throw new ArgumentNullException(nameof(roomReader));
        _savedSearchRepository = savedSearchRepository ?? throw new ArgumentNullException(nameof(savedSearchRepository));
        _alertLogRepository = alertLogRepository ?? throw new ArgumentNullException(nameof(alertLogRepository));
        _settingsRepository = settingsRepository ?? throw new ArgumentNullException(nameof(settingsRepository));
        _deviceRepository = deviceRepository ?? throw new ArgumentNullException(nameof(deviceRepository));
        _pushSender = pushSender ?? throw new ArgumentNullException(nameof(pushSender));
        _payloadBuilder = payloadBuilder ?? throw new ArgumentNullException(nameof(payloadBuilder));
        _timeProvider = timeProvider ?? TimeProvider.System;
        _alertEvaluator = alertEvaluator ?? new SavedSearchAlertEvaluator();
    }

    public async Task<DispatchListingAlertsResultDto> ExecuteByRoomIdAsync(
        string roomId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            throw new RequestValidationException("roomId", "RoomId is required.");
        }

        var room = await _roomReader.GetByIdAsync(roomId.Trim(), cancellationToken);
        if (room is null)
        {
            throw new NotFoundException($"Room '{roomId.Trim()}' was not found.");
        }

        return await ExecuteAsync(room, cancellationToken);
    }

    public async Task<DispatchListingAlertsResultDto> ExecuteAsync(
        Room room,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(room);

        // Guard both background worker and admin dispatch endpoint against non-displayable rooms (P2).
        if (!room.IsDisplayable)
        {
            return new DispatchListingAlertsResultDto(
                RoomId: room.Id,
                EvaluatedSavedSearches: 0,
                CandidatesCount: 0,
                SentCount: 0,
                SimulatedCount: 0,
                SkippedMutedCount: 0,
                FailedCount: 0);
        }

        var evaluation = await _evaluateUseCase.ExecuteAsync(room, cancellationToken);
        var nowUtc = _timeProvider.GetUtcNow();
        var includeSimulated = !_pushSender.IsSimulatedProvider;
        var staleClaimBeforeUtc = nowUtc.Subtract(StaleDispatchClaimWindow);

        var workItems = new List<(AlertDispatchCandidateDto Candidate, SavedSearchAlertRecord? PreloadedRecord)>();
        var seenRecordIds = new HashSet<string>(StringComparer.Ordinal);
        var failedCount = evaluation.FailedSavedSearches;

        foreach (var candidate in evaluation.AlertsToDispatch)
        {
            if (seenRecordIds.Add(candidate.AlertRecordId))
            {
                workItems.Add((candidate, null));
            }
        }

        var recoverableRecords = await _alertLogRepository.GetRecoverableByRoomIdAsync(
            room.Id,
            includeSimulated,
            nowUtc,
            staleClaimBeforeUtc,
            cancellationToken);

        foreach (var record in recoverableRecords)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!seenRecordIds.Add(record.Id))
            {
                continue;
            }

            try
            {
                var savedSearch = await _savedSearchRepository.GetByIdAsync(record.UserId, record.SavedSearchId, cancellationToken);
                if (TryGetIneligibleReason(savedSearch, room, out var ineligibleReason))
                {
                    await TryTerminateIneligibleAlertAsync(
                        record,
                        ineligibleReason!,
                        nowUtc,
                        staleClaimBeforeUtc,
                        includeSimulated,
                        cancellationToken);
                    continue;
                }

                var recoveredCandidate = new AlertDispatchCandidateDto(
                    AlertRecordId: record.Id,
                    SavedSearchId: record.SavedSearchId,
                    SavedSearchName: savedSearch!.Name,
                    UserId: record.UserId,
                    RoomId: room.Id,
                    RoomTitle: room.Title,
                    RoomPrice: room.Price,
                    RoomAddress: room.Address,
                    MatchedAtUtc: record.MatchedAtUtc,
                    RemainingAlertsToday: savedSearch.AlertRule.GetRemainingAlertsToday(nowUtc));

                workItems.Add((recoveredCandidate, record));
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                // Isolate recovery queue lookup failures per record so valid candidates still proceed.
                failedCount++;
            }
        }

        if (workItems.Count == 0)
        {
            return new DispatchListingAlertsResultDto(
                RoomId: room.Id,
                EvaluatedSavedSearches: evaluation.EvaluatedSavedSearches,
                CandidatesCount: 0,
                SentCount: 0,
                SimulatedCount: 0,
                SkippedMutedCount: 0,
                FailedCount: failedCount,
                EvaluationFailedCount: evaluation.FailedSavedSearches);
        }

        var sentCount = 0;
        var simulatedCount = 0;
        var skippedMutedCount = 0;

        foreach (var (candidate, preloadedRecord) in workItems)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                var outcome = await DispatchSingleCandidateAsync(candidate, preloadedRecord, cancellationToken);
                switch (outcome)
                {
                    case CandidateOutcome.Sent:
                        sentCount++;
                        break;
                    case CandidateOutcome.Simulated:
                        simulatedCount++;
                        break;
                    case CandidateOutcome.SkippedMuted:
                        skippedMutedCount++;
                        break;
                    case CandidateOutcome.Failed:
                        failedCount++;
                        break;
                    case CandidateOutcome.AlreadyClaimed:
                        break;
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                failedCount++;
                await TryMarkTransientFailureBestEffortAsync(candidate, preloadedRecord, ex.Message);
            }
        }

        return new DispatchListingAlertsResultDto(
            RoomId: room.Id,
            EvaluatedSavedSearches: evaluation.EvaluatedSavedSearches,
            CandidatesCount: workItems.Count,
            SentCount: sentCount,
            SimulatedCount: simulatedCount,
            SkippedMutedCount: skippedMutedCount,
            FailedCount: failedCount,
            EvaluationFailedCount: evaluation.FailedSavedSearches);
    }

    public async Task<int> RecoverPendingAlertsAsync(
        int maxBatchSize = 50,
        CancellationToken cancellationToken = default)
    {
        var nowUtc = _timeProvider.GetUtcNow();
        var includeSimulated = !_pushSender.IsSimulatedProvider;
        var staleClaimBeforeUtc = nowUtc.Subtract(StaleDispatchClaimWindow);
        var clampedBatch = Math.Clamp(maxBatchSize, 1, 200);

        var recoverableRecords = await _alertLogRepository.GetRecoverableBatchAsync(
            includeSimulated,
            nowUtc,
            staleClaimBeforeUtc,
            clampedBatch,
            cancellationToken);

        if (recoverableRecords.Count == 0)
        {
            return 0;
        }

        var roomIds = recoverableRecords.Select(r => r.RoomId).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var rooms = await _roomReader.GetByIdsAsync(roomIds, cancellationToken);
        var roomsById = rooms.ToDictionary(r => r.Id, StringComparer.OrdinalIgnoreCase);

        var dispatchedCount = 0;

        foreach (var record in recoverableRecords)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                if (!roomsById.TryGetValue(record.RoomId, out var room) || !room.IsDisplayable)
                {
                    // Room is no longer displayable: do not send notification; mark permanently failed so it won't loop.
                    var claimed = await _alertLogRepository.TryClaimForDispatchAsync(
                        record,
                        nowUtc,
                        staleClaimBeforeUtc,
                        includeSimulated,
                        cancellationToken);
                    if (claimed)
                    {
                        record.MarkFailed("Room is no longer displayable.", nowUtc);
                        await _alertLogRepository.UpdateStatusAsync(record, cancellationToken);
                    }

                    continue;
                }

                var savedSearch = await _savedSearchRepository.GetByIdAsync(record.UserId, record.SavedSearchId, cancellationToken);
                if (TryGetIneligibleReason(savedSearch, room, out var ineligibleReason))
                {
                    await TryTerminateIneligibleAlertAsync(
                        record,
                        ineligibleReason!,
                        nowUtc,
                        staleClaimBeforeUtc,
                        includeSimulated,
                        cancellationToken);
                    continue;
                }

                var candidate = new AlertDispatchCandidateDto(
                    AlertRecordId: record.Id,
                    SavedSearchId: record.SavedSearchId,
                    SavedSearchName: savedSearch!.Name,
                    UserId: record.UserId,
                    RoomId: room.Id,
                    RoomTitle: room.Title,
                    RoomPrice: room.Price,
                    RoomAddress: room.Address,
                    MatchedAtUtc: record.MatchedAtUtc,
                    RemainingAlertsToday: savedSearch.AlertRule.GetRemainingAlertsToday(nowUtc));

                var outcome = await DispatchSingleCandidateAsync(candidate, record, cancellationToken);
                if (outcome is CandidateOutcome.Sent or CandidateOutcome.Simulated)
                {
                    dispatchedCount++;
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                await TryMarkTransientFailureBestEffortAsync(
                    new AlertDispatchCandidateDto(record.Id, record.SavedSearchId, string.Empty, record.UserId, record.RoomId, string.Empty, 0, string.Empty, record.MatchedAtUtc, 0),
                    record,
                    ex.Message);
            }
        }

        return dispatchedCount;
    }

    private async Task<CandidateOutcome> DispatchSingleCandidateAsync(
        AlertDispatchCandidateDto candidate,
        SavedSearchAlertRecord? preloadedRecord,
        CancellationToken cancellationToken)
    {
        var nowUtc = _timeProvider.GetUtcNow();
        var includeSimulated = !_pushSender.IsSimulatedProvider;
        var staleClaimBeforeUtc = nowUtc.Subtract(StaleDispatchClaimWindow);

        var record = preloadedRecord
            ?? await _alertLogRepository.GetByIdAsync(candidate.SavedSearchId, candidate.RoomId, cancellationToken);

        if (record is not null)
        {
            if (!record.CanClaimForDispatch(nowUtc, staleClaimBeforeUtc, includeSimulated))
            {
                return CandidateOutcome.AlreadyClaimed;
            }

            // Atomically claim the alert record with state-guard + ETag so concurrent workers never double-send.
            var claimed = await _alertLogRepository.TryClaimForDispatchAsync(
                record,
                nowUtc,
                staleClaimBeforeUtc,
                includeSimulated,
                cancellationToken);
            if (!claimed)
            {
                return CandidateOutcome.AlreadyClaimed;
            }
        }

        var settings = await _settingsRepository.GetByUserIdAsync(candidate.UserId, cancellationToken);
        if (settings is not null && !settings.PushEnabled)
        {
            if (record is not null)
            {
                record.MarkFailed("Push notifications are disabled in user settings.", nowUtc);
                await _alertLogRepository.UpdateStatusAsync(record, cancellationToken);
            }

            return CandidateOutcome.SkippedMuted;
        }

        var devices = await _deviceRepository.GetByUserIdAsync(candidate.UserId, activeOnly: true, cancellationToken);
        if (devices.Count == 0)
        {
            if (record is not null)
            {
                record.MarkFailed("No active push device registered for user.", nowUtc);
                await _alertLogRepository.UpdateStatusAsync(record, cancellationToken);
            }

            return CandidateOutcome.Failed;
        }

        var message = _payloadBuilder.BuildNewListingAlert(candidate);
        var anyDelivered = false;
        var anySimulated = false;
        var anyTransientFailure = false;
        string? lastError = null;

        foreach (var device in devices)
        {
            var result = await _pushSender.SendAsync(device, message, cancellationToken);

            if (result.Status == PushDeliveryStatus.Delivered)
            {
                anyDelivered = true;
            }
            else if (result.Status == PushDeliveryStatus.Simulated)
            {
                anySimulated = true;
            }
            else
            {
                lastError = result.ErrorMessage ?? "Push delivery failed.";
                if (result.IsTransient)
                {
                    anyTransientFailure = true;
                }

                if (result.IsInvalidToken)
                {
                    await _deviceRepository.DeactivateByTokenAsync(device.UserId, device.Token, nowUtc, cancellationToken);
                }
            }
        }

        if (anyDelivered)
        {
            if (record is not null)
            {
                record.MarkSent(nowUtc);
                await _alertLogRepository.UpdateStatusAsync(record, cancellationToken);
            }

            return CandidateOutcome.Sent;
        }

        if (anySimulated)
        {
            if (record is not null)
            {
                record.MarkSimulated(nowUtc);
                await _alertLogRepository.UpdateStatusAsync(record, cancellationToken);
            }

            return CandidateOutcome.Simulated;
        }

        if (record is not null)
        {
            if (anyTransientFailure)
            {
                record.MarkTransientFailed(lastError ?? "Transient push delivery failure.", nowUtc);
            }
            else
            {
                record.MarkFailed(lastError ?? "Permanent push delivery failure.", nowUtc);
            }

            await _alertLogRepository.UpdateStatusAsync(record, cancellationToken);
        }

        return CandidateOutcome.Failed;
    }

    private bool TryGetIneligibleReason(SavedSearch? savedSearch, Room room, out string? reason)
    {
        if (savedSearch is null)
        {
            reason = "Saved search no longer exists.";
            return true;
        }

        if (!savedSearch.IsAlertActive)
        {
            reason = "Saved search alerts are paused or disabled.";
            return true;
        }

        if (room.LandlordId.HasValue && room.LandlordId.Value == savedSearch.UserId)
        {
            reason = "Landlords do not receive alerts for their own listings.";
            return true;
        }

        if (!_alertEvaluator.MatchesCriteria(savedSearch.Criteria, room))
        {
            reason = "Listing no longer matches saved search criteria.";
            return true;
        }

        reason = null;
        return false;
    }

    private async Task TryTerminateIneligibleAlertAsync(
        SavedSearchAlertRecord record,
        string reason,
        DateTimeOffset nowUtc,
        DateTimeOffset staleClaimBeforeUtc,
        bool includeSimulated,
        CancellationToken cancellationToken)
    {
        var claimed = await _alertLogRepository.TryClaimForDispatchAsync(
            record,
            nowUtc,
            staleClaimBeforeUtc,
            includeSimulated,
            cancellationToken);
        if (claimed)
        {
            record.MarkFailed(reason, nowUtc);
            await _alertLogRepository.UpdateStatusAsync(record, cancellationToken);
        }
    }

    private async Task TryMarkTransientFailureBestEffortAsync(
        AlertDispatchCandidateDto candidate,
        SavedSearchAlertRecord? preloadedRecord,
        string errorMessage)
    {
        try
        {
            var record = preloadedRecord
                ?? await _alertLogRepository.GetByIdAsync(candidate.SavedSearchId, candidate.RoomId, CancellationToken.None);
            if (record is null || record.DispatchStatus == AlertDispatchStatus.Sent)
            {
                return;
            }

            record.MarkTransientFailed(errorMessage, _timeProvider.GetUtcNow());
            await _alertLogRepository.UpdateStatusAsync(record, CancellationToken.None);
        }
        catch
        {
            // Best-effort status persistence; do not mask sibling candidate processing.
        }
    }

    private enum CandidateOutcome
    {
        Sent,
        Simulated,
        SkippedMuted,
        Failed,
        AlreadyClaimed
    }
}
