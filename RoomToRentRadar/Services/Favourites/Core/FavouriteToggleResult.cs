namespace RoomToRentRadar.Services.Favourites.Core;

public enum FavouriteToggleOutcome
{
    Added = 0,
    PendingRemoval = 1,
    Undone = 2,
    RequiresSignIn = 3,
    LimitExceeded = 4,
    Failed = 5,
    QueuedOffline = 6
}

public sealed class FavouriteChangedEventArgs : EventArgs
{
    public FavouriteChangedEventArgs(string roomId, bool isFavourite)
    {
        RoomId = roomId;
        IsFavourite = isFavourite;
    }

    public string RoomId { get; }

    public bool IsFavourite { get; }
}
