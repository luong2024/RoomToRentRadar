using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Application.UseCases.SavedSearches;

public sealed class CreateSavedSearchUseCase : ICreateSavedSearchUseCase
{
    private readonly ISavedSearchRepository _repository;
    private readonly TimeProvider _timeProvider;

    public CreateSavedSearchUseCase(
        ISavedSearchRepository repository,
        TimeProvider? timeProvider = null)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<SavedSearchDto> ExecuteAsync(
        Guid userId,
        CreateSavedSearchCommand command,
        CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty)
        {
            throw new RequestValidationException("userId", "User identifier cannot be empty.");
        }

        if (command is null)
        {
            throw new RequestValidationException("request", "Request body is required.");
        }

        var criteria = SavedSearchMapper.ToDomainCriteria(command.Criteria);
        var nowUtc = _timeProvider.GetUtcNow();

        SavedSearch savedSearch;
        try
        {
            savedSearch = SavedSearch.Create(
                userId: userId,
                name: command.Name,
                criteria: criteria,
                alertEnabled: command.AlertEnabled,
                dailyLimit: command.DailyLimit,
                nowUtc: nowUtc);
        }
        catch (InvalidSavedSearchException ex)
        {
            throw new RequestValidationException("savedSearch", ex.Message);
        }

        var (persisted, status) = await _repository.TryCreateWithQuotaAsync(
            savedSearch,
            SavedSearch.MaxSavedSearchesPerUser,
            cancellationToken);

        if (status == SavedSearchCreateStatus.QuotaExceeded || persisted is null)
        {
            throw new SavedSearchQuotaExceededException(SavedSearch.MaxSavedSearchesPerUser);
        }

        return SavedSearchMapper.ToDto(persisted, nowUtc);
    }
}
