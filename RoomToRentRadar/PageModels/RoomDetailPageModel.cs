using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Net;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Fonts;
using Microsoft.Extensions.Logging;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Abstractions.Rooms;
using RoomToRentRadar.Client.Adapters.Http;
using RoomToRentRadar.Converters;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Services;
using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.PageModels.Base;
using RoomToRentRadar.Pages.Controls.RoomDetail.Models;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Reviews;
using RoomToRentRadar.Ports.Contracts.Responses.Auth;
using RoomToRentRadar.Ports.Contracts.Responses.Photos;
using RoomToRentRadar.Ports.Contracts.Responses.Reviews;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Compare.Core;
using RoomToRentRadar.Services.Device.Core;
using RoomToRentRadar.Services.Favourites.Core;
using RoomToRentRadar.Services.Maps.Core;
using RoomToRentRadar.Services.Navigation.Core;
using RoomToRentRadar.Services.Search.Core;

namespace RoomToRentRadar.PageModels;

/// <summary>
/// Presentation PageModel for SCR-ROOM-01 (Room Detail) and SCR-ROOM-01-UNAVAILABLE (Unavailable Listing Handling).
/// Implements AC1-AC4 of US02, BR-LST-03, BR-LST-04a, BR-LST-08, BR-LST-10, BR-AUTH-07, BR-HR-01, BR-CNT-01.
/// </summary>
#if !UNIT_TESTS
[QueryProperty(nameof(RoomId), "roomId")]
[QueryProperty(nameof(CampusId), "campusId")]
#endif
public partial class RoomDetailPageModel : ObservableObject, IDisposable
{
    private const int RelativeDateLimitDays = 7;
    private const int ReviewsPageSize = 10;
    private const int MaxReviewCommentLength = 500;

    private readonly IRoomDetailGateway _roomDetailGateway;
    private readonly IRoomTravelTimesGateway _roomTravelTimesGateway;
    private readonly ISessionStore _sessionStore;
    private readonly INavigationService _navigation;
    private readonly IDeviceActions _deviceActions;
    private readonly IHouseRulesAcknowledgement _houseRulesAcknowledgement;
    private readonly IFavouriteGateway? _favouriteGateway;
    private readonly IFavouriteCoordinator? _favouriteCoordinator;
    private readonly ICompareTrayService? _compareTrayService;
    private readonly ISearchCriteriaStore? _searchCriteriaStore;
    private readonly ICachedRoomReader? _cachedRoomReader;
    private readonly IRoomReviewGateway? _roomReviewGateway;
    private readonly ILogger<RoomDetailPageModel>? _logger;
    private readonly IMapFocusStore? _mapFocus;
    private readonly PropertyChangedEventHandler _cultureChangedHandler;
    private Exception? _lastRefreshException;
    private UserProfileDto? _cachedUserProfile;
    private bool _disposed;
    private bool _isNavigatingToReport;

    private readonly List<AmenityDisplayItem> _allAmenities = [];
    private readonly List<RoomReviewDto> _loadedReviewDtos = [];
    private string _effectiveCampusId = "ICTU";
    private TravelTimesDto? _lastTravelTimes;
    private RoomReviewsPageDto? _lastReviewsPage;
    private int _reviewsPageNumber = 1;
    private int _reviewsTotalCount;
    private string? _editingReviewId;
    private string? _editingReviewConcurrencyToken;

    #region Query & Navigation Properties

    [ObservableProperty]
    public partial string RoomId { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? CampusId { get; set; }

    [ObservableProperty]
    public partial string CampusName { get; set; } = "ICTU";

    #endregion

    #region State & Visibility Properties

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsContentVisible))]
    public partial bool IsLoading { get; set; } = true;

    [ObservableProperty]
    public partial bool IsBusy { get; set; } = false;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsContentVisible))]
    public partial bool HasError { get; set; } = false;

    [ObservableProperty]
    public partial string ErrorMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsOffline { get; set; } = false;

    [ObservableProperty]
    public partial bool HasRefreshError { get; set; } = false;

    [ObservableProperty]
    public partial string RefreshErrorMessage { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsContentVisible))]
    public partial bool IsNotFound { get; set; } = false;

    public bool IsContentVisible => !IsLoading && !HasError && !IsNotFound;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowUnavailableDebugPreview))]
    [NotifyPropertyChangedFor(nameof(ShowDescription))]
    public partial bool IsAvailable { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowUnavailableReportLandlord))]
    public partial bool IsUnavailable { get; set; } = false;

#if DEBUG
    public bool IsDebugMode => true;
#else
    public bool IsDebugMode => false;
#endif

    public bool ShowUnavailableDebugPreview => IsDebugMode && IsAvailable;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsGuest))]
    public partial bool IsSignedIn { get; set; } = false;

    public bool IsGuest => !IsSignedIn;

    [ObservableProperty]
    public partial bool CanStartChat { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowUnavailableReportLandlord))]
    public partial bool CanReportLandlord { get; set; } = false;

    [ObservableProperty]
    public partial bool CanReportListing { get; set; } = true;

    /// <summary>US18 AC1: shows the fallback Report Landlord action beside Report Listing when LandlordBlockControl is hidden.</summary>
    public bool ShowUnavailableReportLandlord => IsUnavailable && CanReportLandlord;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FavouriteIconGlyph))]
    public partial bool IsFavourite { get; set; } = false;

    public string FavouriteIconGlyph => FluentUI.heart_24_regular;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CompareButtonDescription))]
    public partial bool IsInCompare { get; set; } = false;

    public string CompareButtonDescription => string.Format(
        AppResources.Culture ?? CultureInfo.CurrentCulture,
        AppResources.GetString(IsInCompare ? "Card_RemoveCompareDescription" : "Card_CompareDescription"),
        Room?.Title ?? Title);

    [ObservableProperty]
    public partial RoomDetailDto? Room { get; set; }

    #endregion

    #region Hero Gallery Properties

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CurrentPhotoIndexZeroBased))]
    public partial int CurrentPhotoIndex { get; set; } = 1;

    public int CurrentPhotoIndexZeroBased
    {
        get => Math.Max(0, CurrentPhotoIndex - 1);
        set
        {
            int oneBased = Photos.Count == 0
                ? 1
                : Math.Clamp(value + 1, 1, Photos.Count);
            if (CurrentPhotoIndex != oneBased)
            {
                CurrentPhotoIndex = oneBased;
            }
        }
    }

    partial void OnCurrentPhotoIndexChanged(int value)
    {
        PhotoCounterText = $"{value} / {TotalPhotosCount}";
    }

    [ObservableProperty]
    public partial int TotalPhotosCount { get; set; } = 1;

    [ObservableProperty]
    public partial string PhotoCounterText { get; set; } = "1 / 1";

    [ObservableProperty]
    public partial string? HeroCoverUrl { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoPhotos))]
    public partial bool HasPhotos { get; set; } = false;

    public bool HasNoPhotos => !HasPhotos;

    [ObservableProperty]
    public partial bool Is360Available { get; set; } = false;

    public ObservableCollection<PhotoDto> Photos { get; } = [];

    #endregion

    #region Title, Price & Deposit Properties

    [ObservableProperty]
    public partial string Title { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDescription))]
    [NotifyPropertyChangedFor(nameof(ShowDescription))]
    public partial string Description { get; set; } = string.Empty;

    public bool HasDescription => !string.IsNullOrWhiteSpace(Description);

    public bool ShowDescription => IsAvailable && HasDescription;

    [ObservableProperty]
    public partial string PriceFormatted { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string PeriodFormatted { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DepositFormatted { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DepositShortFormatted { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string PriceShortFormatted { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string StatusBadgeText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string UpdatedAgoText { get; set; } = string.Empty;

    #endregion

    #region Key Facts & Monthly Costs Collections

    public ObservableCollection<KeyFactItem> KeyFacts { get; } = [];

    public ObservableCollection<KeyFactRowItem> KeyFactRows { get; } = [];

    public ObservableCollection<CostRowItem> CostBreakdownRows { get; } = [];

    [ObservableProperty]
    public partial string EstimatedTotalFormatted { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string EstimateNoteFormatted { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string OtherFeesNoteFormatted { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasOtherFeesNote { get; set; }

    #endregion

    #region Amenities Properties

    public ObservableCollection<AmenityDisplayItem> AmenitiesDisplayList { get; } = [];

    public ObservableCollection<AmenityRowItem> AmenityRows { get; } = [];

    [ObservableProperty]
    public partial bool IsAllAmenitiesExpanded { get; set; } = false;

    [ObservableProperty]
    public partial bool HasMoreAmenities { get; set; } = false;

    [ObservableProperty]
    public partial string SeeAllAmenitiesText { get; set; } = string.Empty;

    #endregion

    #region Safety Properties

    [ObservableProperty]
    public partial string SafetyScoreFormatted { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsSafetyVerified { get; set; } = false;

    public ObservableCollection<SafetyCheckItem> SafetyChecklist { get; } = [];

    #endregion

    #region House Rules Properties

    public ObservableCollection<HouseRuleItem> HouseRulesList { get; } = [];

    [ObservableProperty]
    public partial bool HasHouseRules { get; set; } = false;

    #endregion

    #region Location & Commute Properties

    [ObservableProperty]
    public partial string AddressFormatted { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string CommuteHeaderFormatted { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string StraightLineNotice { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsCommuteFallback { get; set; } = false;

    [ObservableProperty]
    public partial bool HasTravelTimes { get; set; } = false;

    [ObservableProperty]
    public partial double Latitude { get; set; } = 21.5851;

    [ObservableProperty]
    public partial double Longitude { get; set; } = 105.8066;

    public ObservableCollection<CommuteModeItem> CommuteTimes { get; } = [];

    /// <summary>The read-only map of the location card: the room's pin and nothing else (T05.6).</summary>
    [ObservableProperty]
    public partial MapScene LocationPreviewScene { get; set; } = MapScene.Empty;

    [ObservableProperty]
    public partial MapCamera? LocationPreviewCamera { get; set; }

    /// <summary>Set by the map when this room is shown over it, so a tap on the preview stays there.</summary>
    public Func<GeoPoint, Task>? ShowOnMap { get; set; }

    [RelayCommand]
    private Task OpenLocationOnMapAsync()
    {
        if (LocationPreviewScene.Pins is not [{ Position: var position }])
        {
            return Task.CompletedTask;
        }

        if (ShowOnMap is { } show)
        {
            return show(position);
        }

        _mapFocus?.Request(position);
        return _navigation.GoToTabAsync(AppRoutes.Map);
    }

    #endregion

    #region Landlord Properties

    [ObservableProperty]
    public partial string LandlordInitials { get; set; } = "LL";

    [ObservableProperty]
    public partial string LandlordName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string LandlordBadge { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? LandlordPhoneNumber { get; set; }

    [ObservableProperty]
    public partial string? LandlordZaloUrl { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPhoneOrZalo))]
    public partial bool CanCall { get; set; } = false;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPhoneOrZalo))]
    public partial bool CanZalo { get; set; } = false;

    public bool HasPhoneOrZalo => CanCall || CanZalo;

    [ObservableProperty]
    public partial bool IsHouseRulesSheetOpen { get; set; }

    [ObservableProperty]
    public partial HouseRulesSheetModel? HouseRulesSheet { get; set; }

    #endregion

    #region Unavailable State & Similar Rooms

    [ObservableProperty]
    public partial string UnavailableBannerText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string UnavailableSummaryFormatted { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ContactDisabledText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasSimilarRooms { get; set; } = false;

    public ObservableCollection<SimilarRoomDisplayModel> SimilarRooms { get; } = [];

    #endregion

    #region Reviews (US16 T16.2)

    [ObservableProperty]
    public partial bool IsReviewsLoading { get; set; }

    [ObservableProperty]
    public partial bool IsReviewsLoadingMore { get; set; }

    [ObservableProperty]
    public partial bool HasReviewsLoadError { get; set; }

    [ObservableProperty]
    public partial string ReviewsLoadErrorMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial RoomRatingSummaryDisplay? RatingSummary { get; set; }

    [ObservableProperty]
    public partial bool HasReviews { get; set; }

    [ObservableProperty]
    public partial bool HasNoReviews { get; set; }

    [ObservableProperty]
    public partial bool HasMoreReviews { get; set; }

    [ObservableProperty]
    public partial bool ShowSignInToReview { get; set; }

    [ObservableProperty]
    public partial bool CanWriteReview { get; set; }

    public ObservableCollection<RoomReviewItemModel> Reviews { get; } = [];

    [ObservableProperty]
    public partial bool IsReviewSheetOpen { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ReviewSheetTitle))]
    [NotifyPropertyChangedFor(nameof(ReviewSubmitButtonText))]
    public partial bool IsEditingReview { get; set; }

    [ObservableProperty]
    public partial bool IsSubmittingReview { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStar1Selected))]
    [NotifyPropertyChangedFor(nameof(IsStar2Selected))]
    [NotifyPropertyChangedFor(nameof(IsStar3Selected))]
    [NotifyPropertyChangedFor(nameof(IsStar4Selected))]
    [NotifyPropertyChangedFor(nameof(IsStar5Selected))]
    public partial int SelectedReviewRating { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ReviewCommentCounterText))]
    public partial string ReviewCommentInput { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasReviewFormError { get; set; }

    [ObservableProperty]
    public partial string ReviewFormErrorMessage { get; set; } = string.Empty;

    public bool IsStar1Selected => SelectedReviewRating >= 1;
    public bool IsStar2Selected => SelectedReviewRating >= 2;
    public bool IsStar3Selected => SelectedReviewRating >= 3;
    public bool IsStar4Selected => SelectedReviewRating >= 4;
    public bool IsStar5Selected => SelectedReviewRating >= 5;

    public string ReviewSheetTitle =>
        AppResources.GetString(IsEditingReview ? "RoomDetail_Reviews_EditorTitleEdit" : "RoomDetail_Reviews_EditorTitleNew");

    public string ReviewSubmitButtonText =>
        AppResources.GetString(IsEditingReview ? "RoomDetail_Reviews_UpdateButton" : "RoomDetail_Reviews_SubmitButton");

    public string ReviewCommentCounterText => string.Format(
        AppResources.Culture ?? CultureInfo.CurrentCulture,
        AppResources.GetString("RoomDetail_Reviews_CharCounter"),
        ReviewCommentInput?.Trim().Length ?? 0);

    #endregion

    public RoomDetailPageModel(
        IRoomDetailGateway roomDetailGateway,
        IRoomTravelTimesGateway roomTravelTimesGateway,
        ISessionStore sessionStore,
        INavigationService navigation,
        IDeviceActions deviceActions,
        IHouseRulesAcknowledgement houseRulesAcknowledgement,
        IFavouriteGateway? favouriteGateway = null,
        ISearchCriteriaStore? searchCriteriaStore = null,
        ILogger<RoomDetailPageModel>? logger = null,
        IFavouriteCoordinator? favouriteCoordinator = null,
        ICompareTrayService? compareTrayService = null,
        ICachedRoomReader? cachedRoomReader = null,
        IRoomReviewGateway? roomReviewGateway = null,
        IMapFocusStore? mapFocus = null)
    {
        _roomDetailGateway = roomDetailGateway ?? throw new ArgumentNullException(nameof(roomDetailGateway));
        _roomTravelTimesGateway = roomTravelTimesGateway ?? throw new ArgumentNullException(nameof(roomTravelTimesGateway));
        _sessionStore = sessionStore ?? throw new ArgumentNullException(nameof(sessionStore));
        _navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));
        _deviceActions = deviceActions ?? throw new ArgumentNullException(nameof(deviceActions));
        _houseRulesAcknowledgement = houseRulesAcknowledgement ?? throw new ArgumentNullException(nameof(houseRulesAcknowledgement));
        _favouriteGateway = favouriteGateway;
        _searchCriteriaStore = searchCriteriaStore;
        _logger = logger;
        _favouriteCoordinator = favouriteCoordinator;
        _compareTrayService = compareTrayService;
        _cachedRoomReader = cachedRoomReader;
        _roomReviewGateway = roomReviewGateway;
        _mapFocus = mapFocus;
        if (_favouriteCoordinator is not null)
        {
            _favouriteCoordinator.FavouriteChanged += OnCoordinatorFavouriteChanged;
        }

        if (_compareTrayService is not null)
        {
            _ = new WeakCompareTraySubscription<RoomDetailPageModel>(
                this,
                _compareTrayService,
                static target => target.SyncCompareState());
        }

        _cultureChangedHandler = (_, _) => OnCultureChanged();
        LocalizedStrings.Instance.PropertyChanged += _cultureChangedHandler;
    }

    #region Initialization & Data Loading

    [RelayCommand]
    public Task InitializeAsync() => LoadRoomAsync(showSkeleton: true, showPullSpinner: false);

    [RelayCommand]
    public Task RefreshAsync() => LoadRoomAsync(showSkeleton: false, showPullSpinner: true);

    private async Task LoadRoomAsync(bool showSkeleton, bool showPullSpinner)
    {
        IsHouseRulesSheetOpen = false;
        IsReviewSheetOpen = false;
        _favouriteCoordinator?.ClearPendingSignInRoom();
        if (_compareTrayService is not null)
        {
            await _compareTrayService.EnsureLoadedAsync();
        }
        if (string.IsNullOrWhiteSpace(RoomId))
        {
            ResetReviewsState();
            IsLoading = false;
            IsBusy = false;
            IsNotFound = true;
            return;
        }

        if (Room is null || !string.Equals(Room.Id, RoomId.Trim(), StringComparison.Ordinal))
        {
            ResetReviewsState();
        }

        var showingSpinner = false;
        try
        {
            HasError = false;
            IsNotFound = false;
            ErrorMessage = string.Empty;
            IsOffline = false;
            HasRefreshError = false;
            RefreshErrorMessage = string.Empty;
            _lastRefreshException = null;
            _lastTravelTimes = null;

            // Check authentication state for BR-AUTH-07 / BR-CNT-01 and resolve active campus (US09 AC2 / BR-CMP-02)
            IsSignedIn = await _sessionStore.HasValidTokenAsync();
            _cachedUserProfile = IsSignedIn ? await _sessionStore.GetCachedUserProfileAsync() : null;
            UpdateCanStartChat(Room);
            _effectiveCampusId = await ResolveEffectiveCampusIdAsync();
            CampusName = _effectiveCampusId.ToUpperInvariant();

            if (showSkeleton && Room is null && _cachedRoomReader is not null)
            {
                var cached = await _cachedRoomReader.PeekRoomDetailAsync(RoomId, _effectiveCampusId);
                if (cached is not null)
                {
                    Room = cached;
                    // Cache must never overwrite live favourite state held by FavouriteCoordinator (AC-10).
                    PopulateRoomDetails(cached, trackFavourite: false);
                    IsLoading = false;
                    IsBusy = false;
                }
            }

            if (Room is null && showSkeleton)
            {
                IsLoading = true;
            }
            else if (showPullSpinner)
            {
                IsBusy = true;
                showingSpinner = true;
            }

            // Load full room details via IRoomDetailGateway
            var detail = await _roomDetailGateway.GetRoomDetailAsync(RoomId, _effectiveCampusId);
            var previousRoom = Room;
            var hadDisplayedRoom = previousRoom is not null;
            var previousPhotoIndex = CurrentPhotoIndex;
            var previousAmenitiesExpanded = IsAllAmenitiesExpanded;

            _favouriteCoordinator?.TrackRoomState(detail.Id, detail.IsFavourite);

            if (hadDisplayedRoom && AreDetailsEquivalent(previousRoom!, detail))
            {
                Room = detail;
                UpdateCanStartChat(detail);
                IsFavourite = _favouriteCoordinator?.IsFavourite(detail.Id) ?? detail.IsFavourite;
            }
            else
            {
                Room = detail;
                PopulateRoomDetails(detail, trackFavourite: false);
                if (hadDisplayedRoom)
                {
                    CurrentPhotoIndex = Photos.Count == 0
                        ? 1
                        : Math.Clamp(previousPhotoIndex, 1, Photos.Count);
                    if (previousAmenitiesExpanded && !IsAllAmenitiesExpanded && HasMoreAmenities)
                    {
                        ToggleAllAmenities();
                    }
                }
            }

            // Load similar rooms (if unavailable), travel times (US09), and reviews (US16) concurrently
            if (IsUnavailable)
            {
                await Task.WhenAll(
                    LoadSimilarRoomsAsync(_effectiveCampusId),
                    LoadTravelTimesAsync(_effectiveCampusId),
                    LoadReviewsPageOneAsync(detail.Id));
            }
            else
            {
                await Task.WhenAll(
                    LoadTravelTimesAsync(_effectiveCampusId),
                    LoadReviewsPageOneAsync(detail.Id));
            }
        }
        catch (ApiException apiEx) when (apiEx.StatusCode == HttpStatusCode.NotFound || apiEx.ErrorCode == ProblemCodes.RoomNotFound)
        {
            Room = null;
            IsOffline = false;
            HasRefreshError = false;
            RefreshErrorMessage = string.Empty;
            HasError = false;
            IsNotFound = true;
            ErrorMessage = AppResources.GetString("RoomDetail_NotFoundMessage");
        }
        catch (Exception ex)
        {
            _lastRefreshException = ex;
            if (Room is not null)
            {
                HasError = false;
                if (ex is ApiException { IsNetworkError: true })
                {
                    IsOffline = true;
                    HasRefreshError = false;
                    RefreshErrorMessage = string.Empty;
                    if (_lastTravelTimes is null)
                    {
                        ApplyTravelTimes(null);
                    }
                }
                else
                {
                    IsOffline = false;
                    HasRefreshError = true;
                    RefreshErrorMessage = ErrorMessageMapper.Map(ex, null);
                }
            }
            else
            {
                IsOffline = false;
                HasRefreshError = false;
                HasError = true;
                ErrorMessage = ErrorMessageMapper.Map(ex, null);
            }
        }
        finally
        {
            IsLoading = false;
            if (showingSpinner)
            {
                IsBusy = false;
            }
        }
    }

    private void ShowLocationPreview(RoomDetailDto detail)
    {
        var position = new GeoPoint(detail.Location.Latitude, detail.Location.Longitude);
        LocationPreviewScene = new MapScene { Pins = [new MapPin(detail.Id, position, PriceFormatted)] };
        if (LocationPreviewCamera?.Center != position)
        {
            LocationPreviewCamera = new MapCamera(
                position, IMapFocusStore.RoomViewWidthMeters, (LocationPreviewCamera?.Version ?? 0) + 1);
        }
    }

    private static bool AreDetailsEquivalent(RoomDetailDto current, RoomDetailDto incoming)
    {
        var currentJson = JsonSerializer.Serialize(current with { IsFavourite = false }, ApiResponseReader.JsonOptions);
        var incomingJson = JsonSerializer.Serialize(incoming with { IsFavourite = false }, ApiResponseReader.JsonOptions);
        return string.Equals(currentJson, incomingJson, StringComparison.Ordinal);
    }

    private void PopulateRoomDetails(RoomDetailDto detail, bool trackFavourite = true)
    {
        UpdateCanStartChat(detail);
        Title = detail.Title;
        Description = detail.Description?.Trim() ?? string.Empty;
        if (_favouriteCoordinator is not null)
        {
            if (trackFavourite)
            {
                _favouriteCoordinator.TrackRoomState(detail.Id, detail.IsFavourite);
            }

            IsFavourite = _favouriteCoordinator.IsFavourite(detail.Id);
        }
        else
        {
            IsFavourite = detail.IsFavourite;
        }
        IsInCompare = _compareTrayService?.Contains(detail.Id) ?? false;
        OnPropertyChanged(nameof(CompareButtonDescription));
        Latitude = detail.Location.Latitude;
        Longitude = detail.Location.Longitude;

        // Availability state mapping (BR-LST-04a)
        IsAvailable = detail.Status == ListingStatus.Available;
        IsUnavailable = detail.Status is ListingStatus.Rented or ListingStatus.Unpublished;
        if (!IsUnavailable)
        {
            SimilarRooms.Clear();
            HasSimilarRooms = false;
        }

        // Pricing formatting: the header matches the room card; the cost table below keeps full amounts (ui-ux-spec §6)
        var culture = CultureInfo.CurrentCulture;
        PriceFormatted = CultureFormatting.FormatCompactMoney(detail.MonthlyRentVnd, culture);
        PeriodFormatted = AppResources.GetString("RoomDetail_PerMonth");
        PriceShortFormatted = CultureFormatting.FormatMonthlyPrice(detail.MonthlyRentVnd, culture);
        ShowLocationPreview(detail);
        UnavailableSummaryFormatted = $"{PriceShortFormatted} · {CultureFormatting.FormatArea(detail.AreaM2, culture)} · {RoomDetailSectionMapper.FormatRoomType(detail.RoomType)}";

        int depositMonths = detail.MonthlyRentVnd > 0 ? (int)Math.Round((double)detail.DepositVnd / detail.MonthlyRentVnd) : 1;
        string monthWord = depositMonths <= 1
            ? AppResources.GetString("RoomDetail_DepositMonth")
            : AppResources.GetString("RoomDetail_DepositMonths");
        string depositPeriod = string.Format(CultureInfo.CurrentCulture, monthWord, depositMonths);
        var deposit = CultureFormatting.FormatDepositMoney(detail.DepositVnd, culture);
        DepositFormatted = string.Format(culture, AppResources.GetString("RoomDetail_Deposit"), deposit, depositPeriod);
        DepositShortFormatted = string.Format(culture, AppResources.GetString("RoomDetail_DepositShort"), deposit);

        // Status badge & relative updated text
        StatusBadgeText = detail.Status switch
        {
            ListingStatus.Available when detail.IsVerified => AppResources.GetString("RoomDetail_VerifiedAvailable"),
            ListingStatus.Available => AppResources.GetString("RoomDetail_StatusAvailable"),
            ListingStatus.Rented => AppResources.GetString("RoomDetail_StatusRented"),
            ListingStatus.Unpublished => AppResources.GetString("RoomDetail_StatusUnpublished"),
            _ => AppResources.GetString("RoomDetail_StatusRented")
        };

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        int daysAgo = Math.Max(0, today.DayNumber - DateOnly.FromDateTime(detail.LastUpdatedAtUtc).DayNumber);
        // ui-ux-spec §6: relative for up to seven days, a date after that.
        var updatedOn = daysAgo > RelativeDateLimitDays
            ? CultureFormatting.FormatDate(detail.LastUpdatedAtUtc, culture, today)
            : null;
        UpdatedAgoText = daysAgo switch
        {
            0 => AppResources.GetString("RoomDetail_UpdatedToday"),
            1 => AppResources.GetString("RoomDetail_UpdatedYesterday"),
            _ when updatedOn is not null => string.Format(culture, AppResources.GetString("RoomDetail_UpdatedOn"), updatedOn),
            _ => string.Format(culture, AppResources.GetString("RoomDetail_UpdatedDaysAgo"), daysAgo)
        };

        // Unavailable banner text (SCR-ROOM-01-UNAVAILABLE)
        string relativeTime = daysAgo switch
        {
            0 => AppResources.GetString("RoomDetail_RelativeToday"),
            1 => AppResources.GetString("RoomDetail_RelativeYesterday"),
            _ when updatedOn is not null => string.Format(culture, AppResources.GetString("RoomDetail_RelativeOnDate"), updatedOn),
            _ => string.Format(culture, AppResources.GetString("RoomDetail_RelativeDaysAgo"), daysAgo)
        };
        UnavailableBannerText = detail.Status == ListingStatus.Unpublished
            ? AppResources.GetString("RoomDetail_UnavailableBannerGeneral")
            : string.Format(AppResources.GetString("RoomDetail_UnavailableBanner"), relativeTime);
        ContactDisabledText = AppResources.GetString("RoomDetail_ContactDisabled");

        // Photos gallery setup (sorted by SortOrder so carousel starts on cover)
        Photos.Clear();
        var orderedPhotos = detail.Photos.OrderBy(p => p.SortOrder).ToList();
        foreach (var photo in orderedPhotos)
        {
            Photos.Add(photo);
        }
        TotalPhotosCount = Math.Max(1, orderedPhotos.Count);
        CurrentPhotoIndex = 1;
        PhotoCounterText = $"{CurrentPhotoIndex} / {TotalPhotosCount}";
        HasPhotos = orderedPhotos.Count > 0;
        HeroCoverUrl = orderedPhotos.FirstOrDefault()?.OriginalUrl
            ?? orderedPhotos.FirstOrDefault()?.MediumUrl;
        Is360Available = orderedPhotos.Any(p => p.Kind == PhotoKind.Panorama);

        // Resolve campus label before building Key Facts and Commute sections (BR-CMP-02)
        CampusName = NormalizeCampusName(_effectiveCampusId);

        // Key Facts Grid (2x3)
        PopulateKeyFacts(detail);

        // Monthly Costs Card (BR-LST-03)
        PopulateMonthlyCosts(detail);

        // Amenities Section
        PopulateAmenities(detail.Amenities);

        // Safety Checklist Section (BR-LST-08)
        PopulateSafety(detail.Safety);

        // House Rules Section (BR-HR-01)
        PopulateHouseRules(detail.HouseRules);

        // Address & Commute
        AddressFormatted = $"{detail.Address.AddressLine}, {detail.Address.Ward}, {detail.Address.District}";
        UpdateCommuteNotices(detail.DistanceKm);

        // Landlord contact block
        PopulateLandlord(detail.Landlord);
    }

    private void PopulateKeyFacts(RoomDetailDto detail)
    {
        KeyFacts.Clear();
        foreach (var item in RoomDetailSectionMapper.BuildKeyFacts(detail, CampusName, CultureInfo.CurrentCulture))
        {
            KeyFacts.Add(item);
        }

        UpdateKeyFactRows();
    }

    private void UpdateKeyFactRows()
    {
        KeyFactRows.Clear();
        foreach (var row in RoomDetailSectionMapper.GroupKeyFactRows(KeyFacts))
        {
            KeyFactRows.Add(row);
        }
    }

    private void PopulateMonthlyCosts(RoomDetailDto detail)
    {
        CostBreakdownRows.Clear();
        var culture = CultureInfo.CurrentCulture;
        foreach (var row in RoomDetailSectionMapper.BuildCostBreakdownRows(detail, culture))
        {
            CostBreakdownRows.Add(row);
        }

        // Total & Other Fees Note (BR-LST-03)
        var utils = detail.Utilities;
        EstimatedTotalFormatted = string.Format(culture, AppResources.GetString("RoomDetail_EstimatedMonthlyFormat"), CultureFormatting.FormatCompactMoney(utils.EstimatedMonthlyTotalVnd, culture));
        EstimateNoteFormatted = AppResources.GetString("RoomDetail_EstimateNote");
        HasOtherFeesNote = !string.IsNullOrWhiteSpace(utils.OtherFeesNote);
        OtherFeesNoteFormatted = HasOtherFeesNote
            ? string.Format(culture, AppResources.GetString("RoomDetail_OtherFeesFormat"), utils.OtherFeesNote!.Trim())
            : string.Empty;
    }

    private void PopulateAmenities(IReadOnlyList<Amenity> amenities)
    {
        _allAmenities.Clear();
        AmenitiesDisplayList.Clear();

        _allAmenities.AddRange(RoomDetailSectionMapper.BuildAmenities(amenities));

        HasMoreAmenities = _allAmenities.Count > 8;
        SeeAllAmenitiesText = string.Format(AppResources.GetString("RoomDetail_SeeAllAmenities"), _allAmenities.Count);

        foreach (var item in _allAmenities.Take(8))
        {
            AmenitiesDisplayList.Add(item);
        }

        UpdateAmenityRows();
    }

    private void UpdateAmenityRows()
    {
        AmenityRows.Clear();
        foreach (var row in RoomDetailSectionMapper.GroupAmenityRows(AmenitiesDisplayList))
        {
            AmenityRows.Add(row);
        }
    }

    private void PopulateSafety(SafetyDto safety)
    {
        SafetyChecklist.Clear();
        IsSafetyVerified = safety.IsVerified;
        var (scoreFormatted, items) = RoomDetailSectionMapper.BuildSafetyChecklist(safety);
        SafetyScoreFormatted = scoreFormatted;
        foreach (var item in items)
        {
            SafetyChecklist.Add(item);
        }
    }

    private void PopulateHouseRules(HouseRulesDto? rules)
    {
        HouseRulesList.Clear();
        var items = RoomDetailSectionMapper.BuildHouseRules(rules);
        HasHouseRules = items.Count > 0;
        foreach (var item in items)
        {
            HouseRulesList.Add(item);
        }
    }

    private void PopulateLandlord(LandlordContactDto landlord)
    {
        LandlordName = landlord.DisplayName;
        LandlordInitials = RoomDetailSectionMapper.ExtractInitials(landlord.DisplayName);
        string since = landlord.MemberSinceUtc.ToString("MMM yyyy", CultureInfo.CurrentCulture);
        LandlordBadge = string.Format(CultureInfo.CurrentCulture, AppResources.GetString("RoomDetail_VerifiedLandlordSince"), since);

        LandlordPhoneNumber = landlord.PhoneNumber;
        LandlordZaloUrl = landlord.ZaloUrl;

        CanCall = !string.IsNullOrWhiteSpace(landlord.PhoneNumber);
        CanZalo = !string.IsNullOrWhiteSpace(landlord.ZaloUrl);
    }

    private static string FullMoney(long amountVnd) =>
        CultureFormatting.FormatCurrency(amountVnd, CultureInfo.CurrentCulture);

    private async Task<string> ResolveEffectiveCampusIdAsync()
    {
        if (!string.IsNullOrWhiteSpace(CampusId))
        {
            return CampusId.Trim();
        }

        if (!string.IsNullOrWhiteSpace(_searchCriteriaStore?.Current.CampusId))
        {
            return _searchCriteriaStore.Current.CampusId.Trim();
        }

        var profile = await _sessionStore.GetCachedUserProfileAsync();
        if (!string.IsNullOrWhiteSpace(profile?.SelectedCampusId))
        {
            return profile.SelectedCampusId.Trim();
        }

        return "ICTU";
    }

    private async Task LoadSimilarRoomsAsync(string campusId)
    {
        try
        {
            SimilarRooms.Clear();
            if (Room is not { } viewedRoom)
            {
                HasSimilarRooms = false;
                return;
            }

            var similar = await _roomDetailGateway.GetSimilarRoomsAsync(RoomId, campusId);
            foreach (var card in similar)
            {
                // US02 AC3 / BR-LST-10: card.DistanceKm is distance to campus; compute straight-line distance from the viewed room.
                double distanceFromRoomKm = HaversineDistanceCalculator.CalculateDistanceKm(
                    viewedRoom.Location.Latitude,
                    viewedRoom.Location.Longitude,
                    card.Latitude,
                    card.Longitude);

                SimilarRooms.Add(new SimilarRoomDisplayModel(
                    card.Id,
                    card.Title,
                    CultureFormatting.FormatMonthlyPrice(card.MonthlyRentVnd, CultureInfo.CurrentCulture),
                    RoomDetailSectionMapper.FormatDistanceFromRoom(distanceFromRoomKm, CultureInfo.CurrentCulture),
                    card.CoverThumbUrl));
            }
            HasSimilarRooms = SimilarRooms.Count > 0;
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Failed to load similar rooms for room {RoomId}", RoomId);
            HasSimilarRooms = false;
        }
    }

    private async Task LoadTravelTimesAsync(string campusId)
    {
        try
        {
            var travel = await _roomTravelTimesGateway.GetRoomTravelTimesAsync(RoomId, campusId);
            _lastTravelTimes = travel;
            ApplyTravelTimes(travel);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Failed to load travel times for room {RoomId}", RoomId);
            _lastTravelTimes = null;
            ApplyTravelTimes(null);
        }
    }

    private void ApplyTravelTimes(TravelTimesDto? travel)
    {
        CommuteTimes.Clear();
        if (travel != null && !string.IsNullOrWhiteSpace(travel.CampusId))
        {
            CampusName = NormalizeCampusName(travel.CampusId);
        }

        var straightLineKm = travel?.StraightLineDistanceKm ?? Room?.DistanceKm ?? 0;
        UpdateCommuteNotices(straightLineKm);

        if (travel != null && !travel.IsFallback && travel.Items.Count > 0)
        {
            HasTravelTimes = true;
            IsCommuteFallback = false;

            foreach (var commuteItem in RoomDetailSectionMapper.BuildCommuteItems(travel.Items, CultureInfo.CurrentCulture))
            {
                CommuteTimes.Add(commuteItem);
            }

            return;
        }

        // US09 AC3 / BR-TRV-04: hide commute mode grid and display straight-line distance fallback.
        HasTravelTimes = false;
        IsCommuteFallback = true;
    }

    private static string NormalizeCampusName(string? campusId) =>
        string.IsNullOrWhiteSpace(campusId) ? "ICTU" : campusId.Trim().ToUpperInvariant();

    private void UpdateCommuteNotices(double straightLineDistanceKm)
    {
        var distanceFormatted = straightLineDistanceKm.ToString("0.0", CultureInfo.CurrentCulture);
        CommuteHeaderFormatted = string.Format(CultureInfo.CurrentCulture, AppResources.GetString("RoomDetail_GettingToCampus"), CampusName, distanceFormatted);
        StraightLineNotice = string.Format(CultureInfo.CurrentCulture, AppResources.GetString("RoomDetail_StraightLineNotice"), distanceFormatted, CampusName);
    }

    #endregion

    #region Action Commands

    [RelayCommand]
    public Task GoBackAsync() => _navigation.GoBackAsync();

    [RelayCommand]
    public Task ShareListingAsync()
    {
        if (Room == null) return Task.CompletedTask;
        // Shared text leaves the app, so it carries the full amount.
        var text = $"{Room.Title} - {FullMoney(Room.MonthlyRentVnd)} ({AddressFormatted})";
        return _deviceActions.ShareTextAsync(Room.Title, text);
    }

    [RelayCommand]
    public async Task ToggleCompareAsync()
    {
        if (Room == null || _compareTrayService is null)
        {
            return;
        }

        await CompareTrayInteractionHelper.ToggleWithReplacePromptAsync(
            _compareTrayService, _deviceActions, Room.Id, Room.Title);
        SyncCompareState();
    }

    public Task FlushPendingRemovalsAsync() =>
        _favouriteCoordinator?.FlushPendingRemovalsAsync() ?? Task.CompletedTask;

    [RelayCommand]
    public async Task ToggleFavouriteAsync()
    {
        if (Room == null) return;

        if (_favouriteCoordinator is not null)
        {
            var outcome = await _favouriteCoordinator.ToggleFavouriteAsync(Room.Id, Room.Title, IsFavourite);
            if (outcome == FavouriteToggleOutcome.RequiresSignIn)
            {
                var returnRoute = string.IsNullOrWhiteSpace(CampusId)
                    ? $"{AppRoutes.RoomDetail}?roomId={Uri.EscapeDataString(Room.Id)}"
                    : $"{AppRoutes.RoomDetail}?roomId={Uri.EscapeDataString(Room.Id)}&campusId={Uri.EscapeDataString(CampusId)}";
                await _navigation.RequireSignInAsync(returnRoute);
                return;
            }

            IsFavourite = _favouriteCoordinator.IsFavourite(Room.Id);
            return;
        }

        IsFavourite = !IsFavourite;
        if (_favouriteGateway != null && IsSignedIn)
        {
            try
            {
                if (IsFavourite)
                    await _favouriteGateway.AddFavouriteAsync(Room.Id);
                else
                    await _favouriteGateway.RemoveFavouriteAsync(Room.Id);
            }
            catch (Exception ex)
            {
                // Silently rollback on gateway failure
                _logger?.LogWarning(ex, "Failed to toggle favourite for room {RoomId}", Room.Id);
                IsFavourite = !IsFavourite;
            }
        }
    }

    [RelayCommand]
    public Task OpenGalleryAsync() =>
        _navigation.GoToAsync(BuildGalleryRoute(CurrentPhotoIndex));

    [RelayCommand]
    public Task Open360ViewAsync() =>
        _navigation.GoToAsync(BuildPanoramaRoute());

    private string BuildGalleryRoute(int photoIndex) => $"{BuildRoomGalleryQuery()}&index={photoIndex}";

    private string BuildPanoramaRoute() => $"{BuildRoomGalleryQuery()}&mode=panorama";

    private string BuildRoomGalleryQuery()
    {
        var query = $"{AppRoutes.RoomGallery}?roomId={Uri.EscapeDataString(RoomId)}";
        if (!string.IsNullOrWhiteSpace(CampusId))
        {
            query += $"&campusId={Uri.EscapeDataString(CampusId)}";
        }

        return query;
    }

    [RelayCommand]
    public void ToggleAllAmenities()
    {
        IsAllAmenitiesExpanded = !IsAllAmenitiesExpanded;
        AmenitiesDisplayList.Clear();
        var target = IsAllAmenitiesExpanded ? _allAmenities : _allAmenities.Take(8).ToList();
        foreach (var item in target)
        {
            AmenitiesDisplayList.Add(item);
        }
        UpdateAmenityRows();
        SeeAllAmenitiesText = IsAllAmenitiesExpanded
            ? AppResources.GetString("RoomDetail_CollapseAmenities")
            : string.Format(AppResources.GetString("RoomDetail_SeeAllAmenities"), _allAmenities.Count);
    }

    /// <summary>
    /// Opens the pre-contact house rules summary sheet on the first contact attempt per room on this device (BR-HR-03).
    /// </summary>
    public bool TryOpenHouseRulesSheet()
    {
        if (Room is not { } room || !IsSignedIn || !IsAvailable || room.HouseRules == null)
        {
            return false;
        }

        if (_houseRulesAcknowledgement.HasSeen(room.Id))
        {
            return false;
        }

        HouseRulesSheet = RoomDetailSectionMapper.BuildHouseRulesSheet(
            room.Landlord.DisplayName,
            room.HouseRules,
            CultureInfo.CurrentCulture);
        IsHouseRulesSheetOpen = true;
        return true;
    }

    [RelayCommand]
    public async Task CallLandlordAsync()
    {
        if (!IsSignedIn || string.IsNullOrWhiteSpace(LandlordPhoneNumber))
        {
            await PromptSignInAsync();
            return;
        }

        if (TryOpenHouseRulesSheet())
        {
            return;
        }

        await ExecuteCallLandlordAsync();
    }

    [RelayCommand]
    public async Task OpenZaloAsync()
    {
        if (!IsSignedIn || string.IsNullOrWhiteSpace(LandlordZaloUrl))
        {
            await PromptSignInAsync();
            return;
        }

        if (TryOpenHouseRulesSheet())
        {
            return;
        }

        await ExecuteOpenZaloAsync();
    }

    [RelayCommand]
    public async Task MessageLandlordAsync()
    {
        if (!IsSignedIn)
        {
            await PromptSignInAsync();
            return;
        }

        if (Room == null || !CanStartChat)
        {
            return;
        }

        if (TryOpenHouseRulesSheet())
        {
            return;
        }

        await ExecuteMessageLandlordAsync();
    }

    [RelayCommand]
    public async Task ConfirmCallAsync()
    {
        AcknowledgeAndCloseHouseRulesSheet();
        await ExecuteCallLandlordAsync();
    }

    [RelayCommand]
    public async Task ConfirmZaloAsync()
    {
        AcknowledgeAndCloseHouseRulesSheet();
        await ExecuteOpenZaloAsync();
    }

    [RelayCommand]
    public async Task ConfirmChatAsync()
    {
        AcknowledgeAndCloseHouseRulesSheet();
        if (!CanStartChat)
        {
            return;
        }

        await ExecuteMessageLandlordAsync();
    }

    [RelayCommand]
    public void CloseHouseRulesSheet()
    {
        IsHouseRulesSheetOpen = false;
    }

    private void AcknowledgeAndCloseHouseRulesSheet()
    {
        if (Room != null)
        {
            _houseRulesAcknowledgement.MarkSeen(Room.Id);
        }

        IsHouseRulesSheetOpen = false;
    }

    private async Task ExecuteCallLandlordAsync()
    {
        if (string.IsNullOrWhiteSpace(LandlordPhoneNumber))
        {
            return;
        }

        try
        {
            await _deviceActions.DialPhoneAsync(LandlordPhoneNumber);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Failed to open phone dialer for room {RoomId}", Room?.Id);
        }
    }

    private async Task ExecuteOpenZaloAsync()
    {
        if (string.IsNullOrWhiteSpace(LandlordZaloUrl))
        {
            return;
        }

        try
        {
            await _deviceActions.OpenUriAsync(LandlordZaloUrl);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Failed to open Zalo launcher for room {RoomId}", Room?.Id);
        }
    }

    private async Task ExecuteMessageLandlordAsync()
    {
        if (Room == null || !CanStartChat)
        {
            return;
        }

        // UC-17: the conversation screen starts (or reopens) the conversation for this listing (BR-CHT-01).
        var route = $"{AppRoutes.ChatConversation}?roomId={Uri.EscapeDataString(Room.Id)}";
        await _navigation.GoToAsync(route);
    }

    [RelayCommand]
    public async Task ReportListingAsync()
    {
        if (_isNavigatingToReport || !CanReportListing || Room == null)
        {
            return;
        }

        var targetRoomId = !string.IsNullOrWhiteSpace(Room.Id)
            ? Room.Id.Trim()
            : RoomId?.Trim();

        if (string.IsNullOrWhiteSpace(targetRoomId))
        {
            _logger?.LogWarning("Cannot navigate to report page because room id is missing.");
            return;
        }

        var route = $"{AppRoutes.RoomReport}?roomId={Uri.EscapeDataString(targetRoomId)}";
        var landlordId = Room.Landlord?.Id?.Trim();
        if (!string.IsNullOrWhiteSpace(landlordId))
        {
            route += $"&landlordId={Uri.EscapeDataString(landlordId)}";
        }
        _isNavigatingToReport = true;
        try
        {
            await _navigation.GoToAsync(route);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Failed to navigate to report page for room {RoomId}", targetRoomId);
        }
        finally
        {
            _isNavigatingToReport = false;
        }
    }

    [RelayCommand]
    public async Task ReportLandlordAsync()
    {
        if (_isNavigatingToReport || !CanReportLandlord || Room?.Landlord is null)
        {
            return;
        }

        var landlordId = Room.Landlord.Id?.Trim();
        if (string.IsNullOrWhiteSpace(landlordId))
        {
            _logger?.LogWarning("Cannot navigate to report user page because landlord id is missing.");
            return;
        }

        var route = $"{AppRoutes.UserReport}?targetType=User&userId={Uri.EscapeDataString(landlordId)}";
        var landlordName = Room.Landlord.DisplayName?.Trim();
        if (!string.IsNullOrWhiteSpace(landlordName))
        {
            route += $"&targetName={Uri.EscapeDataString(landlordName)}";
        }

        route += $"&targetRole={Uri.EscapeDataString(nameof(UserRole.Landlord))}";

        _isNavigatingToReport = true;
        try
        {
            await _navigation.GoToAsync(route);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Failed to navigate to report user page for landlord {LandlordId}", landlordId);
        }
        finally
        {
            _isNavigatingToReport = false;
        }
    }

    [RelayCommand]
    public Task PreviewUnavailableDemoAsync() => SelectSimilarRoomAsync("seed-da-thue");

    [RelayCommand]
    public Task SelectSimilarRoomAsync(string targetRoomId)
    {
        if (string.IsNullOrWhiteSpace(targetRoomId)) return Task.CompletedTask;
        var route = $"{AppRoutes.RoomDetail}?roomId={Uri.EscapeDataString(targetRoomId)}";
        if (!string.IsNullOrWhiteSpace(CampusId))
        {
            route += $"&campusId={Uri.EscapeDataString(CampusId)}";
        }

        return _navigation.GoToAsync(route);
    }

    [RelayCommand]
    public async Task PromptSignInAsync()
    {
        bool proceed = await _deviceActions.DisplayAlertAsync(
            AppResources.GetString("RoomDetail_SignInPromptTitle"),
            AppResources.GetString("RoomDetail_SignInPromptMessage"),
            AppResources.GetString("RoomDetail_SignInAction"),
            AppResources.GetString("Common_Ok"));

        if (proceed)
        {
            await _navigation.GoToAsync("//login");
        }
    }

    private void OnCultureChanged()
    {
        if (Room != null)
        {
            PopulateRoomDetails(Room, trackFavourite: false);
            ApplyTravelTimes(_lastTravelTimes);
            if (_lastReviewsPage is not null)
            {
                RebuildReviewsPresentation(_lastReviewsPage.Summary);
            }

            if (IsHouseRulesSheetOpen && Room.HouseRules != null)
            {
                HouseRulesSheet = RoomDetailSectionMapper.BuildHouseRulesSheet(
                    Room.Landlord.DisplayName,
                    Room.HouseRules,
                    CultureInfo.CurrentCulture);
            }
        }

        OnPropertyChanged(nameof(ReviewSheetTitle));
        OnPropertyChanged(nameof(ReviewSubmitButtonText));
        OnPropertyChanged(nameof(ReviewCommentCounterText));

        if (IsNotFound)
        {
            ErrorMessage = AppResources.GetString("RoomDetail_NotFoundMessage");
        }

        if (_lastRefreshException is not null)
        {
            var mapped = ErrorMessageMapper.Map(_lastRefreshException, null);
            if (HasError)
            {
                ErrorMessage = mapped;
            }

            if (HasRefreshError)
            {
                RefreshErrorMessage = mapped;
            }
        }
    }

    #endregion

    #region IDisposable

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (!_disposed)
        {
            if (disposing)
            {
                LocalizedStrings.Instance.PropertyChanged -= _cultureChangedHandler;
                if (_favouriteCoordinator is not null)
                {
                    _favouriteCoordinator.FavouriteChanged -= OnCoordinatorFavouriteChanged;
                }
            }
            _disposed = true;
        }
    }

    private void OnCoordinatorFavouriteChanged(object? sender, FavouriteChangedEventArgs e)
    {
        if (Room is not null && string.Equals(Room.Id, e.RoomId, StringComparison.Ordinal))
        {
            IsFavourite = e.IsFavourite;
        }
    }

    private void SyncCompareState()
    {
        if (_compareTrayService is null)
        {
            return;
        }

        var id = Room?.Id ?? RoomId;
        IsInCompare = !string.IsNullOrWhiteSpace(id) && _compareTrayService.Contains(id);
        OnPropertyChanged(nameof(CompareButtonDescription));
    }

    private void UpdateCanStartChat(RoomDetailDto? room)
    {
        if (!IsSignedIn || _cachedUserProfile is null)
        {
            CanStartChat = true;
            UpdateCanReportLandlord(room);
            UpdateReviewPermissions(room);
            return;
        }

        var isStudent = string.Equals(_cachedUserProfile.Role, nameof(UserRole.Student), StringComparison.OrdinalIgnoreCase);
        var isOwnListing = room is not null && string.Equals(_cachedUserProfile.Id, room.Landlord.Id, StringComparison.Ordinal);
        CanStartChat = isStudent && !isOwnListing;
        UpdateCanReportLandlord(room);
        UpdateReviewPermissions(room);
    }

    private void UpdateCanReportLandlord(RoomDetailDto? room)
    {
        var landlordId = room?.Landlord?.Id;
        if (string.IsNullOrWhiteSpace(landlordId))
        {
            CanReportLandlord = false;
            CanReportListing = true;
            return;
        }

        // BR-RPT-02 / BR-RPT-06 / US12 / US18 AC2: hide Report Listing & Report Landlord for the listing's own landlord; guests still see them (BR-AUTH-07).
        var isOwnListing = IsSignedIn
            && _cachedUserProfile is not null
            && string.Equals(_cachedUserProfile.Id, landlordId, StringComparison.Ordinal);
        CanReportLandlord = !isOwnListing;
        CanReportListing = !isOwnListing;
    }

    #region Review Operations (US16 T16.2)

    [RelayCommand]
    public Task RetryLoadReviewsAsync() =>
        Room is null ? Task.CompletedTask : LoadReviewsPageOneAsync(Room.Id);

    [RelayCommand]
    public async Task LoadMoreReviewsAsync()
    {
        if (_roomReviewGateway is null || Room is null || IsReviewsLoading || IsReviewsLoadingMore || !HasMoreReviews)
        {
            return;
        }

        IsReviewsLoadingMore = true;
        try
        {
            var nextPage = _reviewsPageNumber + 1;
            var page = await _roomReviewGateway.ListReviewsAsync(Room.Id, nextPage, ReviewsPageSize);
            _reviewsPageNumber = nextPage;
            _lastReviewsPage = page;
            _reviewsTotalCount = page.Reviews.TotalCount;

            foreach (var dto in page.Reviews.Items)
            {
                if (_loadedReviewDtos.All(existing => !string.Equals(existing.Id, dto.Id, StringComparison.Ordinal)))
                {
                    _loadedReviewDtos.Add(dto);
                }
            }

            RebuildReviewsPresentation(page.Summary);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Failed to load more reviews for room {RoomId}", Room.Id);
            await _deviceActions.DisplayToastAsync(MapReviewErrorMessage(ex));
        }
        finally
        {
            IsReviewsLoadingMore = false;
        }
    }

    [RelayCommand]
    public async Task SignInToReviewAsync()
    {
        if (Room is null)
        {
            return;
        }

        var returnRoute = string.IsNullOrWhiteSpace(CampusId)
            ? $"{AppRoutes.RoomDetail}?roomId={Uri.EscapeDataString(Room.Id)}"
            : $"{AppRoutes.RoomDetail}?roomId={Uri.EscapeDataString(Room.Id)}&campusId={Uri.EscapeDataString(CampusId)}";
        await _navigation.RequireSignInAsync(returnRoute);
    }

    [RelayCommand]
    public void OpenCreateReviewSheet()
    {
        if (!CanWriteReview)
        {
            return;
        }

        _editingReviewId = null;
        _editingReviewConcurrencyToken = null;
        IsEditingReview = false;
        SelectedReviewRating = 0;
        ReviewCommentInput = string.Empty;
        HasReviewFormError = false;
        ReviewFormErrorMessage = string.Empty;
        IsReviewSheetOpen = true;
    }

    [RelayCommand]
    public void OpenEditReviewSheet(RoomReviewItemModel? item)
    {
        if (item is null || !item.IsOwnReview)
        {
            return;
        }

        _editingReviewId = item.Id;
        _editingReviewConcurrencyToken = item.ConcurrencyToken;
        IsEditingReview = true;
        SelectedReviewRating = item.Rating;
        ReviewCommentInput = item.Comment ?? string.Empty;
        HasReviewFormError = false;
        ReviewFormErrorMessage = string.Empty;
        IsReviewSheetOpen = true;
    }

    [RelayCommand]
    public void CloseReviewSheet()
    {
        IsReviewSheetOpen = false;
        HasReviewFormError = false;
        ReviewFormErrorMessage = string.Empty;
    }

    [RelayCommand]
    public void SelectReviewStar(object? parameter)
    {
        var parsed = parameter switch
        {
            int i => i,
            string s when int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) => v,
            _ => 0
        };

        if (parsed is < 1 or > 5)
        {
            return;
        }

        SelectedReviewRating = parsed;
        if (HasReviewFormError && string.Equals(ReviewFormErrorMessage, AppResources.GetString("RoomDetail_Reviews_ValidationRating"), StringComparison.Ordinal))
        {
            HasReviewFormError = false;
            ReviewFormErrorMessage = string.Empty;
        }
    }

    [RelayCommand]
    public async Task SubmitReviewAsync()
    {
        if (IsSubmittingReview || _roomReviewGateway is null || Room is null)
        {
            return;
        }

        if (SelectedReviewRating is < 1 or > 5)
        {
            HasReviewFormError = true;
            ReviewFormErrorMessage = AppResources.GetString("RoomDetail_Reviews_ValidationRating");
            return;
        }

        var trimmedComment = string.IsNullOrWhiteSpace(ReviewCommentInput) ? null : ReviewCommentInput.Trim();
        if (trimmedComment is { Length: > MaxReviewCommentLength })
        {
            HasReviewFormError = true;
            ReviewFormErrorMessage = AppResources.GetString("RoomDetail_Reviews_ValidationCommentLength");
            return;
        }

        IsSubmittingReview = true;
        HasReviewFormError = false;
        ReviewFormErrorMessage = string.Empty;

        try
        {
            if (IsEditingReview)
            {
                if (string.IsNullOrWhiteSpace(_editingReviewId) || string.IsNullOrWhiteSpace(_editingReviewConcurrencyToken))
                {
                    HasReviewFormError = true;
                    ReviewFormErrorMessage = AppResources.GetString("RoomDetail_Reviews_ErrorGeneric");
                    return;
                }

                await _roomReviewGateway.UpdateReviewAsync(
                    Room.Id,
                    _editingReviewId,
                    _editingReviewConcurrencyToken,
                    new UpdateRoomReviewRequest(SelectedReviewRating, trimmedComment));
            }
            else
            {
                await _roomReviewGateway.CreateReviewAsync(
                    Room.Id,
                    new CreateRoomReviewRequest(SelectedReviewRating, trimmedComment));
            }

            IsReviewSheetOpen = false;
            await LoadReviewsPageOneAsync(Room.Id);
        }
        catch (ApiException apiEx) when (apiEx.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.PreconditionFailed or HttpStatusCode.PreconditionRequired)
        {
            var wasEditing = IsEditingReview;
            var editingId = _editingReviewId;
            await LoadReviewsPageOneAsync(Room.Id);

            if (wasEditing)
            {
                var refreshed = _loadedReviewDtos.FirstOrDefault(r => string.Equals(r.Id, editingId, StringComparison.Ordinal));
                if (refreshed is not null)
                {
                    _editingReviewConcurrencyToken = refreshed.ConcurrencyToken;
                    HasReviewFormError = true;
                    ReviewFormErrorMessage = MapReviewErrorMessage(apiEx, isEditing: true);
                }
                else
                {
                    IsReviewSheetOpen = false;
                    await _deviceActions.DisplayToastAsync(MapReviewErrorMessage(apiEx, isEditing: true));
                }
            }
            else
            {
                HasReviewFormError = true;
                ReviewFormErrorMessage = MapReviewErrorMessage(apiEx, isEditing: false);
            }
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Failed to submit review for room {RoomId}", Room.Id);
            HasReviewFormError = true;
            ReviewFormErrorMessage = MapReviewErrorMessage(ex, IsEditingReview);
        }
        finally
        {
            IsSubmittingReview = false;
        }
    }

    [RelayCommand]
    public async Task DeleteReviewAsync(RoomReviewItemModel? item)
    {
        if (item is null || !item.IsOwnReview || _roomReviewGateway is null || Room is null || IsSubmittingReview)
        {
            return;
        }

        var confirmed = await _deviceActions.DisplayAlertAsync(
            AppResources.GetString("RoomDetail_Reviews_DeleteConfirmTitle"),
            AppResources.GetString("RoomDetail_Reviews_DeleteConfirmMessage"),
            AppResources.GetString("RoomDetail_Reviews_DeleteButton"),
            AppResources.GetString("RoomDetail_Reviews_CancelButton"));

        if (!confirmed)
        {
            return;
        }

        IsSubmittingReview = true;
        try
        {
            await _roomReviewGateway.DeleteReviewAsync(Room.Id, item.Id);
            await LoadReviewsPageOneAsync(Room.Id);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Failed to delete review {ReviewId} for room {RoomId}", item.Id, Room.Id);
            await _deviceActions.DisplayToastAsync(MapReviewErrorMessage(ex));
        }
        finally
        {
            IsSubmittingReview = false;
        }
    }

    private async Task LoadReviewsPageOneAsync(string roomId)
    {
        if (_roomReviewGateway is null || string.IsNullOrWhiteSpace(roomId))
        {
            return;
        }

        IsReviewsLoading = true;
        HasReviewsLoadError = false;
        ReviewsLoadErrorMessage = string.Empty;
        HasNoReviews = false;

        try
        {
            var page = await _roomReviewGateway.ListReviewsAsync(roomId, 1, ReviewsPageSize);
            _reviewsPageNumber = 1;
            _lastReviewsPage = page;
            _reviewsTotalCount = page.Reviews.TotalCount;
            _loadedReviewDtos.Clear();
            _loadedReviewDtos.AddRange(page.Reviews.Items);

            RebuildReviewsPresentation(page.Summary);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Failed to load reviews for room {RoomId}", roomId);
            HasReviewsLoadError = true;
            ReviewsLoadErrorMessage = AppResources.GetString("RoomDetail_Reviews_LoadError");
            HasNoReviews = false;
        }
        finally
        {
            IsReviewsLoading = false;
        }
    }

    private void RebuildReviewsPresentation(RoomRatingSummaryDto summary)
    {
        var culture = AppResources.Culture ?? CultureInfo.CurrentCulture;
        var total = summary.TotalReviews;

        var rows = new List<StarBreakdownRowModel>(5)
        {
            BuildBreakdownRow(5, summary.Breakdown.FiveStars, total, culture),
            BuildBreakdownRow(4, summary.Breakdown.FourStars, total, culture),
            BuildBreakdownRow(3, summary.Breakdown.ThreeStars, total, culture),
            BuildBreakdownRow(2, summary.Breakdown.TwoStars, total, culture),
            BuildBreakdownRow(1, summary.Breakdown.OneStar, total, culture)
        };

        var totalText = total == 1
            ? AppResources.GetString("RoomDetail_Reviews_SingleCount")
            : string.Format(culture, AppResources.GetString("RoomDetail_Reviews_Count"), total);

        var avgText = summary.AverageRating is { } avg && total > 0
            ? avg.ToString("0.0", culture)
            : "0.0";

        RatingSummary = new RoomRatingSummaryDisplay(
            summary.AverageRating,
            total,
            avgText,
            totalText,
            rows);

        HasReviews = total > 0;
        HasNoReviews = total == 0;
        HasMoreReviews = _loadedReviewDtos.Count < _reviewsTotalCount;

        Reviews.Clear();
        var currentUserId = _cachedUserProfile?.Id;
        foreach (var dto in _loadedReviewDtos)
        {
            var isOwn = IsSignedIn
                && !string.IsNullOrWhiteSpace(currentUserId)
                && string.Equals(dto.StudentId, currentUserId, StringComparison.Ordinal);

            Reviews.Add(new RoomReviewItemModel(
                dto.Id,
                dto.StudentId,
                dto.StudentName,
                dto.Rating,
                dto.Comment,
                dto.UpdatedAtUtc.ToLocalTime().ToString("d", culture),
                dto.ConcurrencyToken,
                isOwn));
        }

        UpdateReviewPermissions(Room);
    }

    private static StarBreakdownRowModel BuildBreakdownRow(int stars, int count, int total, CultureInfo culture)
    {
        var ratio = total > 0 ? Math.Clamp((double)count / total, 0.0, 1.0) : 0.0;
        return new StarBreakdownRowModel(
            stars,
            count,
            ratio,
            stars.ToString(culture),
            count.ToString(culture));
    }

    private void UpdateReviewPermissions(RoomDetailDto? room)
    {
        if (room is null)
        {
            ShowSignInToReview = false;
            CanWriteReview = false;
            return;
        }

        if (!IsSignedIn || _cachedUserProfile is null)
        {
            ShowSignInToReview = true;
            CanWriteReview = false;
            return;
        }

        ShowSignInToReview = false;
        var isStudent = string.Equals(_cachedUserProfile.Role, nameof(UserRole.Student), StringComparison.OrdinalIgnoreCase);
        var isOwnListing = string.Equals(_cachedUserProfile.Id, room.Landlord.Id, StringComparison.Ordinal);
        var hasOwnReview = _loadedReviewDtos.Any(r => string.Equals(r.StudentId, _cachedUserProfile.Id, StringComparison.Ordinal));
        CanWriteReview = isStudent && !isOwnListing && !hasOwnReview;
    }

    private void ResetReviewsState()
    {
        _reviewsPageNumber = 1;
        _reviewsTotalCount = 0;
        _lastReviewsPage = null;
        _loadedReviewDtos.Clear();
        _editingReviewId = null;
        _editingReviewConcurrencyToken = null;
        Reviews.Clear();
        RatingSummary = null;
        HasReviews = false;
        HasNoReviews = false;
        HasMoreReviews = false;
        HasReviewsLoadError = false;
        ReviewsLoadErrorMessage = string.Empty;
        IsReviewsLoading = false;
        IsReviewsLoadingMore = false;
        IsReviewSheetOpen = false;
        HasReviewFormError = false;
        ReviewFormErrorMessage = string.Empty;
    }

    private static string MapReviewErrorMessage(Exception ex, bool isEditing = false) => ex switch
    {
        ApiException { IsNetworkError: true } => AppResources.GetString("RoomDetail_Reviews_ErrorNetwork"),
        ApiException { StatusCode: HttpStatusCode.Unauthorized } => AppResources.GetString("RoomDetail_Reviews_ErrorUnauthorized"),
        ApiException { StatusCode: HttpStatusCode.Forbidden } => AppResources.GetString("RoomDetail_Reviews_ErrorSelfRating"),
        ApiException { StatusCode: HttpStatusCode.Conflict } => AppResources.GetString(
            isEditing ? "RoomDetail_Reviews_ErrorConflict" : "RoomDetail_Reviews_ErrorDuplicate"),
        ApiException { StatusCode: HttpStatusCode.PreconditionFailed or HttpStatusCode.PreconditionRequired } =>
            AppResources.GetString("RoomDetail_Reviews_ErrorConflict"),
        _ => AppResources.GetString("RoomDetail_Reviews_ErrorGeneric")
    };

    #endregion

    #endregion
}
