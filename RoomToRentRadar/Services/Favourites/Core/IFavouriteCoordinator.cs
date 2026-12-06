namespace RoomToRentRadar.Services.Favourites.Core;

/// <summary>
/// Coordinates optimistic favourite state, cross-screen synchronization, 5-second undo removals
/// (BR-FAV-03), and post-login resume (UC-10 A2) in pure C#.
/// </summary>
public interface IFavouriteCoordinator
{
    event EventHandler<FavouriteChangedEventArgs>? FavouriteChanged;

    bool IsFavourite(string roomId);

    bool IsPendingRemoval(string roomId);

    void TrackRoomState(string roomId, bool isFavourite);

    void ReplaceFavouriteSet(IEnumerable<string> favouriteRoomIds);

    void MergeCachedFavouriteSet(IEnumerable<string> cachedRoomIds)
    {
        foreach (var id in cachedRoomIds)
        {
            TrackRoomState(id, isFavourite: true);
        }
    }

    bool IsRemovedInSession(string roomId) => false;

    Task<FavouriteToggleOutcome> ToggleFavouriteAsync(
        string roomId,
        string roomTitle,
        bool? currentKnownState = null,
        CancellationToken ct = default);

    Task<FavouriteToggleOutcome> RemoveWithUndoAsync(
        string roomId,
        string roomTitle,
        CancellationToken ct = default);

    Task<bool> UndoPendingRemovalAsync(string roomId);

    Task FlushPendingRemovalsAsync(CancellationToken ct = default);

    void ClearPendingSignInRoom();
}
