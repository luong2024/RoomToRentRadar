using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Application.UseCases.SavedSearches;

public sealed class DeleteSavedSearchUseCase : IDeleteSavedSearchUseCase
{
    private const int MaxTombstoneRetries = 5;

    private readonly ISavedSearchRepository _repository;
    private readonly ISavedSearchAlertLogRepository _alertLogRepository;
    private readonly TimeProvider _timeProvider;

    public DeleteSavedSearchUseCase(
        ISavedSearchRepository repository,
        ISavedSearchAlertLogRepository alertLogRepository,
        TimeProvider? timeProvider = null)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _alertLogRepository = alertLogRepository ?? throw new ArgumentNullException(nameof(alertLogRepository));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task ExecuteAsync(
        Guid userId,
        Guid savedSearchId,
        CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty)
        {
            throw new RequestValidationException("userId", "User identifier cannot be empty.");
        }

        if (savedSearchId == Guid.Empty)
        {
            throw new RequestValidationException("savedSearchId", "Saved search identifier cannot be empty.");
        }

        // Step 1: Load saved search (including Deleting tombstone for retryable cleanup) or verify orphan ownership.
        var existing = await _repository.GetByIdIncludingDeletingAsync(userId, savedSearchId, cancellationToken);
        if (existing is null)
        {
            var orphanedLogs = await _alertLogRepository.GetBySavedSearchIdAsync(savedSearchId, cancellationToken);
            if (orphanedLogs.Count > 0 && orphanedLogs.All(record => record.UserId == userId))
            {
                await _alertLogRepository.DeleteBySavedSearchIdAsync(savedSearchId, cancellationToken);
                return;
            }

            throw new SavedSearchNotFoundException(savedSearchId);
        }

        // Step 2: Fence off the saved search with a Deleting tombstone BEFORE removing dedup alert logs.
        // This prevents new evaluations from running and preserves dedup history if tombstoning fails.
        for (var attempt = 0; attempt < MaxTombstoneRetries && !existing.IsDeleting; attempt++)
        {
            existing.MarkDeleting(_timeProvider.GetUtcNow());
            try
            {
                existing = await _repository.UpdateAsync(existing, cancellationToken);
                break;
            }
            catch (ConcurrencyConflictException) when (attempt + 1 < MaxTombstoneRetries)
            {
                existing = await _repository.GetByIdIncludingDeletingAsync(userId, savedSearchId, cancellationToken);
                if (existing is null)
                {
                    await _alertLogRepository.DeleteBySavedSearchIdAsync(savedSearchId, cancellationToken);
                    return;
                }
            }
        }

        // Step 3: Clean up alert logs while tombstone guarantees no new evaluations can target this search.
        await _alertLogRepository.DeleteBySavedSearchIdAsync(savedSearchId, cancellationToken);

        // Step 4: Hard-delete the tombstoned saved search and atomically decrement the user's quota counter.
        await _repository.DeleteAsync(userId, savedSearchId, cancellationToken);

        // Step 5: Final idempotent sweep in case an in-flight evaluator created a reservation right before Step 2.
        await _alertLogRepository.DeleteBySavedSearchIdAsync(savedSearchId, cancellationToken);
    }
}
