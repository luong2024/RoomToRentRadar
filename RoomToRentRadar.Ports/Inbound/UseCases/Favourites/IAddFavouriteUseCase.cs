namespace RoomToRentRadar.Ports.Inbound.UseCases.Favourites;

/// <summary>
/// Saves a room to the authenticated user's favourites idempotently
/// (US06 AC1–AC2, UC-10, BR-FAV-01..02, <c>operationId: addFavourite</c>).
/// </summary>
public interface IAddFavouriteUseCase
{
    Task ExecuteAsync(string userId, string roomId, CancellationToken ct = default);
}
