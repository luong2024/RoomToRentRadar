using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Application.UseCases.SavedSearches;

public sealed class GetSavedSearchByIdUseCase : IGetSavedSearchByIdUseCase
{
    private readonly ISavedSearchRepository _repository;
    private readonly TimeProvider _timeProvider;

    public GetSavedSearchByIdUseCase(
        ISavedSearchRepository repository,
        TimeProvider? timeProvider = null)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<SavedSearchDto> ExecuteAsync(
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
            throw new SavedSearchNotFoundException(savedSearchId);
        }

        return SavedSearchMapper.ToDto(existing, _timeProvider.GetUtcNow());
    }
}
