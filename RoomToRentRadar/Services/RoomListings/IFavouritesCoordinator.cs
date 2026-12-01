namespace RoomToRentRadar.Services.RoomListings;

public readonly record struct FavouriteSessionStamp(long Epoch, Guid? UserId);

public interface IFavouritesCoordinator
{
    FavouriteSessionStamp CaptureSession();
    bool IsCurrentSession(FavouriteSessionStamp session);
    bool IsMutationInFlight(string roomId);
    Task<bool> SetFavouriteAsync(string roomId, bool isFavourite, FavouriteSessionStamp session);
}
