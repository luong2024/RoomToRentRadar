using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Core.Localization;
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
    private readonly INavigationService _navigationService;
    private readonly Func<string, string, string, string?, Task<bool>>? _displayAlertAsync;
    private readonly IFavouriteIdsReader _favouriteIdsReader;
    private readonly IFavoriteFeedbackService? _favoriteFeedbackService;
    private readonly IFavouritesCoordinator _favouritesCoordinator;
    private readonly IListingReportService? _listingReportService;
    private readonly Func<string, string, Task<ReportListingDialogResult?>>? _openReportDialogAsync;
    private CancellationTokenSource? _loadCts;
    private readonly RoomTravelViewModel _travel;

    public RoomGalleryViewModel Gallery { get; }

    public string DestinationLatitude { get => _travel.DestinationLatitude; set => _travel.DestinationLatitude = value; }
    public string DestinationLongitude { get => _travel.DestinationLongitude; set => _travel.DestinationLongitude = value; }
    public bool IsTravelInfoLoading { get => _travel.IsTravelInfoLoading; set => _travel.IsTravelInfoLoading = value; }
    public string TravelInfoMessage { get => _travel.TravelInfoMessage; set => _travel.TravelInfoMessage = value; }
    public string DistanceText { get => _travel.DistanceText; set => _travel.DistanceText = value; }
    public string TravelTimeText { get => _travel.TravelTimeText; set => _travel.TravelTimeText = value; }
    public string DestinationCoordinates => _travel.DestinationCoordinates;
    public Task SelectDestinationAsync(double latitude, double longitude) => _travel.SelectDestinationAsync(latitude, longitude);
    private (string RoomId, long SessionEpoch, Guid? UserId)? _loadedFavoriteStatus;

    [ObservableProperty]
    public partial string Title { get; set; } = "Room details";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanToggleFavorite))]
    [NotifyPropertyChangedFor(nameof(CanReportListing))]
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
    [NotifyPropertyChangedFor(nameof(BookButtonText))]
    [NotifyPropertyChangedFor(nameof(RoomPriceDisplay))]
    [NotifyPropertyChangedFor(nameof(RoomDepositDisplay))]
    [NotifyPropertyChangedFor(nameof(RoomBedroomsDisplay))]
    [NotifyPropertyChangedFor(nameof(RoomBathroomsDisplay))]
    [NotifyPropertyChangedFor(nameof(RoomUpdatedDisplay))]
    [NotifyPropertyChangedFor(nameof(RoomRatingDisplay))]
    [NotifyPropertyChangedFor(nameof(RoomTotalDisplay))]
    [NotifyPropertyChangedFor(nameof(LandlordNameDisplay))]
    public partial RoomDetailModel? Room { get; set; }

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

    public bool HasRoom => Room is not null;
    public bool IsLoadStateVisible => IsNotFound || HasLoadError;

    // Listing Status & Visibility (AC2, AC3)
    public bool IsAvailable => Room?.Status == ListingStatus.Available;
    public bool IsRented => Room?.Status == ListingStatus.Rented;
    public bool IsUnavailable => Room?.Status == ListingStatus.Unavailable;
    public bool IsAddressHidden => !IsAvailable;
    public bool CanBookOrContact => IsAvailable;
    public string BookButtonText => LocalizationResourceManager.Instance[CanBookOrContact ? "Room_ActionSchedule" : "Room_ActionUnavailable"];
    public string RoomPriceDisplay => Room is null ? string.Empty : string.Format(LocalizationResourceManager.Instance["Room_PriceFormat"], Room.Price);
    public string RoomDepositDisplay => Room is null ? string.Empty : string.Format(LocalizationResourceManager.Instance["Room_DepositFormat"], Room.Deposit is decimal deposit ? $"{deposit:N0} ₫" : LocalizationResourceManager.Instance["Room_NotProvided"]);
    public string RoomBedroomsDisplay => Room?.Bedrooms is int count ? string.Format(LocalizationResourceManager.Instance["Room_BedroomsFormat"], count) : string.Empty;
    public string RoomBathroomsDisplay => Room?.Bathrooms is int count ? string.Format(LocalizationResourceManager.Instance["Room_BathroomsFormat"], count) : string.Empty;
    public string RoomUpdatedDisplay => Room?.LastUpdated is DateTime updated ? string.Format(LocalizationResourceManager.Instance["Room_UpdatedFormat"], updated) : string.Empty;
    public string RoomRatingDisplay => Room?.Rating is double rating ? rating.ToString("0.0") : LocalizationResourceManager.Instance["Room_NoRatings"];
    public string RoomTotalDisplay => Room?.TotalPackage is decimal total ? $"{total:N0} ₫" : LocalizationResourceManager.Instance["Room_NotProvided"];
    public bool ShowSimilarRooms => IsRented || IsUnavailable;
    public string ListingStatusTitle => IsRented
        ? LocalizationResourceManager.Instance["G4_RoomStatus_11"]
        : IsUnavailable
            ? LocalizationResourceManager.Instance["G4_RoomStatus_12"]
            : string.Empty;
    public string ListingStatusMessage => Room?.UnavailableMessage ?? (IsRented
        ? LocalizationResourceManager.Instance["G4_RoomStatus_13"]
        : LocalizationResourceManager.Instance["G4_RoomStatus_14"]);

    public bool HasLandlordContact => !string.IsNullOrWhiteSpace(Room?.LandlordPhone)
        && !Room.LandlordPhone.StartsWith("***", StringComparison.Ordinal);
    public bool CanCallLandlord => IsAvailable && HasLandlordContact;
    public string DisplayPhoneNumber => Room?.LandlordPhone ?? LocalizationResourceManager.Instance["G4_RoomStatus_15"];
    public string LandlordNameDisplay => string.IsNullOrWhiteSpace(Room?.LandlordName) || Room.LandlordName == "Landlord information unavailable"
        ? LocalizationResourceManager.Instance["Room_LandlordUnavailable"] : Room.LandlordName;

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
        RoomGalleryViewModel? galleryViewModel = null)
    {
        _roomDetailService = roomDetailService ?? throw new ArgumentNullException(nameof(roomDetailService));
        _errorHandler = errorHandler ?? throw new ArgumentNullException(nameof(errorHandler));
        _sessionService = sessionService ?? throw new ArgumentNullException(nameof(sessionService));
        _favouritesCoordinator = favouritesCoordinator ?? throw new ArgumentNullException(nameof(favouritesCoordinator));
        _navigateAsync = navigateAsync;
        _navigationService = navigationService ?? new ShellNavigationService();
        _displayAlertAsync = displayAlertAsync;
        _favouriteIdsReader = favouritesService ?? throw new ArgumentNullException(nameof(favouritesService));
        _favoriteFeedbackService = favoriteFeedbackService;
        _listingReportService = listingReportService;
        _openReportDialogAsync = openReportDialogAsync;
        _travel = new RoomTravelViewModel(() => Room, _errorHandler, travelTimeService);
        _travel.PropertyChanging += (_, args) => OnPropertyChanging(args.PropertyName);
        _travel.PropertyChanged += (_, args) => OnPropertyChanged(args.PropertyName);
        Gallery = galleryViewModel ?? new RoomGalleryViewModel(
            _navigationService,
            roomGalleryService);

        var weakViewModel = new WeakReference<RoomDetailViewModel>(this);
        PropertyChangedEventHandler? localizationHandler = null;
        localizationHandler = (_, args) =>
        {
            if (weakViewModel.TryGetTarget(out var viewModel))
            {
                if (string.Equals(args.PropertyName, nameof(LocalizationResourceManager.CurrentCulture), StringComparison.Ordinal))
                {
                    viewModel.OnPropertyChanged(nameof(FavoriteAccessibilityText));
                    viewModel.OnPropertyChanged(nameof(DestinationCoordinates));
                    viewModel.OnPropertyChanged(nameof(ListingStatusTitle));
                    viewModel.OnPropertyChanged(nameof(ListingStatusMessage));
                    viewModel.OnPropertyChanged(nameof(DisplayPhoneNumber));
                    viewModel.OnPropertyChanged(nameof(BookButtonText));
                    viewModel.OnPropertyChanged(nameof(RoomPriceDisplay));
                    viewModel.OnPropertyChanged(nameof(RoomDepositDisplay));
                    viewModel.OnPropertyChanged(nameof(RoomBedroomsDisplay));
                    viewModel.OnPropertyChanged(nameof(RoomBathroomsDisplay));
                    viewModel.OnPropertyChanged(nameof(RoomUpdatedDisplay));
                    viewModel.OnPropertyChanged(nameof(RoomRatingDisplay));
                    viewModel.OnPropertyChanged(nameof(RoomTotalDisplay));
                    viewModel.OnPropertyChanged(nameof(LandlordNameDisplay));
                }
            }
            else
            {
                LocalizationResourceManager.Instance.PropertyChanged -= localizationHandler;
            }
        };
        LocalizationResourceManager.Instance.PropertyChanged += localizationHandler;
    }

    public void CancelTravelInfo() => _travel.CancelTravelInfo();
    public void PauseTravelInfo() => _travel.PauseTravelInfo();
    public void ResumeTravelInfo() => _travel.ResumeTravelInfo();

    [RelayCommand(AllowConcurrentExecutions = true)]
    public Task LoadTravelInfoAsync() => _travel.LoadTravelInfoAsync();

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
            StatusMessage = LocalizationResourceManager.Instance["G4_RoomStatus_8"];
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
                StatusMessage = LocalizationResourceManager.Instance["G4_RoomStatus_9"];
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

            // Refresh computed properties
            NotifyStatusPropertiesChanged();

            // Similar rooms are included in the detail response. An empty list is a valid API result.
            SimilarRooms = room.SimilarRooms ?? [];

            await Gallery.LoadAsync(room.Id, IsAvailable, room.ImageUrls, room.Title, token);
            if (_travel.IsPageActive) await LoadTravelInfoAsync();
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
                StatusMessage = LocalizationResourceManager.Instance["G4_RoomStatus_10"];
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
            LocalizationResourceManager.Instance["RoomDialog_0"],
            LocalizationResourceManager.Instance["RoomDialog_1"],
            LocalizationResourceManager.Instance["RoomDialog_2"],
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

            return await ShellDialogService.DisplayAlertAsync(title, message, accept, cancel);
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
                LocalizationResourceManager.Instance["RoomDialog_3"],
                LocalizationResourceManager.Instance["RoomDialog_4"],
                LocalizationResourceManager.Instance["RoomDialog_5"],
                LocalizationResourceManager.Instance["RoomDialog_6"]);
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
                    LocalizationResourceManager.Instance["RoomDialog_7"],
                    LocalizationResourceManager.Instance["RoomDialog_8"]);
                return;
            }

            if (result.IsDuplicate)
            {
                HasSubmittedReport = true;
            }

            await ShowFeedbackAsync(
                LocalizationResourceManager.Instance["RoomDialog_9"],
                result.ErrorMessage ?? LocalizationResourceManager.Instance["RoomDialog_10"]);
        }
        catch (Exception ex)
        {
            _errorHandler.HandleError(ex);
            await ShowFeedbackAsync(
                LocalizationResourceManager.Instance["RoomDialog_9"],
                LocalizationResourceManager.Instance["RoomDialog_10"]);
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

        await DisplayAlertAsync(title, message, LocalizationResourceManager.Instance["RoomDialog_2"], null);
    }

    [RelayCommand]
    public async Task GoBackAsync()
    {
        await NavigateAsync("..");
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
            await _navigationService.GoToAsync(route);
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
    }
}
