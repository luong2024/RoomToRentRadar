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
/// Uses a reserve -> consume-quota -> finalize protocol with per-search fault isolation so
/// transient persistence failures or ETag conflicts never lose user quota or abort sibling searches.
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
            return new EvaluateListingAlertsResultDto(room.Id, 0, [], FailedSavedSearches: 0);
        }

        var nowUtc = _timeProvider.GetUtcNow();
        var activeSearches = await _savedSearchRepository.GetActiveAlertSearchesAsync(cancellationToken);
        var candidates = new List<AlertDispatchCandidateDto>();
        var failedCount = 0;

        foreach (var savedSearch in activeSearches)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                var (candidate, failed) = await TryEvaluateSingleSearchAsync(savedSearch, room, nowUtc, cancellationToken);
                if (candidate is not null)
                {
                    candidates.Add(candidate);
                }
                else if (failed)
                {
                    failedCount++;
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                // Isolate per-search failures so sibling searches and previously collected candidates are preserved.
                failedCount++;
            }
        }

        return new EvaluateListingAlertsResultDto(
            RoomId: room.Id,
            EvaluatedSavedSearches: activeSearches.Count,
            AlertsToDispatch: candidates,
            FailedSavedSearches: failedCount);
    }

    private async Task<(AlertDispatchCandidateDto? Candidate, bool Failed)> TryEvaluateSingleSearchAsync(
        SavedSearch initialSearch,
        Room room,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        var current = initialSearch;

        // Step 1: Check existing alert record for deduplication or crash recovery.
        var record = await _alertLogRepository.GetByIdAsync(current.Id, room.Id, cancellationToken);
        if (record is not null && record.QuotaConsumed)
        {
            return (null, false);
        }

        if (record is null)
        {
            var preCheck = _evaluator.Evaluate(current, room, nowUtc, alreadyNotified: false);
            if (!preCheck.IsEligible)
            {
                return (null, false);
            }

            var reservedRecord = SavedSearchAlertRecord.CreateReserved(current.Id, current.UserId, room.Id, nowUtc);
            var reserved = await _alertLogRepository.TryReserveAsync(reservedRecord, cancellationToken);
            if (reserved)
            {
                record = reservedRecord;
            }
            else
            {
                record = await _alertLogRepository.GetByIdAsync(current.Id, room.Id, cancellationToken);
                if (record is null || record.QuotaConsumed)
                {
                    return (null, false);
                }
            }
        }

        // Step 2: Consume daily quota on SavedSearch with optimistic concurrency (idempotent via LastConsumedAlertRecordId).
        for (var attempt = 0; attempt < MaxConcurrencyRetries; attempt++)
        {
            if (string.Equals(current.AlertRule.LastConsumedAlertRecordId, record.Id, StringComparison.Ordinal))
            {
                // Quota was already committed in an earlier attempt that failed before Step 3; finalize without double-charging.
                await _alertLogRepository.MarkQuotaConsumedAsync(record, cancellationToken);
                return (BuildCandidate(record, current, room, nowUtc), false);
            }

            var evaluation = _evaluator.Evaluate(current, room, nowUtc, alreadyNotified: false);
            if (!evaluation.IsEligible)
            {
                await _alertLogRepository.DeleteRecordAsync(record.SavedSearchId, record.Id, CancellationToken.None);
                return (null, false);
            }

            if (!current.TryConsumeAlertQuota(nowUtc, record.Id))
            {
                await _alertLogRepository.DeleteRecordAsync(record.SavedSearchId, record.Id, CancellationToken.None);
                return (null, false);
            }

            try
            {
                var updated = await _savedSearchRepository.UpdateAsync(current, cancellationToken);

                // Step 3: Finalize the alert record so future retries treat it as fully processed.
                await _alertLogRepository.MarkQuotaConsumedAsync(record, cancellationToken);
                return (BuildCandidate(record, updated, room, nowUtc), false);
            }
            catch (ConcurrencyConflictException)
            {
                if (attempt + 1 >= MaxConcurrencyRetries)
                {
                    // Exhausted retries: leave unconsumed reservation recoverable for the next evaluation pass
                    // without losing quota or aborting sibling saved searches.
                    return (null, true);
                }

                var reloaded = await _savedSearchRepository.GetByIdAsync(current.UserId, current.Id, cancellationToken);
                if (reloaded is null)
                {
                    await _alertLogRepository.DeleteRecordAsync(record.SavedSearchId, record.Id, CancellationToken.None);
                    return (null, false);
                }

                current = reloaded;
            }
        }

        return (null, true);
    }

    private static AlertDispatchCandidateDto BuildCandidate(
        SavedSearchAlertRecord record,
        SavedSearch savedSearch,
        Room room,
        DateTimeOffset nowUtc) =>
        new(
            AlertRecordId: record.Id,
            SavedSearchId: savedSearch.Id,
            SavedSearchName: savedSearch.Name,
            UserId: savedSearch.UserId,
            RoomId: room.Id,
            RoomTitle: room.Title,
            RoomPrice: room.Price,
            RoomAddress: room.Address,
            MatchedAtUtc: record.MatchedAtUtc,
            RemainingAlertsToday: savedSearch.AlertRule.GetRemainingAlertsToday(nowUtc));
}
