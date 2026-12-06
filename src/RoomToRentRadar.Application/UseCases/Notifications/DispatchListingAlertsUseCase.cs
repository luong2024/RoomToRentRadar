using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Application.UseCases.Notifications;

/// <summary>
/// Orchestrates evaluating a newly published/verified room against active saved searches,
/// recovering any previously quota-consumed but undelivered alert records without double-charging quota,
/// and dispatching push notifications with atomic claim, per-candidate fault isolation,
/// and distinct Sent vs Simulated persistence (US07 / T07.2).
/// </summary>
public sealed class DispatchListingAlertsUseCase : IDispatchListingAlertsUseCase
{
    private static readonly TimeSpan StaleDispatchClaimWindow = TimeSpan.FromMinutes(5);

    private readonly IEvaluateListingAlertsUseCase _evaluateUseCase;
    private readonly IRoomReader _roomReader;
    private readonly ISavedSearchRepository _savedSearchRepository;
    private readonly ISavedSearchAlertLogRepository _alertLogRepository;
    private readonly IUserNotificationSettingsRepository _settingsRepository;
    private readonly IPushDeviceRepository _deviceRepository;
    private readonly IPushNotificationSender _pushSender;
    private readonly IAlertNotificationPayloadBuilder _payloadBuilder;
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
        TimeProvider? timeProvider = null)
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

        var evaluation = await _evaluateUseCase.ExecuteAsync(room, cancellationToken);
        var nowUtc = _timeProvider.GetUtcNow();

        // Build unified dispatch queue: newly evaluated candidates + recoverable quota-consumed records
        // (Pending from crash, stale Dispatching lease, or Simulated when upgrading to a real push provider).
        var workItems = new List<(AlertDispatchCandidateDto Candidate, SavedSearchAlertRecord? PreloadedRecord)>();
        var seenRecordIds = new HashSet<string>(StringComparer.Ordinal);

        foreach (var candidate in evaluation.AlertsToDispatch)
        {
            if (seenRecordIds.Add(candidate.AlertRecordId))
            {
                workItems.Add((candidate, null));
            }
        }

        var recoverableRecords = await _alertLogRepository.GetRecoverableByRoomIdAsync(
            room.Id,
            includeSimulated: !_pushSender.IsSimulatedProvider,
            staleClaimBeforeUtc: nowUtc.Subtract(StaleDispatchClaimWindow),
            cancellationToken);

        foreach (var record in recoverableRecords)
        {
            if (!seenRecordIds.Add(record.Id))
            {
                continue;
            }

            var savedSearch = await _savedSearchRepository.GetByIdAsync(record.UserId, record.SavedSearchId, cancellationToken);
            if (savedSearch is null || !savedSearch.IsAlertActive)
            {
                continue;
            }

            var recoveredCandidate = new AlertDispatchCandidateDto(
                AlertRecordId: record.Id,
                SavedSearchId: record.SavedSearchId,
                SavedSearchName: savedSearch.Name,
                UserId: record.UserId,
                RoomId: room.Id,
                RoomTitle: room.Title,
                RoomPrice: room.Price,
                RoomAddress: room.Address,
                MatchedAtUtc: record.MatchedAtUtc,
                RemainingAlertsToday: savedSearch.AlertRule.GetRemainingAlertsToday(nowUtc));

            workItems.Add((recoveredCandidate, record));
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
                FailedCount: evaluation.FailedSavedSearches);
        }

        var sentCount = 0;
        var simulatedCount = 0;
        var skippedMutedCount = 0;
        var failedCount = evaluation.FailedSavedSearches;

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
                // Isolate per-candidate failures so one failure never drops remaining notifications.
                failedCount++;
                await TryMarkFailureBestEffortAsync(candidate, preloadedRecord, ex.Message);
            }
        }

        return new DispatchListingAlertsResultDto(
            RoomId: room.Id,
            EvaluatedSavedSearches: evaluation.EvaluatedSavedSearches,
            CandidatesCount: workItems.Count,
            SentCount: sentCount,
            SimulatedCount: simulatedCount,
            SkippedMutedCount: skippedMutedCount,
            FailedCount: failedCount);
    }

    private async Task<CandidateOutcome> DispatchSingleCandidateAsync(
        AlertDispatchCandidateDto candidate,
        SavedSearchAlertRecord? preloadedRecord,
        CancellationToken cancellationToken)
    {
        var nowUtc = _timeProvider.GetUtcNow();
        var record = preloadedRecord
            ?? await _alertLogRepository.GetByIdAsync(candidate.SavedSearchId, candidate.RoomId, cancellationToken);

        if (record is not null)
        {
            if (record.DispatchStatus == AlertDispatchStatus.Sent)
            {
                return CandidateOutcome.AlreadyClaimed;
            }

            if (record.DispatchStatus == AlertDispatchStatus.Simulated && _pushSender.IsSimulatedProvider)
            {
                return CandidateOutcome.AlreadyClaimed;
            }

            // Atomically claim the alert record before sending so concurrent workers never double-send.
            var claimed = await _alertLogRepository.TryClaimForDispatchAsync(record, nowUtc, cancellationToken);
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
                // Persist Simulated distinctly from Sent so switching to a real provider can still deliver it.
                record.MarkSimulated(nowUtc);
                await _alertLogRepository.UpdateStatusAsync(record, cancellationToken);
            }

            return CandidateOutcome.Simulated;
        }

        if (record is not null)
        {
            record.MarkFailed(lastError ?? "All push delivery attempts failed.", nowUtc);
            await _alertLogRepository.UpdateStatusAsync(record, cancellationToken);
        }

        return CandidateOutcome.Failed;
    }

    private async Task TryMarkFailureBestEffortAsync(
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

            record.MarkFailed(errorMessage, _timeProvider.GetUtcNow());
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
