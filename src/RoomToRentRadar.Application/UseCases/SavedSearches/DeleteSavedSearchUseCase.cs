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

        var deleted = await _repository.DeleteAsync(userId, savedSearchId, cancellationToken);
        if (!deleted)
        {
            throw new SavedSearchNotFoundException(savedSearchId);
        }

        await _alertLogRepository.DeleteBySavedSearchIdAsync(savedSearchId, cancellationToken);
    }
}
