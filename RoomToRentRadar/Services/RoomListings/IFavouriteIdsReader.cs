namespace RoomToRentRadar.Services.RoomListings;

public interface IFavouriteIdsReader
{
    Task<IReadOnlySet<string>> GetMyFavouriteIdsAsync(CancellationToken cancellationToken = default);
}
