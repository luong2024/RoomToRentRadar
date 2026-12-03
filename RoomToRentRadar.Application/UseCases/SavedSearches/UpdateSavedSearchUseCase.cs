using RoomToRentRadar.Application.Mappers;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.SavedSearches;
using RoomToRentRadar.Ports.Contracts.Responses.SavedSearches;
using RoomToRentRadar.Ports.Inbound.UseCases.SavedSearches;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.SavedSearches;

public sealed class UpdateSavedSearchUseCase : IUpdateSavedSearchUseCase
{
    private readonly ISavedSearchRepository _repository;
    private readonly ICampusRepository _campusRepository;
    private readonly IClock _clock;

    public UpdateSavedSearchUseCase(
        ISavedSearchRepository repository,
        ICampusRepository campusRepository,
        IClock clock)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(campusRepository);
        ArgumentNullException.ThrowIfNull(clock);
        _repository = repository;
        _campusRepository = campusRepository;
        _clock = clock;
    }

    public async Task<SavedSearchDto> ExecuteAsync(
        string userId,
        string savedSearchId,
        UpdateSavedSearchRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(savedSearchId))
        {
            throw new DomainValidationException("UserId and SavedSearchId are required.", ProblemCodes.ValidationFailed);
        }

        var normalizedUserId = userId.Trim();
        var normalizedId = savedSearchId.Trim();

        var entity = await _repository.GetOwnedByIdAsync(normalizedId, normalizedUserId, ct).ConfigureAwait(false);
        if (entity is null)
        {
            throw new EntityNotFoundException(ProblemCodes.NotFound, "Saved search was not found.");
        }

        var expectedVersion = entity.Version;
        var criteria = await SavedSearchCriteriaBuilder
            .BuildAndValidateAsync(request.Criteria, _campusRepository, ct)
            .ConfigureAwait(false);

        entity.Update(request.Name, criteria, _clock.UtcNow);

        if (await _repository.ExistsByNameAsync(normalizedUserId, entity.Name, excludeSavedSearchId: entity.Id, ct).ConfigureAwait(false))
        {
            throw new ConcurrencyConflictException($"Saved search '{entity.Name}' already exists.");
        }

        await _repository.UpdateAsync(entity, expectedVersion, ct).ConfigureAwait(false);
        return SavedSearchMapper.ToDto(entity);
    }
}
