using CommunityToolkit.Mvvm.ComponentModel;
using RoomToRentRadar.Models;
using RoomToRentRadar.Services;

namespace RoomToRentRadar.ViewModels;

internal sealed partial class HomeComparisonState : ObservableObject
{
    private readonly IRoomComparisonStore _store;
    private CancellationTokenSource? _hintCancellation;

    public HomeComparisonState(IRoomComparisonStore store) => _store = store;

    [ObservableProperty]
    public partial string CompareHint { get; set; } = string.Empty;

    public int ComparisonCount => _store.Rooms.Count;

    public bool HasComparison => ComparisonCount > 0;

    public bool HasCompareHint => !string.IsNullOrEmpty(CompareHint);

    public bool Toggle(HomeListingItem listing)
    {
        if (_store.Contains(listing.Id))
        {
            _store.Remove(listing.Id);
        }
        else
        {
            var candidate = new ComparisonCandidate(
                listing.Id,
                listing.Title,
                listing.CoverPhotoUrl,
                listing.Price,
                listing.AreaM2);
            if (_store.TryAdd(candidate) == RoomComparisonAddResult.LimitReached)
            {
                ShowHint($"Chỉ so sánh được tối đa {_store.MaxRooms} phòng.");
                return false;
            }
        }

        listing.IsCompared = _store.Contains(listing.Id);
        NotifyStateChanged();
        return true;
    }

    public void Refresh(IEnumerable<HomeListingItem> listings)
    {
        foreach (var listing in listings)
        {
            listing.IsCompared = _store.Contains(listing.Id);
        }

        NotifyStateChanged();
    }

    partial void OnCompareHintChanged(string value) => OnPropertyChanged(nameof(HasCompareHint));

    private void NotifyStateChanged()
    {
        OnPropertyChanged(nameof(ComparisonCount));
        OnPropertyChanged(nameof(HasComparison));
    }

    private void ShowHint(string message)
    {
        CompareHint = message;
        _hintCancellation?.Cancel();
        _hintCancellation?.Dispose();
        var cancellation = new CancellationTokenSource();
        _hintCancellation = cancellation;
        _ = ClearHintAsync(cancellation.Token);
    }

    private async Task ClearHintAsync(CancellationToken token)
    {
        try
        {
            await Task.Delay(2500, token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        CompareHint = string.Empty;
    }
}
