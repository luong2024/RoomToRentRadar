using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Application.UseCases.SavedSearches;

public sealed class DeleteSavedSearchUseCase : IDeleteSavedSearchUseCase
{
    private readonly ISavedSearchRepository _repository;
    private readonly ISavedSearchAlertLogRepository _alertLogRepository;

    public DeleteSavedSearchUseCase(
        ISavedSearchRepository repository,
        ISavedSearchAlertLogRepository alertLogRepository)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _alertLogRepository = alertLogRepository ?? throw new ArgumentNullException(nameof(alertLogRepository));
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

        var existing = await _repository.GetByIdAsync(userId, savedSearchId, cancellationToken);
        if (existing is null)
        {
            // Support idempotent retry if the saved search was already removed in a previous attempt
            // while alert logs remained orphaned, without bypassing ownership verification.
            var orphanedLogs = await _alertLogRepository.GetBySavedSearchIdAsync(savedSearchId, cancellationToken);
            if (orphanedLogs.Count > 0 && orphanedLogs.All(record => record.UserId == userId))
            {
                await _alertLogRepository.DeleteBySavedSearchIdAsync(savedSearchId, cancellationToken);
                return;
            }

            throw new SavedSearchNotFoundException(savedSearchId);
        }

        // Clean up alert logs first so any transient failure leaves the saved search intact for retry.
        await _alertLogRepository.DeleteBySavedSearchIdAsync(savedSearchId, cancellationToken);

        var deleted = await _repository.DeleteAsync(userId, savedSearchId, cancellationToken);
        if (!deleted)
        {
            throw new SavedSearchNotFoundException(savedSearchId);
        }

        // Sweep any alert log that may have been created concurrently before deletion committed.
        await _alertLogRepository.DeleteBySavedSearchIdAsync(savedSearchId, cancellationToken);
    }
}
