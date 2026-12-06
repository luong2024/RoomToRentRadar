using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Globalization;
using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Core.Localization;
using RoomToRentRadar.Core.Models.Authentication;
using RoomToRentRadar.Models.RoomDetails;
using RoomToRentRadar.Services.RoomDetails;
using RoomToRentRadar.Services.RoomGallery;
using RoomToRentRadar.Services.RoomListings;
using RoomToRentRadar.Shared.Services;
using RoomToRentRadar.ViewModels.RoomGallery;

namespace RoomToRentRadar.ViewModels.RoomDetails;

public partial class RoomDetailViewModel : ObservableObject, IQueryAttributable
{
    private readonly IRoomDetailService _roomDetailService;
    private readonly IErrorHandler _errorHandler;
    private readonly IAuthenticationSessionService _sessionService;
    private readonly Func<string, Task>? _navigateAsync;
    private readonly Func<string, string, string, string?, Task<bool>>? _displayAlertAsync;
    private readonly IFavouriteIdsReader _favouriteIdsReader;
    private readonly IFavoriteFeedbackService? _favoriteFeedbackService;
    private readonly IFavouritesCoordinator _favouritesCoordinator;
    private readonly IListingReportService? _listingReportService;
    private readonly Func<string, string, Task<ReportListingDialogResult?>>? _openReportDialogAsync;
    private CancellationTokenSource? _loadCts;
    private CancellationTokenSource? _travelCts;
    private CancellationTokenSource? _houseRulesHistoryCts;
    private CancellationTokenSource? _houseRulesSaveCts;
    private readonly ITravelTimeService? _travelTimeService;
    private readonly RoomComparisonSelection? _comparisonSelection;
    private bool _travelPageActive = true;

    public RoomGalleryViewModel Gallery { get; }

    [ObservableProperty] public partial string DestinationLatitude { get; set; } = string.Empty;
    [ObservableProperty] public partial string DestinationLongitude { get; set; } = string.Empty;
    [ObservableProperty] public partial bool IsTravelInfoLoading { get; set; }
    [ObservableProperty] public partial string TravelInfoMessage { get; set; } = "Choose a destination to calculate travel information.";
    [ObservableProperty] public partial string DistanceText { get; set; } = string.Empty;
    [ObservableProperty] public partial string TravelTimeText { get; set; } = string.Empty;

    partial void OnDestinationLatitudeChanged(string value) => CancelTravelInfo();
    partial void OnDestinationLongitudeChanged(string value) => CancelTravelInfo();

    public string DestinationCoordinates =>
        string.IsNullOrEmpty(DestinationLatitude) || string.IsNullOrEmpty(DestinationLongitude)
            ? "No destination selected"
            : $"Destination: {DestinationLatitude}, {DestinationLongitude}";

    public async Task SelectDestinationAsync(double latitude, double longitude)
    {
        DestinationLatitude = latitude.ToString("F6", CultureInfo.InvariantCulture);
        DestinationLongitude = longitude.ToString("F6", CultureInfo.InvariantCulture);
        OnPropertyChanged(nameof(DestinationCoordinates));
        await LoadTravelInfoAsync();
    }
    private (string RoomId, long SessionEpoch, Guid? UserId)? _loadedFavoriteStatus;

    [ObservableProperty]
    public partial string Title { get; set; } = "Room details";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanToggleFavorite))]
    [NotifyPropertyChangedFor(nameof(CanReportListing))]
    [NotifyPropertyChangedFor(nameof(CanAddToComparison))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial bool IsNotFound { get; set; }

    [ObservableProperty]
    public partial bool HasLoadError { get; set; }

    [ObservableProperty]
    public partial string StatusMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string RoomId { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsFavorite { get; set; }

    [ObservableProperty]
    public partial bool IsFavoriteBusy { get; set; }

    [ObservableProperty]
    public partial string FavoriteErrorMessage { get; set; } = string.Empty;

    public bool CanToggleFavorite =>
        !IsBusy && !IsFavoriteBusy && Room is { } room &&
        (!_sessionService.IsAuthenticated || HasCurrentFavoriteStatus(room.Id));
    public bool HasFavoriteError => !string.IsNullOrWhiteSpace(FavoriteErrorMessage);
    public string FavoriteAccessibilityText => IsFavorite
        ? LocalizationResourceManager.Instance["Favorite_AccessibilityRemove"]
        : LocalizationResourceManager.Instance["Favorite_AccessibilityAdd"];

    partial void OnIsFavoriteChanged(bool value) => OnPropertyChanged(nameof(FavoriteAccessibilityText));
    partial void OnIsFavoriteBusyChanged(bool value) => OnPropertyChanged(nameof(CanToggleFavorite));
    partial void OnFavoriteErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasFavoriteError));

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanToggleFavorite))]
    [NotifyPropertyChangedFor(nameof(CanReportListing))]
    [NotifyPropertyChangedFor(nameof(CanAddToComparison))]
    public partial RoomDetailModel? Room { get; set; }

    [ObservableProperty]
    public partial string? ComparisonMessage { get; set; }

    public bool HasComparison => _comparisonSelection is not null;
    public bool CanAddToComparison => HasComparison && !IsBusy && Room is not null;
    public string ViewComparisonText => string.Format(
        LocalizationResourceManager.Instance.CurrentCulture,
        LocalizationResourceManager.Instance["Comparison_View"],
        _comparisonSelection?.GetRooms().Count ?? 0,
        RoomComparisonSelection.MaximumRooms);

    partial void OnRoomChanged(RoomDetailModel? value) => ComparisonMessage = null;

    public void RefreshComparison()
    {
        ComparisonMessage = null;
        OnPropertyChanged(nameof(ViewComparisonText));
    }

    [RelayCommand]
    private void AddToComparison()
    {
        if (!CanAddToComparison || Room is not { } room || _comparisonSelection is null)
        {
            return;
        }

        ComparisonMessage = LocalizationResourceManager.Instance[_comparisonSelection.Add(room) switch
        {
            AddRoomToComparisonResult.Added => "Comparison_Added",
            AddRoomToComparisonResult.AlreadySelected => "Comparison_Duplicate",
            AddRoomToComparisonResult.LimitReached => "Comparison_LimitReached",
            _ => "Comparison_UnavailableRoom"
        }];
        OnPropertyChanged(nameof(ViewComparisonText));
    }

    [RelayCommand]
    private Task OpenComparisonAsync() => NavigateAsync(AppRoutes.RoomComparison);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanReportListing))]
    public partial bool IsReportSubmitting { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanReportListing))]
    public partial bool HasSubmittedReport { get; set; }

    public bool CanReportListing => !IsBusy && !IsReportSubmitting && !HasSubmittedReport && Room is not null;

    internal Func<string, string, Task<ReportListingDialogResult?>>? ReportDialogHandler { get; set; }

    [ObservableProperty]
    public partial List<SimilarRoomModel> SimilarRooms { get; set; } = [];

    [ObservableProperty]
    public partial RoomHouseRulesModel? HouseRules { get; set; }

    [ObservableProperty]
    public partial List<HouseRulesVersionModel> HouseRulesHistory { get; set; } = [];

    [ObservableProperty]
    public partial bool IsHouseRulesHistoryVisible { get; set; }

    [ObservableProperty]
    public partial bool IsLoadingHistory { get; set; }

    [ObservableProperty]
    public partial bool IsEditHouseRulesVisible { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSaveHouseRules))]
    public partial bool IsSavingHouseRules { get; set; }

    [ObservableProperty]
    public partial string HouseRulesEditError { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string EditQuietHours { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string EditGuestPolicy { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string EditCookingRules { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string EditParkingRules { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string EditAdditionalRulesText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string EditChangeNote { get; set; } = string.Empty;

    public bool HasRoom => Room is not null;
    public bool IsLoadStateVisible => IsNotFound || HasLoadError;

    // Listing Status & Visibility (AC2, AC3)
    public bool IsAvailable => Room?.Status == ListingStatus.Available;
    public bool IsRented => Room?.Status == ListingStatus.Rented;
    public bool IsUnavailable => Room?.Status == ListingStatus.Unavailable;
    public bool IsAddressHidden => !IsAvailable;
    public bool CanBookOrContact => IsAvailable;
    public bool ShowSimilarRooms => IsRented || IsUnavailable;
    public string ListingStatusTitle => IsRented
        ? "This room has been rented"
        : IsUnavailable
            ? "This listing is unavailable"
            : string.Empty;
    public string ListingStatusMessage => Room?.UnavailableMessage ?? (IsRented
        ? "This room is no longer available. Browse similar available rooms below."
        : "This listing is temporarily unavailable. Browse similar available rooms below.");

    public bool HasLandlordContact => !string.IsNullOrWhiteSpace(Room?.LandlordPhone)
        && !Room.LandlordPhone.StartsWith("***", StringComparison.Ordinal);
    public bool CanCallLandlord => IsAvailable && HasLandlordContact;
    public string DisplayPhoneNumber => Room?.LandlordPhone ?? "Contact information is unavailable";

    // House Rules & Versioning (US11)
    public bool HasStructuredHouseRules => HouseRules is not null && !HouseRules.IsLegacyFallback;
    public bool ShowLegacyHouseRulesFallback =>
        !HasStructuredHouseRules && ((HouseRules?.AdditionalRules.Count ?? 0) > 0 || (Room?.HouseRules.Count ?? 0) > 0);
    public bool ShowEmptyHouseRulesState => !HasStructuredHouseRules && !ShowLegacyHouseRulesFallback;
    public string HouseRulesVersionText => HouseRules?.VersionBadgeText ?? "Legacy";
    public string HouseRulesSubtitleText => HasStructuredHouseRules
        ? HouseRules!.NaturalStatusText
        : "Building & living guidelines";
    public bool CanViewHouseRulesHistory => HasStructuredHouseRules;
    public bool HasHouseRulesHistory => HouseRulesHistory.Count > 0;
    public bool HasHouseRulesEditError => !string.IsNullOrWhiteSpace(HouseRulesEditError);
    public bool CanSaveHouseRules => !IsSavingHouseRules;
    public bool CanEditHouseRules
    {
        get
        {
            var user = _sessionService.CurrentUser;
            if (user is null || Room is null)
            {
                return false;
            }

            return string.Equals(user.Role, UserRoleConstants.Landlord, StringComparison.OrdinalIgnoreCase)
                && HouseRules?.LandlordId is Guid landlordId
                && landlordId != Guid.Empty
                && landlordId == user.Id;
        }
    }

    public RoomDetailViewModel(
        IRoomDetailService roomDetailService,
        IErrorHandler errorHandler,
        IAuthenticationSessionService sessionService,
        IFavouritesCoordinator favouritesCoordinator,
        IFavouriteIdsReader favouritesService,
        Func<string, Task>? navigateAsync = null,
        Func<string, string, string, string?, Task<bool>>? displayAlertAsync = null,
        IFavoriteFeedbackService? favoriteFeedbackService = null,
        IListingReportService? listingReportService = null,
        Func<string, string, Task<ReportListingDialogResult?>>? openReportDialogAsync = null,
        ITravelTimeService? travelTimeService = null,
        IRoomGalleryService? roomGalleryService = null,
        INavigationService? navigationService = null,
        RoomGalleryViewModel? galleryViewModel = null,
        RoomComparisonSelection? comparisonSelection = null)
    {
        _roomDetailService = roomDetailService ?? throw new ArgumentNullException(nameof(roomDetailService));
        _errorHandler = errorHandler ?? throw new ArgumentNullException(nameof(errorHandler));
        _sessionService = sessionService ?? throw new ArgumentNullException(nameof(sessionService));
        _favouritesCoordinator = favouritesCoordinator ?? throw new ArgumentNullException(nameof(favouritesCoordinator));
        _navigateAsync = navigateAsync;
        _displayAlertAsync = displayAlertAsync;
        _favouriteIdsReader = favouritesService ?? throw new ArgumentNullException(nameof(favouritesService));
        _favoriteFeedbackService = favoriteFeedbackService;
        _listingReportService = listingReportService;
        _openReportDialogAsync = openReportDialogAsync;
        _travelTimeService = travelTimeService;
        Gallery = galleryViewModel ?? new RoomGalleryViewModel(
            navigationService ?? new ShellNavigationService(),
            roomGalleryService);

        var weakViewModel = new WeakReference<RoomDetailViewModel>(this);

        EventHandler<AuthUser?>? currentUserChangedHandler = null;
        currentUserChangedHandler = (_, _) =>
        {
            if (weakViewModel.TryGetTarget(out var viewModel))
            {
                viewModel.OnPropertyChanged(nameof(CanEditHouseRules));
            }
            else
            {
                sessionService.CurrentUserChanged -= currentUserChangedHandler;
            }
        };
        sessionService.CurrentUserChanged += currentUserChangedHandler;

        PropertyChangedEventHandler? localizationHandler = null;
        localizationHandler = (_, args) =>
        {
            if (weakViewModel.TryGetTarget(out var viewModel))
            {
                if (string.Equals(args.PropertyName, nameof(LocalizationResourceManager.CurrentCulture), StringComparison.Ordinal))
                {
                    viewModel.OnPropertyChanged(nameof(FavoriteAccessibilityText));
                }
            }
            else
            {
                LocalizationResourceManager.Instance.PropertyChanged -= localizationHandler;
            }
        };
        LocalizationResourceManager.Instance.PropertyChanged += localizationHandler;
        _comparisonSelection = comparisonSelection;
    }

    public void CancelTravelInfo()
    {
        var previous = Interlocked.Exchange(ref _travelCts, null);
        previous?.Cancel();
        IsTravelInfoLoading = false;
        DistanceText = string.Empty;
        TravelTimeText = string.Empty;
        TravelInfoMessage = "Choose a destination on the map.";
    }

    public void PauseTravelInfo()
    {
        _travelPageActive = false;
        CancelTravelInfo();
    }

    public void ResumeTravelInfo() => _travelPageActive = true;

    [RelayCommand(AllowConcurrentExecutions = true)]
    public async Task LoadTravelInfoAsync()
    {
        CancelTravelInfo();
        var room = Room;
        if (room is null || _travelTimeService is null ||
            !double.TryParse(DestinationLatitude, NumberStyles.Float, CultureInfo.InvariantCulture, out var lat) ||
            !double.TryParse(DestinationLongitude, NumberStyles.Float, CultureInfo.InvariantCulture, out var lon))
        {
            TravelInfoMessage = "Choose a destination on the map.";
            return;
        }

        var current = new CancellationTokenSource();
        _travelCts = current;
        IsTravelInfoLoading = true;
        TravelInfoMessage = "Calculating travel time...";
        try
        {
            var info = await _travelTimeService.GetAsync(room.Id, room.Latitude, room.Longitude, lat, lon, current.Token);
            if (current.IsCancellationRequested || !ReferenceEquals(_travelCts, current) || !ReferenceEquals(Room, room)) return;
            if (info is null)
            {
                TravelInfoMessage = "Location unavailable. Unable to calculate distance.";
                return;
            }
            DistanceText = $"{info.DistanceKm:0.0} km";
            TravelTimeText = info.IsFallback ? "Travel time unavailable" : $"~{info.DurationMinutes} min driving";
            TravelInfoMessage = info.IsFallback ? "Straight-line distance" : "Driving route distance";
        }
        catch (OperationCanceledException) when (current.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (ReferenceEquals(_travelCts, current))
            {
                TravelInfoMessage = "Unable to calculate travel information.";
                _errorHandler.HandleError(ex);
            }
        }
        finally
        {
            if (ReferenceEquals(_travelCts, current))
            {
                _travelCts = null;
                IsTravelInfoLoading = false;
            }
            current.Dispose();
        }
    }

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("id", out var idObj) && idObj is not null)
        {
            var rawId = idObj.ToString() ?? string.Empty;
            var roomId = Uri.UnescapeDataString(rawId);
            if (string.Equals(RoomId, roomId, StringComparison.Ordinal) && IsBusy)
            {
                return;
            }

            RoomId = roomId;
            _ = LoadRoomDetailsCommand.ExecuteAsync(null);
        }
        else
        {
            RoomId = string.Empty;
            _ = LoadRoomDetailsCommand.ExecuteAsync(null);
        }
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    public async Task LoadRoomDetailsAsync()
    {
        CancelTravelInfo();
        CancelPendingHouseRulesOperations();
        ResetHouseRulesUiState();
        var currentCts = new CancellationTokenSource();
        var previousCts = Interlocked.Exchange(ref _loadCts, currentCts);
        previousCts?.Cancel();
        _loadedFavoriteStatus = null;

        if (string.IsNullOrWhiteSpace(RoomId))
        {
            IsBusy = false;
            Room = null;
            SimilarRooms = [];
            IsNotFound = true;
            HasLoadError = false;
            StatusMessage = "A room ID is required.";
            NotifyStatusPropertiesChanged();
            if (ReferenceEquals(_loadCts, currentCts))
            {
                _loadCts = null;
                currentCts.Dispose();
            }
            return;
        }

        var token = currentCts.Token;
        var roomId = RoomId;

        try
        {
            IsBusy = true;
            Room = null;
            HouseRules = null;
            HouseRulesHistory = [];
            Gallery.Reset();
            IsNotFound = false;
            HasLoadError = false;
            StatusMessage = string.Empty;
            SimilarRooms = [];
            NotifyStatusPropertiesChanged();

            var room = await _roomDetailService.GetRoomDetailAsync(roomId, token);

            if (token.IsCancellationRequested || !ReferenceEquals(_loadCts, currentCts))
            {
                return;
            }

            if (room is null)
            {
                Room = null;
                SimilarRooms = [];
                IsNotFound = true;
                HasLoadError = false;
                StatusMessage = "This room was not found or has been removed.";
                NotifyStatusPropertiesChanged();
                return;
            }

            Room = room;
            Title = room.Title;
            IsFavorite = false;
            FavoriteErrorMessage = string.Empty;
            HasSubmittedReport = false;
            if (_sessionService.IsAuthenticated)
            {
                var sessionEpoch = _sessionService.SessionEpoch;
                var userId = _sessionService.CurrentUser?.Id;
                try
                {
                    var favouriteIds = await _favouriteIdsReader.GetMyFavouriteIdsAsync(token);
                    token.ThrowIfCancellationRequested();
                    if (!ReferenceEquals(_loadCts, currentCts) || RoomId != roomId || !ReferenceEquals(Room, room))
                    {
                        return;
                    }

                    if (IsCurrentFavoriteSession(sessionEpoch, userId) && !HasCurrentFavoriteStatus(room.Id))
                    {
                        SetFavoriteStatus(room.Id, sessionEpoch, userId, favouriteIds.Contains(room.Id));
                    }
                }
                catch (Exception ex) when (!token.IsCancellationRequested)
                {
                    if (ReferenceEquals(_loadCts, currentCts) && RoomId == roomId && ReferenceEquals(Room, room) &&
                        IsCurrentFavoriteSession(sessionEpoch, userId) && !HasCurrentFavoriteStatus(room.Id))
                    {
                        FavoriteErrorMessage = LocalizationResourceManager.Instance["Favorite_StatusLoadError"];
                        _errorHandler.HandleError(ex);
                    }
                }

                if (_sessionService.IsAuthenticated && !IsCurrentFavoriteSession(sessionEpoch, userId) && !HasCurrentFavoriteStatus(room.Id))
                {
                    FavoriteErrorMessage = LocalizationResourceManager.Instance["Favorite_SessionChanged"];
                }
            }
            IsNotFound = false;
            HasLoadError = false;

            if (room.StructuredHouseRules is not null)
            {
                HouseRules = room.StructuredHouseRules;
            }
            else
            {
                try
                {
                    var loadedHouseRules = await _roomDetailService.GetHouseRulesAsync(room.Id, token);
                    token.ThrowIfCancellationRequested();
                    if (!ReferenceEquals(_loadCts, currentCts) || RoomId != roomId || !ReferenceEquals(Room, room))
                    {
                        return;
                    }

                    HouseRules = loadedHouseRules;
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    throw;
                }
                catch
                {
                    if (!ReferenceEquals(_loadCts, currentCts) || RoomId != roomId || !ReferenceEquals(Room, room))
                    {
                        return;
                    }

                    HouseRules = null;
                }
            }

            if (token.IsCancellationRequested || !ReferenceEquals(_loadCts, currentCts) || RoomId != roomId || !ReferenceEquals(Room, room))
            {
                return;
            }

            // Refresh computed properties
            NotifyStatusPropertiesChanged();

            // Similar rooms are included in the detail response. An empty list is a valid API result.
            SimilarRooms = room.SimilarRooms ?? [];

            await Gallery.LoadAsync(room.Id, IsAvailable, room.ImageUrls, room.Title, token);
            if (token.IsCancellationRequested || !ReferenceEquals(_loadCts, currentCts) || RoomId != roomId || !ReferenceEquals(Room, room))
            {
                return;
            }

            if (_travelPageActive) await LoadTravelInfoAsync();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // A newer navigation request superseded this load.
        }
        catch (Exception ex)
        {
            if (!token.IsCancellationRequested && ReferenceEquals(_loadCts, currentCts))
            {
                Room = null;
                SimilarRooms = [];
                IsNotFound = false;
                HasLoadError = true;
                StatusMessage = "Unable to load room details. Check your network connection and try again.";
                _errorHandler.HandleError(ex);
                NotifyStatusPropertiesChanged();
            }
        }
        finally
        {
            if (ReferenceEquals(_loadCts, currentCts))
            {
                IsBusy = false;
                _loadCts = null;
            }

            currentCts.Dispose();
        }
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    public async Task ToggleFavoriteAsync()
    {
        if (!CanToggleFavorite || Room is not { } room)
        {
            return;
        }
        if (!_sessionService.IsAuthenticated)
        {
            FavoriteErrorMessage = LocalizationResourceManager.Instance["Favorite_SignIn"];
            return;
        }
        var session = _favouritesCoordinator.CaptureSession();
        FavoriteErrorMessage = string.Empty;
        IsFavoriteBusy = true;
        try
        {
            if (IsFavorite)
            {
                if (!await _favouritesCoordinator.SetFavouriteAsync(room.Id, false, session))
                {
                    return;
                }

                if (Room?.Id == room.Id)
                {
                    IsFavorite = false;
                }

                if (_favoriteFeedbackService is not null && session.UserId is Guid)
                {
                    await _favoriteFeedbackService.ShowUndoAsync(
                        string.Format(LocalizationResourceManager.Instance.CurrentCulture,
                            LocalizationResourceManager.Instance["Favorite_Removed_Format"], room.Title),
                        LocalizationResourceManager.Instance["Favorite_Undo"],
                        () => RestoreFavouriteAsync(room, session));
                }
            }
            else
            {
                if (await _favouritesCoordinator.SetFavouriteAsync(room.Id, true, session) && Room?.Id == room.Id)
                {
                    IsFavorite = true;
                }
            }
        }
        catch (Exception ex)
        {
            FavoriteErrorMessage = LocalizationResourceManager.Instance["Favorite_UpdateError"];
            _errorHandler.HandleError(ex);
        }
        finally
        {
            IsFavoriteBusy = false;
        }
    }

    private bool IsCurrentFavoriteSession(long sessionEpoch, Guid? userId) =>
        _favouritesCoordinator.IsCurrentSession(new FavouriteSessionStamp(sessionEpoch, userId));

    private bool HasCurrentFavoriteStatus(string roomId) =>
        _loadedFavoriteStatus is { } status &&
        status.RoomId == roomId &&
        IsCurrentFavoriteSession(status.SessionEpoch, status.UserId);

    private void SetFavoriteStatus(string roomId, long sessionEpoch, Guid? userId, bool isFavorite)
    {
        _loadedFavoriteStatus = (roomId, sessionEpoch, userId);
        IsFavorite = isFavorite;
        OnPropertyChanged(nameof(CanToggleFavorite));
    }

    private async Task RestoreFavouriteAsync(RoomDetailModel room, FavouriteSessionStamp session)
    {
        if (!_favouritesCoordinator.IsCurrentSession(session) || IsFavoriteBusy || _favouritesCoordinator.IsMutationInFlight(room.Id))
        {
            return;
        }
        IsFavoriteBusy = true;
        try
        {
            if (!await _favouritesCoordinator.SetFavouriteAsync(room.Id, true, session))
            {
                return;
            }

            if (Room?.Id == room.Id)
            {
                SetFavoriteStatus(room.Id, session.Epoch, session.UserId, true);
                FavoriteErrorMessage = string.Empty;
            }

            if (_favoriteFeedbackService is not null)
            {
                await _favoriteFeedbackService.ShowMessageAsync(string.Format(LocalizationResourceManager.Instance.CurrentCulture,
                    LocalizationResourceManager.Instance["Favorite_Restored_Format"], room.Title));
            }
        }
        catch (Exception ex)
        {
            FavoriteErrorMessage = LocalizationResourceManager.Instance["Favorite_RestoreError"];
            _errorHandler.HandleError(ex);
        }
        finally
        {
            IsFavoriteBusy = false;
        }
    }

    [RelayCommand]
    public async Task SelectSimilarRoomAsync(SimilarRoomModel similarRoom)
    {
        if (similarRoom is null || string.IsNullOrWhiteSpace(similarRoom.Id)) return;

        var targetRoute = $"{AppRoutes.RoomDetail}?id={Uri.EscapeDataString(similarRoom.Id)}";
        await NavigateAsync(targetRoute);
    }

    /// <summary>
    /// Placeholder action for scheduling a viewing (US02 scope covers room details and listing status).
    /// Full appointment booking workflow is scheduled for the viewing management user story.
    /// </summary>
    [RelayCommand]
    public async Task BookInspectionAsync()
    {
        if (!CanBookOrContact)
        {
            return;
        }

        if (!_sessionService.IsAuthenticated)
        {
            await NavigateAsync($"//{AppRoutes.Login}");
            return;
        }

        await DisplayAlertAsync(
            "Coming Soon",
            "Viewing appointment scheduling is not available yet.",
            "OK",
            null);
    }

    private async Task<bool> DisplayAlertAsync(string title, string message, string accept, string? cancel)
    {
        try
        {
            if (_displayAlertAsync is not null)
            {
                return await _displayAlertAsync(title, message, accept, cancel);
            }

#if ANDROID || IOS || MACCATALYST || WINDOWS
            if (Shell.Current is not null)
            {
                if (cancel is null)
                {
                    await Shell.Current.DisplayAlertAsync(title, message, accept);
                    return true;
                }

                return await Shell.Current.DisplayAlertAsync(title, message, accept, cancel);
            }
#endif
        }
        catch (Exception ex)
        {
            _errorHandler.HandleError(ex);
        }

        return false;
    }

    [RelayCommand]
    public async Task CallLandlordAsync()
    {
        var phoneNumber = Room?.LandlordPhone;
        if (CanCallLandlord && !string.IsNullOrWhiteSpace(phoneNumber) && PhoneDialer.Default.IsSupported)
        {
            PhoneDialer.Default.Open(phoneNumber);
        }
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    public async Task ReportListingAsync()
    {
        if (Room is not { } room || IsBusy || IsReportSubmitting || HasSubmittedReport)
        {
            return;
        }

        if (!_sessionService.IsAuthenticated)
        {
            var signIn = await DisplayAlertAsync(
                "Sign in required",
                "Please sign in to report this listing.",
                "Sign in",
                "Cancel");
            if (signIn)
            {
                await NavigateAsync($"//{AppRoutes.Login}");
            }

            return;
        }

        var dialogHandler = _openReportDialogAsync ?? ReportDialogHandler;
        if (dialogHandler is null)
        {
            return;
        }

        ReportListingDialogResult? dialogResult;
        try
        {
            dialogResult = await dialogHandler(room.Id, room.Title);
        }
        catch (Exception ex)
        {
            _errorHandler.HandleError(ex);
            return;
        }

        if (dialogResult is null || _listingReportService is null)
        {
            return;
        }

        IsReportSubmitting = true;
        try
        {
            var result = await _listingReportService.SubmitReportAsync(
                room.Id,
                dialogResult.Reason,
                dialogResult.Note);

            if (result.IsSuccess)
            {
                HasSubmittedReport = true;
                await ShowFeedbackAsync(
                    "Report submitted",
                    "Thank you. Your report has been submitted for moderation review.");
                return;
            }

            if (result.IsDuplicate)
            {
                HasSubmittedReport = true;
            }

            await ShowFeedbackAsync(
                "Report could not be submitted",
                result.ErrorMessage ?? "Unable to submit report right now. Please try again.");
        }
        catch (Exception ex)
        {
            _errorHandler.HandleError(ex);
            await ShowFeedbackAsync(
                "Report could not be submitted",
                "Unable to submit report right now. Please try again.");
        }
        finally
        {
            IsReportSubmitting = false;
        }
    }

    private async Task ShowFeedbackAsync(string title, string message)
    {
        if (_favoriteFeedbackService is not null)
        {
            await _favoriteFeedbackService.ShowMessageAsync(message);
            return;
        }

        await DisplayAlertAsync(title, message, "OK", null);
    }

    [RelayCommand]
    public async Task GoBackAsync()
    {
        await NavigateAsync("..");
    }

    [RelayCommand]
    public async Task OpenHouseRulesHistoryAsync()
    {
        var room = Room;
        if (room is null || string.IsNullOrWhiteSpace(room.Id))
        {
            return;
        }

        var roomId = RoomId;
        var currentCts = new CancellationTokenSource();
        Interlocked.Exchange(ref _houseRulesHistoryCts, currentCts)?.Cancel();

        IsHouseRulesHistoryVisible = true;
        IsLoadingHistory = true;
        OnPropertyChanged(nameof(HasHouseRulesHistory));

        try
        {
            var history = await _roomDetailService.GetHouseRulesHistoryAsync(room.Id, currentCts.Token);
            if (currentCts.IsCancellationRequested ||
                !ReferenceEquals(_houseRulesHistoryCts, currentCts) ||
                !IsSameRoomContext(room, roomId))
            {
                return;
            }

            HouseRulesHistory = history;
            OnPropertyChanged(nameof(HasHouseRulesHistory));
        }
        catch (OperationCanceledException) when (currentCts.IsCancellationRequested)
        {
            // Superseded by room switch or a newer history request.
        }
        catch (Exception ex)
        {
            if (ReferenceEquals(_houseRulesHistoryCts, currentCts) && IsSameRoomContext(room, roomId))
            {
                _errorHandler.HandleError(ex);
            }
        }
        finally
        {
            if (ReferenceEquals(_houseRulesHistoryCts, currentCts))
            {
                _houseRulesHistoryCts = null;
                IsLoadingHistory = false;
            }

            currentCts.Dispose();
        }
    }

    [RelayCommand]
    public void CloseHouseRulesHistory()
    {
        IsHouseRulesHistoryVisible = false;
    }

    [RelayCommand]
    public void OpenEditHouseRules()
    {
        if (!CanEditHouseRules)
        {
            return;
        }

        HouseRulesEditError = string.Empty;
        OnPropertyChanged(nameof(HasHouseRulesEditError));

        if (HouseRules is not null && !HouseRules.IsLegacyFallback)
        {
            EditQuietHours = HouseRules.QuietHours;
            EditGuestPolicy = HouseRules.GuestPolicy;
            EditCookingRules = HouseRules.CookingRules;
            EditParkingRules = HouseRules.ParkingRules;
            EditAdditionalRulesText = string.Join(Environment.NewLine, HouseRules.AdditionalRules);
        }
        else
        {
            EditQuietHours = string.Empty;
            EditGuestPolicy = string.Empty;
            EditCookingRules = string.Empty;
            EditParkingRules = string.Empty;
            EditAdditionalRulesText = Room is not null
                ? string.Join(Environment.NewLine, Room.HouseRules)
                : string.Empty;
        }

        EditChangeNote = string.Empty;
        IsEditHouseRulesVisible = true;
    }

    [RelayCommand]
    public void CloseEditHouseRules()
    {
        IsEditHouseRulesVisible = false;
        HouseRulesEditError = string.Empty;
        OnPropertyChanged(nameof(HasHouseRulesEditError));
    }

    [RelayCommand]
    public async Task SaveHouseRulesAsync()
    {
        var room = Room;
        if (IsSavingHouseRules || room is null || !CanEditHouseRules)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(EditQuietHours) ||
            string.IsNullOrWhiteSpace(EditGuestPolicy) ||
            string.IsNullOrWhiteSpace(EditCookingRules) ||
            string.IsNullOrWhiteSpace(EditParkingRules))
        {
            HouseRulesEditError = "Quiet hours, guest policy, cooking rules, and parking rules are all required.";
            OnPropertyChanged(nameof(HasHouseRulesEditError));
            return;
        }

        var roomId = RoomId;
        var currentCts = new CancellationTokenSource();
        Interlocked.Exchange(ref _houseRulesSaveCts, currentCts)?.Cancel();

        IsSavingHouseRules = true;
        HouseRulesEditError = string.Empty;
        OnPropertyChanged(nameof(HasHouseRulesEditError));

        try
        {
            var additional = EditAdditionalRulesText
                .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToList();

            var expectedVersion = HouseRules is not null && !HouseRules.IsLegacyFallback
                ? HouseRules.Version
                : 0;

            var request = new UpdateHouseRulesApiRequest(
                QuietHours: EditQuietHours.Trim(),
                GuestPolicy: EditGuestPolicy.Trim(),
                CookingRules: EditCookingRules.Trim(),
                ParkingRules: EditParkingRules.Trim(),
                AdditionalRules: additional,
                ChangeNote: string.IsNullOrWhiteSpace(EditChangeNote) ? null : EditChangeNote.Trim(),
                ExpectedVersion: expectedVersion);

            var updated = await _roomDetailService.UpdateHouseRulesAsync(room.Id, request, currentCts.Token);
            if (currentCts.IsCancellationRequested ||
                !ReferenceEquals(_houseRulesSaveCts, currentCts) ||
                !IsSameRoomContext(room, roomId))
            {
                return;
            }

            if (updated is null)
            {
                HouseRulesEditError = "Unable to confirm house rules update. Please try again.";
                OnPropertyChanged(nameof(HasHouseRulesEditError));
                return;
            }

            HouseRules = updated;
            room.StructuredHouseRules = updated;
            room.HouseRules =
            [
                $"Quiet hours: {updated.QuietHours}",
                $"Guest policy: {updated.GuestPolicy}",
                $"Cooking rules: {updated.CookingRules}",
                $"Parking rules: {updated.ParkingRules}",
                .. updated.AdditionalRules
            ];
            NotifyStatusPropertiesChanged();

            IsEditHouseRulesVisible = false;
            await DisplayAlertAsync(
                "House Rules Updated",
                $"House rules saved (version {HouseRules.VersionBadgeText}).",
                "OK",
                null);
        }
        catch (OperationCanceledException) when (currentCts.IsCancellationRequested)
        {
            // Superseded by room switch or a newer save request.
        }
        catch (Exception ex)
        {
            if (ReferenceEquals(_houseRulesSaveCts, currentCts) && IsSameRoomContext(room, roomId))
            {
                var isConflict = ex.Message.Contains("409", StringComparison.OrdinalIgnoreCase)
                    || ex.Message.Contains("conflict", StringComparison.OrdinalIgnoreCase);

                HouseRulesEditError = isConflict
                    ? "House rules were updated by another session. Please close and reload the room before saving."
                    : ex.Message;
                OnPropertyChanged(nameof(HasHouseRulesEditError));
            }
        }
        finally
        {
            if (ReferenceEquals(_houseRulesSaveCts, currentCts))
            {
                _houseRulesSaveCts = null;
                IsSavingHouseRules = false;
            }

            currentCts.Dispose();
        }
    }

    private bool IsSameRoomContext(RoomDetailModel room, string? expectedRoomId) =>
        ReferenceEquals(Room, room) &&
        string.Equals(RoomId, expectedRoomId, StringComparison.Ordinal);

    private void CancelPendingHouseRulesOperations()
    {
        Interlocked.Exchange(ref _houseRulesHistoryCts, null)?.Cancel();
        Interlocked.Exchange(ref _houseRulesSaveCts, null)?.Cancel();
    }

    private void ResetHouseRulesUiState()
    {
        IsHouseRulesHistoryVisible = false;
        IsLoadingHistory = false;
        HouseRulesHistory = [];
        IsEditHouseRulesVisible = false;
        IsSavingHouseRules = false;
        HouseRulesEditError = string.Empty;
        OnPropertyChanged(nameof(HasHouseRulesHistory));
        OnPropertyChanged(nameof(HasHouseRulesEditError));
    }

    private async Task NavigateAsync(string route)
    {
        try
        {
            if (_navigateAsync is not null)
            {
                await _navigateAsync(route);
                return;
            }

#if ANDROID || IOS || MACCATALYST || WINDOWS
            if (Shell.Current is not null)
            {
                await Shell.Current.GoToAsync(route);
            }
#endif
        }
        catch (Exception ex)
        {
            _errorHandler.HandleError(ex);
        }
    }

    private void NotifyStatusPropertiesChanged()
    {
        OnPropertyChanged(nameof(IsLoadStateVisible));
        OnPropertyChanged(nameof(HasRoom));
        OnPropertyChanged(nameof(IsAvailable));
        OnPropertyChanged(nameof(IsRented));
        OnPropertyChanged(nameof(IsUnavailable));
        OnPropertyChanged(nameof(IsAddressHidden));
        OnPropertyChanged(nameof(CanBookOrContact));
        OnPropertyChanged(nameof(ShowSimilarRooms));
        OnPropertyChanged(nameof(ListingStatusTitle));
        OnPropertyChanged(nameof(ListingStatusMessage));
        OnPropertyChanged(nameof(HasLandlordContact));
        OnPropertyChanged(nameof(CanCallLandlord));
        OnPropertyChanged(nameof(DisplayPhoneNumber));
        OnPropertyChanged(nameof(HasStructuredHouseRules));
        OnPropertyChanged(nameof(ShowLegacyHouseRulesFallback));
        OnPropertyChanged(nameof(ShowEmptyHouseRulesState));
        OnPropertyChanged(nameof(HouseRulesVersionText));
        OnPropertyChanged(nameof(HouseRulesSubtitleText));
        OnPropertyChanged(nameof(CanViewHouseRulesHistory));
        OnPropertyChanged(nameof(CanEditHouseRules));
        OnPropertyChanged(nameof(HasHouseRulesHistory));
        OnPropertyChanged(nameof(HasHouseRulesEditError));
    }
}
