using RoomToRentRadar.Application.Mappers;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Responses.SavedSearches;
using RoomToRentRadar.Ports.Inbound.UseCases.SavedSearches;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.SavedSearches;

public sealed class ListMySavedSearchesUseCase : IListMySavedSearchesUseCase
{
    private readonly ISavedSearchRepository _repository;

    public ListMySavedSearchesUseCase(ISavedSearchRepository repository)
    {
        ArgumentNullException.ThrowIfNull(repository);
        _repository = repository;
    }

    public async Task<IReadOnlyList<SavedSearchDto>> ExecuteAsync(string userId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(userId))
        {
            throw new DomainValidationException("UserId is required.", ProblemCodes.ValidationFailed);
        }

        var items = await _repository.ListByUserIdAsync(userId.Trim(), ct).ConfigureAwait(false);
        return items.Select(SavedSearchMapper.ToDto).ToArray();
    }
}
