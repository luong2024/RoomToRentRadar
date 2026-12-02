using RoomToRentRadar.Application.Mappers;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.SavedSearches;
using RoomToRentRadar.Ports.Contracts.Responses.SavedSearches;
using RoomToRentRadar.Ports.Inbound.UseCases.SavedSearches;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.SavedSearches;

public sealed class CreateSavedSearchUseCase : ICreateSavedSearchUseCase
{
    private readonly ISavedSearchRepository _repository;
    private readonly ICampusRepository _campusRepository;
    private readonly IClock _clock;

    public CreateSavedSearchUseCase(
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
        CreateSavedSearchRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(userId))
        {
            throw new DomainValidationException("UserId is required.", ProblemCodes.ValidationFailed);
        }

        var normalizedUserId = userId.Trim();
        var count = await _repository.CountByUserIdAsync(normalizedUserId, ct).ConfigureAwait(false);
        if (count >= SavedSearch.MaxPerUser)
        {
            throw new LimitExceededException(
                $"Maximum {SavedSearch.MaxPerUser} saved searches allowed per user.",
                ProblemCodes.LimitExceeded);
        }

        var criteria = await SavedSearchCriteriaBuilder
            .BuildAndValidateAsync(request.Criteria, _campusRepository, ct)
            .ConfigureAwait(false);

        var entity = SavedSearch.Create(
            id: Guid.NewGuid().ToString("D"),
            userId: normalizedUserId,
            name: request.Name,
            criteria: criteria,
            alertState: request.AlertState,
            utcNow: _clock.UtcNow);

        if (await _repository.ExistsByNameAsync(normalizedUserId, entity.Name, excludeSavedSearchId: null, ct).ConfigureAwait(false))
        {
            throw new ConcurrencyConflictException($"Saved search '{entity.Name}' already exists.");
        }

        await _repository.AddAsync(entity, ct).ConfigureAwait(false);
        return SavedSearchMapper.ToDto(entity);
    }
}
