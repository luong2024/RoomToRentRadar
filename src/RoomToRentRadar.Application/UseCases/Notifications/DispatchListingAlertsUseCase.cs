using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Application.UseCases.Notifications;

/// <summary>
/// Orchestrates evaluating a newly published/verified room against active saved searches
/// and dispatching push notifications to each matched user's active devices (US07 / T07.2).
/// </summary>
public sealed class DispatchListingAlertsUseCase : IDispatchListingAlertsUseCase
{
    private readonly IEvaluateListingAlertsUseCase _evaluateUseCase;
    private readonly IRoomReader _roomReader;
    private readonly ISavedSearchAlertLogRepository _alertLogRepository;
    private readonly IUserNotificationSettingsRepository _settingsRepository;
    private readonly IPushDeviceRepository _deviceRepository;
    private readonly IPushNotificationSender _pushSender;
    private readonly IAlertNotificationPayloadBuilder _payloadBuilder;
    private readonly TimeProvider _timeProvider;

    public DispatchListingAlertsUseCase(
        IEvaluateListingAlertsUseCase evaluateUseCase,
        IRoomReader roomReader,
        ISavedSearchAlertLogRepository alertLogRepository,
        IUserNotificationSettingsRepository settingsRepository,
        IPushDeviceRepository deviceRepository,
        IPushNotificationSender pushSender,
        IAlertNotificationPayloadBuilder payloadBuilder,
        TimeProvider? timeProvider = null)
    {
        _evaluateUseCase = evaluateUseCase ?? throw new ArgumentNullException(nameof(evaluateUseCase));
        _roomReader = roomReader ?? throw new ArgumentNullException(nameof(roomReader));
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
        if (evaluation.AlertsToDispatch.Count == 0)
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

        foreach (var candidate in evaluation.AlertsToDispatch)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var nowUtc = _timeProvider.GetUtcNow();
            var record = await _alertLogRepository.GetByIdAsync(candidate.SavedSearchId, candidate.RoomId, cancellationToken);

            var settings = await _settingsRepository.GetByUserIdAsync(candidate.UserId, cancellationToken);
            if (settings is not null && !settings.PushEnabled)
            {
                skippedMutedCount++;
                if (record is not null)
                {
                    record.MarkFailed("Push notifications are disabled in user settings.", nowUtc);
                    await _alertLogRepository.UpdateStatusAsync(record, cancellationToken);
                }

                continue;
            }

            var devices = await _deviceRepository.GetByUserIdAsync(candidate.UserId, activeOnly: true, cancellationToken);
            if (devices.Count == 0)
            {
                failedCount++;
                if (record is not null)
                {
                    record.MarkFailed("No active push device registered for user.", nowUtc);
                    await _alertLogRepository.UpdateStatusAsync(record, cancellationToken);
                }

                continue;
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

            if (anyDelivered || anySimulated)
            {
                if (anyDelivered)
                {
                    sentCount++;
                }
                else
                {
                    simulatedCount++;
                }

                if (record is not null)
                {
                    record.MarkSent(nowUtc);
                    await _alertLogRepository.UpdateStatusAsync(record, cancellationToken);
                }
            }
            else
            {
                failedCount++;
                if (record is not null)
                {
                    record.MarkFailed(lastError ?? "All push delivery attempts failed.", nowUtc);
                    await _alertLogRepository.UpdateStatusAsync(record, cancellationToken);
                }
            }
        }

        return new DispatchListingAlertsResultDto(
            RoomId: room.Id,
            EvaluatedSavedSearches: evaluation.EvaluatedSavedSearches,
            CandidatesCount: evaluation.AlertsToDispatch.Count,
            SentCount: sentCount,
            SimulatedCount: simulatedCount,
            SkippedMutedCount: skippedMutedCount,
            FailedCount: failedCount);
    }
}
