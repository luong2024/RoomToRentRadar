namespace RoomToRentRadar.Ports.Inbound.UseCases.Favourites;

/// <summary>
/// Removes a room from the authenticated user's favourites idempotently
/// (US06 AC1–AC2, UC-10, BR-FAV-02, <c>operationId: removeFavourite</c>).
/// </summary>
public interface IRemoveFavouriteUseCase
{
    Task ExecuteAsync(string userId, string roomId, CancellationToken ct = default);
}
