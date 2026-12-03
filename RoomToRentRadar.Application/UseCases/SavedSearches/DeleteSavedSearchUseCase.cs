using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Inbound.UseCases.SavedSearches;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.SavedSearches;

public sealed class DeleteSavedSearchUseCase : IDeleteSavedSearchUseCase
{
    private readonly ISavedSearchRepository _repository;

    public DeleteSavedSearchUseCase(ISavedSearchRepository repository)
    {
        ArgumentNullException.ThrowIfNull(repository);
        _repository = repository;
    }

    public async Task ExecuteAsync(string userId, string savedSearchId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(savedSearchId))
        {
            throw new DomainValidationException("UserId and SavedSearchId are required.", ProblemCodes.ValidationFailed);
        }

        var deleted = await _repository.DeleteOwnedAsync(savedSearchId.Trim(), userId.Trim(), ct).ConfigureAwait(false);
        if (!deleted)
        {
            throw new EntityNotFoundException(ProblemCodes.NotFound, "Saved search was not found.");
        }
    }
}
