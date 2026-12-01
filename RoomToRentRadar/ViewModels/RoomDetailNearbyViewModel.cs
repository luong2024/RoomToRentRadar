using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Models;
using RoomToRentRadar.Services.Api;
using RoomToRentRadar.Shared.Nearby;

namespace RoomToRentRadar.ViewModels;

public enum RoomDetailNearbyState
{
    Loading,
    Loaded,
    Unavailable,
    ListingGone,
    RateLimited,
    Error
}

public sealed record NearbyAmenityDisplayItem(string Name, string DistanceText);

public sealed record NearbyCategoryGroupItem(
    string CategoryLabel,
    IReadOnlyList<NearbyAmenityDisplayItem> Items);

public partial class RoomDetailNearbyViewModel : ObservableObject
{
    private static readonly CultureInfo VietnameseCulture = CultureInfo.GetCultureInfo("vi-VN");

    private readonly INearbyAmenitiesClient _nearbyClient;

    private CancellationTokenSource? _loadCancellation;
    private Guid? _listingId;

    public RoomDetailNearbyViewModel(INearbyAmenitiesClient nearbyClient)
    {
        _nearbyClient = nearbyClient;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLoadingVisible))]
    [NotifyPropertyChangedFor(nameof(IsLoadedVisible))]
    [NotifyPropertyChangedFor(nameof(IsUnavailableVisible))]
    [NotifyPropertyChangedFor(nameof(IsListingGoneVisible))]
    [NotifyPropertyChangedFor(nameof(IsRateLimitedVisible))]
    [NotifyPropertyChangedFor(nameof(IsErrorVisible))]
    public partial RoomDetailNearbyState State { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasGroups))]
    public partial IReadOnlyList<NearbyCategoryGroupItem> Groups { get; set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStaleVisible))]
    public partial bool IsStale { get; set; }

    [ObservableProperty]
    public partial string? StaleNote { get; set; }

    [ObservableProperty]
    public partial string? Attribution { get; set; }

    [ObservableProperty]
    public partial string? RateLimitedMessage { get; set; }

    public bool IsLoadingVisible => State == RoomDetailNearbyState.Loading;

    public bool IsLoadedVisible => State == RoomDetailNearbyState.Loaded;

    public bool IsUnavailableVisible => State == RoomDetailNearbyState.Unavailable;

    public bool IsListingGoneVisible => State == RoomDetailNearbyState.ListingGone;

    public bool IsRateLimitedVisible => State == RoomDetailNearbyState.RateLimited;

    public bool IsErrorVisible => State == RoomDetailNearbyState.Error;

    public bool HasGroups => Groups.Count > 0;

    public bool IsStaleVisible => IsStale && HasGroups;

    public void Initialize(Guid listingId)
    {
        // Reappearing while loaded keeps the previous amenities; a failed load is
        // retried and an interrupted load (page left mid-request) is restarted.
        if (_listingId == listingId
            && State is not (RoomDetailNearbyState.Loading or RoomDetailNearbyState.Error))
        {
            return;
        }

        _listingId = listingId;
        ResetContent();
        StartLoad();
    }

    public void Cancel() => _loadCancellation?.Cancel();

    [RelayCommand]
    private Task RetryAsync() => LoadAsync();

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task LoadAsync()
    {
        _loadCancellation?.Cancel();
        var cancellation = new CancellationTokenSource();
        _loadCancellation = cancellation;

        try
        {
            if (_listingId is not { } listingId)
            {
                return;
            }

            State = RoomDetailNearbyState.Loading;

            try
            {
                var result = await _nearbyClient.GetForListingAsync(listingId, cancellation.Token);

                if (cancellation.IsCancellationRequested)
                {
                    return;
                }

                if (result.Outcome == NearbyAmenitiesFetchOutcome.NotFound)
                {
                    ResetContent();
                    State = RoomDetailNearbyState.ListingGone;
                    return;
                }

                if (result.Outcome == NearbyAmenitiesFetchOutcome.RateLimited)
                {
                    ResetContent();
                    RateLimitedMessage = DescribeRateLimit(result.RetryAfter);
                    State = RoomDetailNearbyState.RateLimited;
                    return;
                }

                if (result.Amenities is null)
                {
                    ResetContent();
                    State = RoomDetailNearbyState.Error;
                    return;
                }

                Apply(result.Amenities);
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                // A newer request or a page exit replaced this one.
            }
            catch (Exception)
            {
                if (cancellation.IsCancellationRequested)
                {
                    return;
                }

                ResetContent();
                State = RoomDetailNearbyState.Error;
            }
        }
        finally
        {
            // Disposing here guarantees the request that owns this source has finished.
            if (ReferenceEquals(_loadCancellation, cancellation))
            {
                _loadCancellation = null;
            }

            cancellation.Dispose();
        }
    }

    private void StartLoad() => LoadCommand.Execute(null);

    private void Apply(NearbyAmenitiesDto amenities)
    {
        Groups = amenities.Groups
            .Where(group => group.Items.Count > 0)
            .Select(ToGroup)
            .ToList();
        IsStale = amenities.Stale;
        StaleNote = amenities.Stale
            ? "Dữ liệu tiện ích có thể chưa được cập nhật mới nhất."
            : null;
        Attribution = HasGroups ? amenities.Attribution : null;

        State = amenities.Unavailable || !HasGroups
            ? RoomDetailNearbyState.Unavailable
            : RoomDetailNearbyState.Loaded;
    }

    private void ResetContent()
    {
        Groups = [];
        IsStale = false;
        StaleNote = null;
        Attribution = null;
        RateLimitedMessage = null;
    }

    private static NearbyCategoryGroupItem ToGroup(NearbyAmenityGroupDto group)
        => new(
            AmenityCategoryLabels.Get(group.Category),
            group.Items
                .Select(item => new NearbyAmenityDisplayItem(item.Name, FormatDistance(item.DistanceM)))
                .ToList());

    private static string DescribeRateLimit(TimeSpan? retryAfter)
    {
        var seconds = retryAfter is { } delay
            ? (int)Math.Ceiling(delay.TotalSeconds)
            : 0;

        return seconds > 0
            ? $"Hệ thống đang nhận nhiều yêu cầu. Anh/Chị thử lại sau {seconds} giây nhé."
            : "Hệ thống đang nhận nhiều yêu cầu. Anh/Chị thử lại sau ít phút nhé.";
    }

    private static string FormatDistance(int meters)
        => meters >= 1000
            ? string.Create(VietnameseCulture, $"{meters / 1000d:0.#} km")
            : string.Create(VietnameseCulture, $"{meters} m");
}
