using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Helpers;
using RoomToRentRadar.Services.Api;
using RoomToRentRadar.Shared.Amenities;

namespace RoomToRentRadar.ViewModels;

public enum RoomDetailAmenitiesState
{
    Hidden,
    Loading,
    Content,
    Empty,
    Unavailable
}

public sealed record AmenityChipItem(string Name, string DistanceText)
{
    public string DisplayText => $"{Name} • {DistanceText}";

    public string AccessibilityText => $"{Name}, khoảng cách {DistanceText.TrimStart('~')}";
}

public sealed record AmenityGroupSection(
    AmenityCategory Category,
    string Title,
    IReadOnlyList<AmenityChipItem> Items)
{
    public bool HasItems => Items.Count > 0;
}

/// <summary>
/// Listing-detail amenities section (US16 AC8, AC10). The section stays hidden
/// while the listing has no usable coordinates or when the API reports the
/// listing as gone, and it never blocks the rest of the detail page.
/// </summary>
public partial class RoomDetailAmenitiesViewModel : ObservableObject
{
    private static readonly CultureInfo VietnameseCulture = CultureInfo.GetCultureInfo("vi-VN");

    private readonly IAmenitiesApiClient _client;

    private CancellationTokenSource? _loadCancellation;
    private Guid? _listingId;

    public RoomDetailAmenitiesViewModel(IAmenitiesApiClient client)
    {
        _client = client;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSectionVisible))]
    [NotifyPropertyChangedFor(nameof(IsLoadingVisible))]
    [NotifyPropertyChangedFor(nameof(IsContentVisible))]
    [NotifyPropertyChangedFor(nameof(IsEmptyVisible))]
    [NotifyPropertyChangedFor(nameof(IsUnavailableVisible))]
    [NotifyPropertyChangedFor(nameof(IsStaleNoteVisible))]
    public partial RoomDetailAmenitiesState State { get; set; } = RoomDetailAmenitiesState.Hidden;

    [ObservableProperty]
    public partial IReadOnlyList<AmenityGroupSection> Groups { get; set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAttribution))]
    public partial string? Attribution { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStaleNoteVisible))]
    public partial bool IsStale { get; set; }

    [ObservableProperty]
    public partial string? StatusMessage { get; set; }

    // Six fixed projections of Groups. The page cannot nest one BindableLayout
    // inside another DataTemplate (Android renders those chips blank), so each
    // category block binds to a flat, single-level item source instead.
    public AmenityGroupSection Education => FindGroup(AmenityCategory.Education);

    public AmenityGroupSection Shopping => FindGroup(AmenityCategory.Shopping);

    public AmenityGroupSection Transport => FindGroup(AmenityCategory.Transport);

    public AmenityGroupSection Healthcare => FindGroup(AmenityCategory.Healthcare);

    public AmenityGroupSection Administration => FindGroup(AmenityCategory.Administration);

    public AmenityGroupSection FoodLeisure => FindGroup(AmenityCategory.FoodLeisure);

    public bool IsSectionVisible => State != RoomDetailAmenitiesState.Hidden;

    public bool IsLoadingVisible => State == RoomDetailAmenitiesState.Loading;

    public bool IsContentVisible => State == RoomDetailAmenitiesState.Content;

    public bool IsEmptyVisible => State == RoomDetailAmenitiesState.Empty;

    public bool IsUnavailableVisible => State == RoomDetailAmenitiesState.Unavailable;

    public bool IsStaleNoteVisible => IsStale && State == RoomDetailAmenitiesState.Content;

    public bool HasAttribution => !string.IsNullOrWhiteSpace(Attribution);

    partial void OnGroupsChanged(IReadOnlyList<AmenityGroupSection> value)
    {
        OnPropertyChanged(nameof(Education));
        OnPropertyChanged(nameof(Shopping));
        OnPropertyChanged(nameof(Transport));
        OnPropertyChanged(nameof(Healthcare));
        OnPropertyChanged(nameof(Administration));
        OnPropertyChanged(nameof(FoodLeisure));
    }

    private AmenityGroupSection FindGroup(AmenityCategory category)
        => Groups.FirstOrDefault(group => group.Category == category)
            ?? new AmenityGroupSection(category, string.Empty, []);

    public void Initialize(Guid listingId, double lat, double lng)
    {
        // A listing without usable coordinates omits the section (AC10).
        if (!IsUsableCoordinate(lat, lng))
        {
            _listingId = null;
            _loadCancellation?.Cancel();
            Reset();
            State = RoomDetailAmenitiesState.Hidden;
            return;
        }

        // Reappearing while content is already shown keeps it; a failed load is
        // retried and an interrupted load (page left mid-request) is restarted.
        if (_listingId == listingId
            && State is not (RoomDetailAmenitiesState.Loading or RoomDetailAmenitiesState.Unavailable))
        {
            return;
        }

        _listingId = listingId;
        StartLoad();
    }

    public void Cancel() => _loadCancellation?.Cancel();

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
                Reset();
                State = RoomDetailAmenitiesState.Hidden;
                return;
            }

            State = RoomDetailAmenitiesState.Loading;

            try
            {
                var result = await _client.GetForListingAsync(listingId, cancellation.Token);

                if (cancellation.IsCancellationRequested)
                {
                    return;
                }

                if (result.Outcome is AmenitiesFetchOutcome.NotFound
                    or AmenitiesFetchOutcome.MissingCoordinates)
                {
                    Reset();
                    State = RoomDetailAmenitiesState.Hidden;
                    return;
                }

                if (result.Outcome == AmenitiesFetchOutcome.RateLimited)
                {
                    Reset();
                    StatusMessage = DescribeRateLimit(result.RetryAfter);
                    State = RoomDetailAmenitiesState.Unavailable;
                    return;
                }

                if (result.Amenities is not { } amenities)
                {
                    ShowUnavailable();
                    return;
                }

                Attribution = amenities.Attribution;
                IsStale = amenities.Stale;

                if (amenities.Unavailable)
                {
                    ShowUnavailable();
                    return;
                }

                Groups = MapGroups(amenities.Groups);

                if (Groups.Count == 0)
                {
                    StatusMessage = DescribeEmptyRadius(amenities.Groups);
                    State = RoomDetailAmenitiesState.Empty;
                    return;
                }

                StatusMessage = null;
                State = RoomDetailAmenitiesState.Content;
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

                ShowUnavailable();
            }
        }
        finally
        {
            if (ReferenceEquals(_loadCancellation, cancellation))
            {
                _loadCancellation = null;
            }

            cancellation.Dispose();
        }
    }

    private void StartLoad() => LoadCommand.Execute(null);

    private void ShowUnavailable()
    {
        Groups = [];
        StatusMessage = "Chưa tải được tiện ích quanh đây. Anh/Chị thử lại nhé.";
        State = RoomDetailAmenitiesState.Unavailable;
    }

    private void Reset()
    {
        Groups = [];
        Attribution = null;
        IsStale = false;
        StatusMessage = null;
    }

    private static IReadOnlyList<AmenityGroupSection> MapGroups(
        IReadOnlyList<AmenityGroupDto> groups)
        => groups
            .Where(group => group.Items.Count > 0)
            .Select(group => new AmenityGroupSection(
                group.Category,
                AmenityCategoryLabels.Title(group.Category),
                group.Items
                    .Select(item => new AmenityChipItem(
                        item.Name,
                        AmenityDistanceFormatter.Format(item.DistanceKm)))
                    .ToList()))
            .ToList();

    private static string DescribeEmptyRadius(IReadOnlyList<AmenityGroupDto> groups)
    {
        if (groups.Count == 0)
        {
            return "Không tìm thấy tiện ích nào quanh khu vực này.";
        }

        var minRadius = groups.Min(group => group.RadiusKm);
        var maxRadius = groups.Max(group => group.RadiusKm);

        return Math.Abs(maxRadius - minRadius) < 0.05
            ? string.Create(VietnameseCulture, $"Không tìm thấy tiện ích nào trong bán kính {maxRadius:0.#} km.")
            : string.Create(
                VietnameseCulture,
                $"Không tìm thấy tiện ích nào trong bán kính {minRadius:0.#}–{maxRadius:0.#} km.");
    }

    private static string DescribeRateLimit(TimeSpan? retryAfter)
    {
        var seconds = retryAfter is { } delay
            ? (int)Math.Ceiling(delay.TotalSeconds)
            : 0;

        return seconds > 0
            ? $"Hệ thống đang nhận nhiều yêu cầu. Anh/Chị thử lại sau {seconds} giây nhé."
            : "Hệ thống đang nhận nhiều yêu cầu. Anh/Chị thử lại sau ít phút nhé.";
    }

    private static bool IsUsableCoordinate(double lat, double lng)
        => double.IsFinite(lat)
            && double.IsFinite(lng)
            && lat is >= -90d and <= 90d
            && lng is >= -180d and <= 180d
            && !(lat == 0d && lng == 0d);
}
