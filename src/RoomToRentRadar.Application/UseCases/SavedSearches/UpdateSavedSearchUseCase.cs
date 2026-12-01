using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Application.UseCases.SavedSearches;

public sealed class UpdateSavedSearchUseCase : IUpdateSavedSearchUseCase
{
    private readonly ISavedSearchRepository _repository;
    private readonly TimeProvider _timeProvider;

    public UpdateSavedSearchUseCase(
        ISavedSearchRepository repository,
        TimeProvider? timeProvider = null)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<SavedSearchDto> ExecuteAsync(
        Guid userId,
        Guid savedSearchId,
        UpdateSavedSearchCommand command,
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

        if (command is null)
        {
            throw new RequestValidationException("request", "Request body is required.");
        }

        var existing = await _repository.GetByIdAsync(userId, savedSearchId, cancellationToken);
        if (existing is null)
        {
            throw new SavedSearchNotFoundException(savedSearchId);
        }

        var criteria = SavedSearchMapper.ToDomainCriteria(command.Criteria);
        var nowUtc = _timeProvider.GetUtcNow();

        try
        {
            existing.UpdateDetails(command.Name, criteria, nowUtc);
        }
        catch (InvalidSavedSearchException ex)
        {
            throw new RequestValidationException("savedSearch", ex.Message);
        }

        var updated = await _repository.UpdateAsync(existing, cancellationToken);
        return SavedSearchMapper.ToDto(updated, nowUtc);
    }
}
