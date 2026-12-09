namespace RoomToRentRadar.Services.RoomListings;

/// <summary>
/// Cross-screen signal used to refresh the Explore feed after a listing is published or updated.
/// </summary>
public interface IExploreRefreshNotifier
{
    event EventHandler? RefreshRequested;

    bool HasPendingRefresh { get; }

    void NotifyListingPublished();

    bool ConsumePendingRefresh();
}

public sealed class ExploreRefreshNotifier : IExploreRefreshNotifier
{
    private int _pendingRefresh;

    public event EventHandler? RefreshRequested;

    public bool HasPendingRefresh => Volatile.Read(ref _pendingRefresh) != 0;

    public void NotifyListingPublished()
    {
        Interlocked.Exchange(ref _pendingRefresh, 1);
        RefreshRequested?.Invoke(this, EventArgs.Empty);
    }

    public bool ConsumePendingRefresh() =>
        Interlocked.Exchange(ref _pendingRefresh, 0) != 0;
}
