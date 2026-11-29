using RoomToRentRadar.Application.Mappers;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.SavedSearches;
using RoomToRentRadar.Ports.Contracts.Responses.SavedSearches;
using RoomToRentRadar.Ports.Inbound.UseCases.SavedSearches;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.SavedSearches;

public sealed class SetSavedSearchAlertUseCase : ISetSavedSearchAlertUseCase
{
    private readonly ISavedSearchRepository _repository;
    private readonly IClock _clock;

    public SetSavedSearchAlertUseCase(ISavedSearchRepository repository, IClock clock)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(clock);
        _repository = repository;
        _clock = clock;
    }

    public async Task<SavedSearchDto> ExecuteAsync(
        string userId,
        string savedSearchId,
        SetAlertStateRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(savedSearchId))
        {
            throw new DomainValidationException("UserId and SavedSearchId are required.", ProblemCodes.ValidationFailed);
        }

        var entity = await _repository.GetOwnedByIdAsync(savedSearchId.Trim(), userId.Trim(), ct).ConfigureAwait(false);
        if (entity is null)
        {
            throw new EntityNotFoundException(ProblemCodes.NotFound, "Saved search was not found.");
        }

        var expectedVersion = entity.Version;
        entity.SetAlertState(request.AlertState, _clock.UtcNow);
        await _repository.UpdateAsync(entity, expectedVersion, ct).ConfigureAwait(false);

        return SavedSearchMapper.ToDto(entity);
    }
}
