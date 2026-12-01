using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;

namespace RoomToRentRadar.Application.UseCases.SavedSearches;

public sealed class GetMySavedSearchesUseCase : IGetMySavedSearchesUseCase
{
    private readonly ISavedSearchRepository _repository;
    private readonly TimeProvider _timeProvider;

    public GetMySavedSearchesUseCase(
        ISavedSearchRepository repository,
        TimeProvider? timeProvider = null)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<SavedSearchListResultDto> ExecuteAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty)
        {
            throw new RequestValidationException("userId", "User identifier cannot be empty.");
        }

        var nowUtc = _timeProvider.GetUtcNow();
        var items = await _repository.GetByUserIdAsync(userId, cancellationToken);

        var dtos = items
            .OrderByDescending(s => s.UpdatedAtUtc)
            .Select(s => SavedSearchMapper.ToDto(s, nowUtc))
            .ToList();

        return new SavedSearchListResultDto(dtos, dtos.Count);
    }
}
