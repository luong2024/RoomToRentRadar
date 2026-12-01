using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Services;

namespace RoomToRentRadar.Application.UseCases.SavedSearches;

/// <summary>
/// Evaluates a newly published/verified listing against all active saved searches,
/// enforcing matching criteria, deduplication, and the AC4 daily alert rate limit (<= 3/day).
/// Returns pending alert dispatch candidates for T07.2 push notification delivery.
/// </summary>
public sealed class EvaluateListingAlertsUseCase : IEvaluateListingAlertsUseCase
{
    private const int MaxConcurrencyRetries = 3;

    private readonly ISavedSearchRepository _savedSearchRepository;
    private readonly ISavedSearchAlertLogRepository _alertLogRepository;
    private readonly IRoomReader _roomReader;
    private readonly SavedSearchAlertEvaluator _evaluator;
    private readonly TimeProvider _timeProvider;

    public EvaluateListingAlertsUseCase(
        ISavedSearchRepository savedSearchRepository,
        ISavedSearchAlertLogRepository alertLogRepository,
        IRoomReader roomReader,
        SavedSearchAlertEvaluator evaluator,
        TimeProvider? timeProvider = null)
    {
        _savedSearchRepository = savedSearchRepository ?? throw new ArgumentNullException(nameof(savedSearchRepository));
        _alertLogRepository = alertLogRepository ?? throw new ArgumentNullException(nameof(alertLogRepository));
        _roomReader = roomReader ?? throw new ArgumentNullException(nameof(roomReader));
        _evaluator = evaluator ?? throw new ArgumentNullException(nameof(evaluator));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<EvaluateListingAlertsResultDto> ExecuteByRoomIdAsync(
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

    public async Task<EvaluateListingAlertsResultDto> ExecuteAsync(
        Room room,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(room);

        if (!room.IsDisplayable)
        {
            return new EvaluateListingAlertsResultDto(room.Id, 0, []);
        }

        var nowUtc = _timeProvider.GetUtcNow();
        var activeSearches = await _savedSearchRepository.GetActiveAlertSearchesAsync(cancellationToken);
        var candidates = new List<AlertDispatchCandidateDto>();

        foreach (var savedSearch in activeSearches)
        {
            var candidate = await TryEvaluateSingleSearchAsync(savedSearch, room, nowUtc, cancellationToken);
            if (candidate is not null)
            {
                candidates.Add(candidate);
            }
        }

        return new EvaluateListingAlertsResultDto(
            RoomId: room.Id,
            EvaluatedSavedSearches: activeSearches.Count,
            AlertsToDispatch: candidates);
    }

    private async Task<AlertDispatchCandidateDto?> TryEvaluateSingleSearchAsync(
        SavedSearch initialSearch,
        Room room,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        var current = initialSearch;

        for (var attempt = 0; attempt < MaxConcurrencyRetries; attempt++)
        {
            var alreadyNotified = await _alertLogRepository.ExistsAsync(current.Id, room.Id, cancellationToken);
            var evaluation = _evaluator.Evaluate(current, room, nowUtc, alreadyNotified);
            if (!evaluation.IsEligible)
            {
                return null;
            }

            if (!current.TryConsumeAlertQuota(nowUtc))
            {
                return null;
            }

            try
            {
                var updated = await _savedSearchRepository.UpdateAsync(current, cancellationToken);
                var record = SavedSearchAlertRecord.CreatePending(updated.Id, updated.UserId, room.Id, nowUtc);
                var created = await _alertLogRepository.TryCreatePendingAsync(record, cancellationToken);
                if (!created)
                {
                    return null;
                }

                return new AlertDispatchCandidateDto(
                    AlertRecordId: record.Id,
                    SavedSearchId: updated.Id,
                    SavedSearchName: updated.Name,
                    UserId: updated.UserId,
                    RoomId: room.Id,
                    RoomTitle: room.Title,
                    RoomPrice: room.Price,
                    RoomAddress: room.Address,
                    MatchedAtUtc: nowUtc,
                    RemainingAlertsToday: updated.AlertRule.GetRemainingAlertsToday(nowUtc));
            }
            catch (ConcurrencyConflictException) when (attempt + 1 < MaxConcurrencyRetries)
            {
                var reloaded = await _savedSearchRepository.GetByIdAsync(current.UserId, current.Id, cancellationToken);
                if (reloaded is null)
                {
                    return null;
                }

                current = reloaded;
            }
        }

        return null;
    }
}
