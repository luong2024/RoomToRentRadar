using RoomToRentRadar.Ports.Inbound.UseCases.Favourites;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.Favourites;

/// <summary>
/// Removes a room from the authenticated user's favourites idempotently
/// (US06 AC1–AC2, UC-10, BR-FAV-02, <c>operationId: removeFavourite</c>).
/// </summary>
public sealed class RemoveFavouriteUseCase : IRemoveFavouriteUseCase
{
    private readonly IFavouriteRepository _favouriteRepository;

    public RemoveFavouriteUseCase(IFavouriteRepository favouriteRepository)
    {
        _favouriteRepository = favouriteRepository ?? throw new ArgumentNullException(nameof(favouriteRepository));
    }

    public async Task ExecuteAsync(string userId, string roomId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);

        if (string.IsNullOrWhiteSpace(roomId))
        {
            return;
        }

        await _favouriteRepository.RemoveAsync(userId.Trim(), roomId.Trim(), ct).ConfigureAwait(false);
    }
}
