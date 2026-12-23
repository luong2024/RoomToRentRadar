using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Infrastructure.Api;
using RoomToRentRadar.Models.MapSearch;
using RoomToRentRadar.Models.RoomListings;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.RoomGallery;
using RoomToRentRadar.Services.RoomListings;
using RoomToRentRadar.Shared.Services;

namespace RoomToRentRadar.ViewModels.RoomListings;

public partial class CreateListingViewModel : ObservableObject, ISubmissionNavigationGuard
{
    private static readonly CultureInfo ViCulture = new("vi-VN");
    public const long MaxPhotoSizeBytes = 10 * 1024 * 1024; // 10 MB per BR-MED-02
    public const int MinPhotosCount = 3;
    public const int MaxPhotosCount = ListingFormValidator.MaxPhotosCount;

    private readonly ICreateListingService _createListingService;
    private readonly IMediaPickerService _mediaPickerService;
    private readonly IAuthenticationSessionService? _sessionService;
    private readonly IRoomMediaManagementService? _mediaManagementService;
    private readonly ILandlordListingManagementService? _listingManagementService;
    private readonly IExploreRefreshNotifier? _exploreRefreshNotifier;
    private readonly HashSet<string> _pendingDeletedUploadedPhotoIds = new(StringComparer.Ordinal);
    private readonly HashSet<string> _removedUnconfirmedClientUploadIds = new(StringComparer.Ordinal);
    private GeoCoordinate? _confirmedLocation;
    private long? _locationSessionEpoch;
    private long? _submissionSessionEpoch;
    private CancellationTokenSource? _submissionCancellation;
    private string? _createdDraftListingId;
    private string? _draftIdempotencyKey;
    private string? _lastSyncedDraftSignature;
    private bool _hasUnconfirmedDraftCreate;
    private bool _hasUnconfirmedDraftUpdate;
    private bool _hasUnconfirmedPublish;
    private bool _isConfirmedLocationSaved;
    private bool _isPickingLocation;
    private bool _isShowingResultPopup;

    public CreateListingViewModel(
        ICreateListingService createListingService,
        IMediaPickerService mediaPickerService,
        IAuthenticationSessionService? sessionService = null,
        IAdministrativeDivisionService? divisionService = null,
        IAddressGeocodingService? geocodingService = null,
        IRoomMediaManagementService? mediaManagementService = null,
        ILandlordListingManagementService? listingManagementService = null,
        IExploreRefreshNotifier? exploreRefreshNotifier = null)
    {
        _createListingService = createListingService ?? throw new ArgumentNullException(nameof(createListingService));
        _mediaPickerService = mediaPickerService ?? throw new ArgumentNullException(nameof(mediaPickerService));
        _sessionService = sessionService;
        _mediaManagementService = mediaManagementService;
        _listingManagementService = listingManagementService;
        _exploreRefreshNotifier = exploreRefreshNotifier;

        RoomTypeOptions = RoomTypeOption.DefaultOptions;
        Photos = new ObservableCollection<ListingPhotoItem>();
        Photos.CollectionChanged += (_, _) => OnPhotosCollectionChanged();
        PanoramaPhotos = new ObservableCollection<ListingPhotoItem>();
        PanoramaPhotos.CollectionChanged += (_, _) => OnPropertyChanged(nameof(PanoramaPhotosCountText));

        Extended = new ListingExtendedFormState(divisionService, geocodingService);
        Extended.ComposedAddressChanged += composed =>
        {
            Address = composed;
            AddressError = null;
        };
        Extended.AutoLocationResolved += coordinate =>
        {
            SetConfirmedLocation(coordinate, _sessionService?.SessionEpoch, saved: false);
            HasLocationSubmissionError = false;
            HasLocationResponseWarning = false;
        };
        Extended.CoordinatesInvalidated += () =>
        {
            if (_confirmedLocation is not null)
            {
                SetConfirmedLocation(null, _sessionService?.SessionEpoch, saved: false);
            }
        };
    }

    public ListingExtendedFormState Extended { get; }

    public IReadOnlyList<RoomTypeOption> RoomTypeOptions { get; }

    public ObservableCollection<ListingPhotoItem> Photos { get; }

    public ObservableCollection<ListingPhotoItem> PanoramaPhotos { get; }

    public string PanoramaPhotosCountText => PanoramaPhotos.Count == 0
        ? "Optional"
        : $"{PanoramaPhotos.Count} 360° photo(s)";

    [ObservableProperty]
    public partial string? PanoramaPhotosError { get; set; }

    [ObservableProperty]
    public partial double UploadProgress { get; set; }

    [ObservableProperty]
    public partial string UploadProgressText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsUploadProgressVisible { get; set; }

    [ObservableProperty]
    public partial bool HasFailedUploads { get; set; }

    [ObservableProperty]
    public partial string PublishedStatusText { get; set; } = string.Empty;

    public Func<Task>? NavigationBackHandler { get; set; }

    public Func<string, string, bool, Task>? ResultPopupHandler { get; set; }

    public Action? ScrollToValidationErrorHandler { get; set; }

    internal Func<GeoCoordinate?, Task<ListingLocationPickerResult>>? LocationPickerHandler { get; set; }
    internal Func<bool>? IsPageActiveHandler { get; set; }

    public GeoCoordinate? ConfirmedLocation => _locationSessionEpoch == _sessionService?.SessionEpoch
        ? _confirmedLocation
        : null;

    public string LocationSummary => ListingLocation.Describe(ConfirmedLocation, _isConfirmedLocationSaved);

    [ObservableProperty]
    public partial bool HasLocationNavigationError { get; private set; }

    [ObservableProperty]
    public partial bool HasLocationSubmissionError { get; private set; }

    [ObservableProperty]
    public partial bool HasLocationResponseWarning { get; private set; }

    internal void RefreshLocationForSession()
    {
        if (_confirmedLocation is not null && ConfirmedLocation is null)
        {
            SetConfirmedLocation(null, _sessionService?.SessionEpoch, saved: false);
            HasLocationSubmissionError = false;
            HasLocationResponseWarning = false;
            _draftIdempotencyKey = null;
            _hasUnconfirmedDraftCreate = false;
        }
    }

    private void SetConfirmedLocation(GeoCoordinate? location, long? sessionEpoch, bool saved)
    {
        if (_confirmedLocation == location && _locationSessionEpoch == sessionEpoch && _isConfirmedLocationSaved == saved)
        {
            return;
        }

        _confirmedLocation = location;
        _locationSessionEpoch = sessionEpoch;
        _isConfirmedLocationSaved = saved;
        OnPropertyChanged(nameof(ConfirmedLocation));
        OnPropertyChanged(nameof(LocationSummary));
    }


    // Form Fields
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TitleCharacterCountText))]
    public partial string Title { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? TitleError { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBoardingRoomSelected))]
    [NotifyPropertyChangedFor(nameof(IsMiniApartmentSelected))]
    [NotifyPropertyChangedFor(nameof(IsWholeHouseSelected))]
    [NotifyPropertyChangedFor(nameof(IsDormitorySelected))]
    public partial string? SelectedRoomType { get; set; }

    [ObservableProperty]
    public partial string? RoomTypeError { get; set; }

    public bool IsBoardingRoomSelected => SelectedRoomType == "BoardingRoom";
    public bool IsMiniApartmentSelected => SelectedRoomType == "MiniApartment";
    public bool IsWholeHouseSelected => SelectedRoomType == "WholeHouse";
    public bool IsDormitorySelected => SelectedRoomType == "Dormitory";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FormattedAreaPreview))]
    public partial string AreaText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? AreaError { get; set; }

    [ObservableProperty]
    public partial string Address { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? AddressError { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FormattedPricePreview))]
    public partial string PriceText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? PriceError { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FormattedDepositPreview))]
    public partial string DepositText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? DepositError { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DescriptionCharacterCountText))]
    public partial string? Description { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? DescriptionError { get; set; }

    [ObservableProperty]
    public partial string? PhotosError { get; set; }

    // Status properties
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenLocationPickerCommand))]
    public partial bool IsLoading { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSubmit))]
    [NotifyCanExecuteChangedFor(nameof(OpenLocationPickerCommand))]
    public partial bool IsSubmitting { get; set; }

    public bool CanSubmit => !IsSubmitting && !_isPickingLocation && !_isShowingResultPopup;

    [ObservableProperty]
    public partial bool HasError { get; set; }

    [ObservableProperty]
    public partial string? ErrorMessage { get; set; }

    [ObservableProperty]
    public partial bool IsSuccess { get; set; }

    [ObservableProperty]
    public partial string? SuccessMessage { get; set; }

    // Live formatted previews
    public string TitleCharacterCountText => $"{Title?.Length ?? 0} / 100";

    public string DescriptionCharacterCountText => $"{Description?.Length ?? 0} / 2000";

    public string PhotosCountText => $"Selected: {Photos.Count} / {MinPhotosCount} min photos";

    public bool HasMinimumPhotos => Photos.Count >= MinPhotosCount;

    public string FormattedPricePreview
    {
        get
        {
            if (TryParsePrice(PriceText, out var price) && price > 0)
            {
                return string.Format(ViCulture, "₫ {0:N0} / month", price);
            }
            return string.Empty;
        }
    }

    public string FormattedDepositPreview
    {
        get
        {
            if (TryParseDeposit(DepositText, out var deposit))
            {
                if (deposit == 0)
                {
                    return "No deposit required (0 ₫)";
                }
                return string.Format(ViCulture, "₫ {0:N0}", deposit);
            }
            return string.Empty;
        }
    }

    public string FormattedAreaPreview
    {
        get
        {
            if (TryParseArea(AreaText, out var area) && area > 0)
            {
                return $"{area:0.#} m²";
            }
            return string.Empty;
        }
    }

    private void OnPhotosCollectionChanged()
    {
        OnPropertyChanged(nameof(PhotosCountText));
        OnPropertyChanged(nameof(HasMinimumPhotos));

        // Preserve user's selected cover; default to the first photo if none is selected.
        if (Photos.Count > 0 && !Photos.Any(p => p.IsCover))
        {
            Photos[0].IsCover = true;
        }

        if (Photos.Count >= MinPhotosCount && Photos.Count + PanoramaPhotos.Count <= MaxPhotosCount)
        {
            PhotosError = null;
        }
    }

    [RelayCommand]
    public void SelectCoverPhoto(ListingPhotoItem? photo)
    {
        if (photo is null || IsSubmitting || !Photos.Contains(photo))
        {
            return;
        }

        foreach (var item in Photos)
        {
            item.IsCover = ReferenceEquals(item, photo);
        }
    }

    [RelayCommand]
    public Task RetryFailedUploadsAsync(CancellationToken cancellationToken = default) =>
        SubmitListingAsync(cancellationToken);

    private bool CanOpenLocationPicker() => !IsLoading && !IsSubmitting && !_isPickingLocation && !_isShowingResultPopup;

    [RelayCommand(CanExecute = nameof(CanOpenLocationPicker))]
    public async Task OpenLocationPickerAsync()
    {
        if (!CanOpenLocationPicker())
        {
            return;
        }

        var sessionEpoch = _sessionService?.SessionEpoch;
        RefreshLocationForSession();
        SetPickingLocation(true);
        HasLocationNavigationError = false;

        try
        {
            var result = LocationPickerHandler is { } openPicker
                ? await openPicker(ConfirmedLocation)
                : new ListingLocationPickerResult(ListingLocationPickerOutcome.Failed);

            if (sessionEpoch != _sessionService?.SessionEpoch)
            {
                return;
            }

            HasLocationNavigationError = result.Outcome == ListingLocationPickerOutcome.Failed;
            if (result.Outcome == ListingLocationPickerOutcome.Confirmed &&
                ListingLocation.IsValid(result.Location))
            {
                Extended.RegisterManualLocationSelected();
                if (_confirmedLocation != result.Location)
                {
                    SetConfirmedLocation(result.Location, sessionEpoch, saved: false);
                }
                HasLocationSubmissionError = false;
                HasLocationResponseWarning = false;
            }
        }
        catch (Exception)
        {
            HasLocationNavigationError = sessionEpoch == _sessionService?.SessionEpoch;
        }
        finally
        {
            SetPickingLocation(false);
        }
    }

    private void SetPickingLocation(bool value)
    {
        _isPickingLocation = value;
        OnPropertyChanged(nameof(CanSubmit));
        OpenLocationPickerCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    public void SelectRoomType(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return;

        SelectedRoomType = code;
        RoomTypeError = null;
    }

    [RelayCommand]
    public async Task PickPhotosAsync(CancellationToken cancellationToken)
    {
        if (IsSubmitting || _isPickingLocation) return;

        try
        {
            var pickedPhotos = await _mediaPickerService.PickPhotosAsync(cancellationToken);
            if (pickedPhotos == null || pickedPhotos.Count == 0)
            {
                return;
            }

            var hadSelectionError = false;
            foreach (var photo in pickedPhotos)
            {
                if (Photos.Count + PanoramaPhotos.Count >= MaxPhotosCount)
                {
                    PhotosError = $"You can select up to {MaxPhotosCount} photos.";
                    hadSelectionError = true;
                    break;
                }

                // Check extension
                var ext = Path.GetExtension(photo.FileName)?.ToLowerInvariant();
                if (ext is not ".jpg" and not ".jpeg" and not ".png")
                {
                    PhotosError = $"Photo '{photo.FileName}' must be in JPG or PNG format.";
                    hadSelectionError = true;
                    continue;
                }

                // Check size (<= 10MB)
                if (photo.FileSizeBytes > MaxPhotoSizeBytes)
                {
                    PhotosError = $"Photo '{photo.FileName}' exceeds the maximum allowed size (10 MB).";
                    hadSelectionError = true;
                    continue;
                }

                // Avoid duplicate file paths
                if (!Photos.Any(p => string.Equals(p.FilePath, photo.FilePath, StringComparison.OrdinalIgnoreCase)))
                {
                    photo.IsCover = Photos.Count == 0;
                    Photos.Add(photo);
                }
            }

            if (!hadSelectionError)
            {
                if (Photos.Count >= MinPhotosCount && Photos.Count + PanoramaPhotos.Count <= MaxPhotosCount)
                {
                    PhotosError = null;
                }
                else if (Photos.Count < MinPhotosCount)
                {
                    PhotosError = $"Please select at least {MinPhotosCount} room photos.";
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            PhotosError = $"Unable to load photos: {ex.Message}";
        }
    }

    [RelayCommand]
    public void RemovePhoto(ListingPhotoItem? photo)
    {
        if (photo == null || IsSubmitting) return;

        if (Photos.Remove(photo))
        {
            if (photo.IsConfirmedForListing(_createdDraftListingId) && !string.IsNullOrWhiteSpace(photo.UploadedPhotoId))
            {
                _pendingDeletedUploadedPhotoIds.Add(photo.UploadedPhotoId);
            }
            else if (!string.IsNullOrWhiteSpace(_createdDraftListingId))
            {
                // Photo may have been stored on the server when the response was lost; reconcile this specific clientUploadId before uploading/publishing.
                _removedUnconfirmedClientUploadIds.Add(photo.Id);
            }
        }

        if (Photos.Count < MinPhotosCount)
        {
            PhotosError = $"Please select at least {MinPhotosCount} room photos.";
        }
        else if (Photos.Count + PanoramaPhotos.Count <= MaxPhotosCount)
        {
            PhotosError = null;
        }
    }

    [RelayCommand]
    public async Task PickPanoramaPhotosAsync(CancellationToken cancellationToken)
    {
        if (IsSubmitting || _isPickingLocation) return;

        PanoramaPhotosError = null;
        try
        {
            var pickedPhotos = await _mediaPickerService.PickPhotosAsync(cancellationToken);
            if (pickedPhotos == null || pickedPhotos.Count == 0)
            {
                return;
            }

            foreach (var photo in pickedPhotos)
            {
                if (PanoramaPhotos.Count >= ListingFormValidator.MaxPanoramaPhotosCount ||
                    Photos.Count + PanoramaPhotos.Count >= MaxPhotosCount)
                {
                    PanoramaPhotosError = PanoramaPhotos.Count >= ListingFormValidator.MaxPanoramaPhotosCount
                        ? $"No more than {ListingFormValidator.MaxPanoramaPhotosCount} 360° photos are allowed."
                        : $"Total standard and 360° photos cannot exceed {MaxPhotosCount} photos.";
                    break;
                }

                var ext = Path.GetExtension(photo.FileName)?.ToLowerInvariant();
                if (ext is not ".jpg" and not ".jpeg" and not ".png")
                {
                    PanoramaPhotosError = $"360° photo '{photo.FileName}' must be in JPG or PNG format.";
                    continue;
                }

                if (photo.FileSizeBytes > MaxPhotoSizeBytes)
                {
                    PanoramaPhotosError = $"360° photo '{photo.FileName}' exceeds the maximum allowed size (10 MB).";
                    continue;
                }

                if (!PanoramaPhotos.Any(p => string.Equals(p.FilePath, photo.FilePath, StringComparison.OrdinalIgnoreCase)))
                {
                    photo.Is360 = true;
                    photo.IsCover = false;
                    PanoramaPhotos.Add(photo);
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            PanoramaPhotosError = $"Unable to load 360° photos: {ex.Message}";
        }
    }

    [RelayCommand]
    public void RemovePanoramaPhoto(ListingPhotoItem? photo)
    {
        if (photo == null || IsSubmitting) return;
        if (PanoramaPhotos.Remove(photo))
        {
            if (photo.IsConfirmedForListing(_createdDraftListingId) && !string.IsNullOrWhiteSpace(photo.UploadedPhotoId))
            {
                _pendingDeletedUploadedPhotoIds.Add(photo.UploadedPhotoId);
            }
            else if (!string.IsNullOrWhiteSpace(_createdDraftListingId))
            {
                _removedUnconfirmedClientUploadIds.Add(photo.Id);
            }
        }

        PanoramaPhotosError = null;
    }

    [RelayCommand]
    private void CancelSubmission() => _submissionCancellation?.Cancel();

    [RelayCommand]
    public async Task SubmitListingAsync(CancellationToken cancellationToken)
    {
        if (!CanSubmit) return;

        ClearStatusMessages();

        if (!ValidateForm())
        {
            var (earliestStep, firstError) = ResolveEarliestValidationError();
            if (earliestStep.HasValue)
            {
                Extended.CurrentStep = earliestStep.Value;
                ScrollToValidationErrorHandler?.Invoke();
            }

            HasError = true;
            ErrorMessage = string.IsNullOrWhiteSpace(firstError)
                ? "Please review and fix the highlighted fields before submitting."
                : $"Please review and fix the highlighted fields before submitting. ({firstError})";
            await ShowGuardedResultPopupAsync(
                "Check Listing Details",
                ErrorMessage,
                isSuccess: false);
            return;
        }

        var sessionEpoch = _sessionService?.SessionEpoch;
        var shouldNavigateToMain = false;
        string? popupTitle = null;
        string? popupMessage = null;
        var popupIsSuccess = false;
        using var submissionCancellation = new CancellationTokenSource(ApiClient.DefaultMultipartTimeout);
        using var submission = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, submissionCancellation.Token);

        try
        {
            _submissionSessionEpoch = sessionEpoch;
            _submissionCancellation = submissionCancellation;
            IsSubmitting = true;

            TryParsePrice(PriceText, out var price);
            TryParseDeposit(DepositText, out var deposit);
            TryParseArea(AreaText, out var area);

            var effectiveAddress = Extended.ComposedDisplayAddress ?? Address.Trim();
            var selectedCoverIndex = Photos.ToList().FindIndex(p => p.IsCover);
            if (selectedCoverIndex < 0 && Photos.Count > 0)
            {
                selectedCoverIndex = 0;
            }

            if (_mediaManagementService is not null && _listingManagementService is not null)
            {
                var stagedOutcome = await SubmitWithGalleryAndPublishAsync(
                    effectiveAddress,
                    price,
                    deposit,
                    area,
                    sessionEpoch,
                    submission.Token);

                if (sessionEpoch != _sessionService?.SessionEpoch)
                {
                    return;
                }

                popupTitle = stagedOutcome.PopupTitle;
                popupMessage = stagedOutcome.PopupMessage;
                popupIsSuccess = stagedOutcome.PopupIsSuccess;
                shouldNavigateToMain = stagedOutcome.ShouldNavigateToMain;
            }
            else
            {
                var request = new CreateListingRequest(
                    Title: Title.Trim(),
                    Address: effectiveAddress,
                    MonthlyRentVnd: price,
                    DepositVnd: deposit,
                    AreaM2: area,
                    RoomType: SelectedRoomType!,
                    Description: string.IsNullOrWhiteSpace(Description) ? null : Description.Trim(),
                    Photos: Photos.ToList())
                {
                    Location = ConfirmedLocation,
                    ExtendedPayload = ListingExtendedRequestMapper.BuildCreatePayload(Extended),
                    PanoramaPhotos = PanoramaPhotos.ToList(),
                    CoverPhotoIndex = selectedCoverIndex >= 0 ? selectedCoverIndex : null,
                    IdempotencyKey = _draftIdempotencyKey ??= Guid.NewGuid().ToString("N")
                };

                var result = await _createListingService.CreateListingAsync(request, submission.Token).WaitAsync(submission.Token);
                if (sessionEpoch != _sessionService?.SessionEpoch)
                {
                    return;
                }

                if (result.IsSuccess)
                {
                    _draftIdempotencyKey = null;
                    HasLocationResponseWarning = result.HasLocationResponseWarning;
                    if (result.PersistedLocation is { } persisted && ListingLocation.IsValid(persisted))
                    {
                        SetConfirmedLocation(persisted, sessionEpoch, saved: true);
                    }
                    else
                    {
                        SetConfirmedLocation(ConfirmedLocation, sessionEpoch, saved: false);
                    }

                    IsSuccess = true;
                    if (result.IsPublished)
                    {
                        PublishedStatusText = "Published";
                        SuccessMessage = "Listing published! Your room is now live on Explore.";
                        popupTitle = "Published";
                        popupMessage = SuccessMessage;
                        _exploreRefreshNotifier?.NotifyListingPublished();
                    }
                    else
                    {
                        SuccessMessage = "Your rental listing has been created successfully.";
                        popupTitle = "Success";
                        popupMessage = "Your rental listing has been created successfully.";
                    }

                    popupIsSuccess = true;
                    shouldNavigateToMain = true;
                }
                else
                {
                    var errorText = ApplyFailureValidationState(
                        result.HasLocationError,
                        result.ValidationErrorFields,
                        result.ErrorMessage ?? AppResources.GetString("ListingSubmit_Unconfirmed"));
                    popupTitle = "Submission Failed";
                    popupMessage = errorText;
                    popupIsSuccess = false;
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException) when (submissionCancellation.IsCancellationRequested)
        {
            if (sessionEpoch == _sessionService?.SessionEpoch)
            {
                HasError = true;
                ErrorMessage = AppResources.GetString("ListingSubmit_Unconfirmed");
            }
        }
        catch (Exception)
        {
            if (sessionEpoch == _sessionService?.SessionEpoch)
            {
                HasError = true;
                ErrorMessage = AppResources.GetString("ListingSubmit_Unconfirmed");
                popupTitle = "Submission Failed";
                popupMessage = ErrorMessage;
                popupIsSuccess = false;
            }
        }
        finally
        {
            // Hide the submitting overlay before presenting any result popup.
            IsSubmitting = false;
            _submissionSessionEpoch = null;
            _submissionCancellation = null;
        }

        if (popupTitle is not null && popupMessage is not null && sessionEpoch == _sessionService?.SessionEpoch)
        {
            await ShowGuardedResultPopupAsync(popupTitle, popupMessage, popupIsSuccess);
        }

        if (shouldNavigateToMain && sessionEpoch == _sessionService?.SessionEpoch && IsPageActiveHandler?.Invoke() != false)
        {
            await NavigateToMainPageAsync();
        }
    }

    private sealed record StagedSubmitOutcome(
        string? PopupTitle,
        string? PopupMessage,
        bool PopupIsSuccess,
        bool ShouldNavigateToMain);

    private async Task<StagedSubmitOutcome> SubmitWithGalleryAndPublishAsync(
        string effectiveAddress,
        decimal price,
        decimal deposit,
        double area,
        long? sessionEpoch,
        CancellationToken cancellationToken)
    {
        if (!ListingLocation.IsValid(ConfirmedLocation))
        {
            IsUploadProgressVisible = false;
            HasLocationSubmissionError = true;
            HasError = true;
            Extended.CurrentStep = 2;
            ScrollToValidationErrorHandler?.Invoke();
            ErrorMessage = "Please pick a location on the map before publishing your room.";
            return new StagedSubmitOutcome("Location Required", ErrorMessage, false, false);
        }

        HasFailedUploads = false;
        IsUploadProgressVisible = true;
        UploadProgress = 0;

        var currentSignature = BuildDraftSignature(effectiveAddress, price, deposit, area);

        if (string.IsNullOrWhiteSpace(_createdDraftListingId))
        {
            UploadProgressText = "Saving listing details...";
            var isRetryAfterUnconfirmedDraftCreate = _hasUnconfirmedDraftCreate;
            var draftRequest = new CreateListingRequest(
                Title: Title.Trim(),
                Address: effectiveAddress,
                MonthlyRentVnd: price,
                DepositVnd: deposit,
                AreaM2: area,
                RoomType: SelectedRoomType!,
                Description: string.IsNullOrWhiteSpace(Description) ? null : Description.Trim(),
                Photos: [])
            {
                Location = ConfirmedLocation,
                ExtendedPayload = ListingExtendedRequestMapper.BuildCreatePayload(Extended),
                PanoramaPhotos = [],
                PublishImmediately = false,
                IdempotencyKey = _draftIdempotencyKey ??= Guid.NewGuid().ToString("N")
            };

            _hasUnconfirmedDraftCreate = true;
            var draftResult = await _createListingService.CreateListingAsync(draftRequest, cancellationToken).WaitAsync(cancellationToken);
            if (sessionEpoch != _sessionService?.SessionEpoch)
            {
                return new StagedSubmitOutcome(null, null, false, false);
            }

            if (!draftResult.IsSuccess || string.IsNullOrWhiteSpace(draftResult.ListingId))
            {
                // If the initial create attempt was deterministically rejected by server validation (HTTP 400),
                // no draft was persisted; otherwise (timeout/5xx/network loss), the server may have already saved it.
                if (!isRetryAfterUnconfirmedDraftCreate &&
                    (draftResult.HasLocationError || draftResult.ValidationErrorFields is { Count: > 0 }))
                {
                    _hasUnconfirmedDraftCreate = false;
                }

                IsUploadProgressVisible = false;
                var errorText = ApplyFailureValidationState(
                    draftResult.HasLocationError,
                    draftResult.ValidationErrorFields,
                    draftResult.ErrorMessage ?? AppResources.GetString("ListingSubmit_Unconfirmed"));
                return new StagedSubmitOutcome("Submission Failed", errorText, false, false);
            }

            _hasUnconfirmedDraftCreate = false;
            _createdDraftListingId = draftResult.ListingId;
            if (isRetryAfterUnconfirmedDraftCreate)
            {
                // Idempotency replay may have returned an earlier server draft saved before the lost response.
                // Force a reload + PUT sync before publishing, keep the user's current ConfirmedLocation intact,
                // and capture the synced snapshot only after PUT succeeds.
                _lastSyncedDraftSignature = null;
                _hasUnconfirmedDraftUpdate = true;
            }
            else
            {
                HasLocationResponseWarning = draftResult.HasLocationResponseWarning;
                if (draftResult.PersistedLocation is { } persisted && ListingLocation.IsValid(persisted))
                {
                    SetConfirmedLocation(persisted, sessionEpoch, saved: true);
                }

                _lastSyncedDraftSignature = BuildDraftSignature(effectiveAddress, price, deposit, area);
                Extended.CaptureSnapshot(ConfirmedLocation);
            }
        }

        if (!string.IsNullOrWhiteSpace(_createdDraftListingId) && _hasUnconfirmedPublish)
        {
            UploadProgressText = "Checking listing status...";
            var serverDetail = await _listingManagementService!.GetListingDetailAsync(_createdDraftListingId!, cancellationToken);
            if (sessionEpoch != _sessionService?.SessionEpoch)
            {
                return new StagedSubmitOutcome(null, null, false, false);
            }

            if (IsPublishedOnServer(serverDetail))
            {
                return await CompleteAlreadyPublishedListingRetryAsync(
                    effectiveAddress,
                    price,
                    deposit,
                    area,
                    currentSignature,
                    sessionEpoch,
                    cancellationToken);
            }
        }

        // Remove any previously uploaded photos that the user deleted from the form before uploading new photos or publishing.
        if (_pendingDeletedUploadedPhotoIds.Count > 0)
        {
            UploadProgressText = "Removing deleted photos from draft...";
            foreach (var deletedPhotoId in _pendingDeletedUploadedPhotoIds.ToList())
            {
                cancellationToken.ThrowIfCancellationRequested();
                var deleteResult = await _mediaManagementService!.DeletePhotoAsync(
                    _createdDraftListingId!,
                    deletedPhotoId,
                    cancellationToken);

                if (!deleteResult.IsSuccess && !deleteResult.IsNotFound)
                {
                    HasError = true;
                    ErrorMessage = deleteResult.ErrorMessage ?? "Could not remove a deleted photo from the draft. Please try again.";
                    UploadProgressText = "Could not sync deleted photos";
                    return new StagedSubmitOutcome("Update Failed", ErrorMessage, false, false);
                }

                _pendingDeletedUploadedPhotoIds.Remove(deletedPhotoId);
            }
        }

        // Reconcile draft gallery BEFORE uploading new photos when an unconfirmed photo was removed
        // so orphaned server photos (from lost responses) are deleted by clientUploadId without deleting kept photos.
        if (_removedUnconfirmedClientUploadIds.Count > 0)
        {
            UploadProgressText = "Checking draft gallery...";
            var galleryResult = await _mediaManagementService!.GetManagedGalleryAsync(_createdDraftListingId!, cancellationToken);
            if (!galleryResult.IsSuccess || galleryResult.Data is null)
            {
                HasError = true;
                ErrorMessage = galleryResult.ErrorMessage ?? "Could not verify draft gallery before publishing. Please try again.";
                UploadProgressText = "Gallery verification failed";
                return new StagedSubmitOutcome("Publish Failed", ErrorMessage, false, false);
            }

            var activePhotosByClientId = Photos
                .Concat(PanoramaPhotos)
                .GroupBy(p => p.Id, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

            var activeUploadedIds = Photos
                .Concat(PanoramaPhotos)
                .Where(p => p.IsConfirmedForListing(_createdDraftListingId) && !string.IsNullOrWhiteSpace(p.UploadedPhotoId))
                .Select(p => p.UploadedPhotoId!)
                .ToHashSet(StringComparer.Ordinal);

            foreach (var serverPhoto in galleryResult.Data.Photos)
            {
                if (string.IsNullOrWhiteSpace(serverPhoto.Id))
                {
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(serverPhoto.ClientUploadId) &&
                    activePhotosByClientId.TryGetValue(serverPhoto.ClientUploadId, out var keptLocalPhoto))
                {
                    // Hydrate kept photo whose server save succeeded despite a lost response so we preserve its server ID and avoid re-uploading.
                    var hydratedUrl = !string.IsNullOrWhiteSpace(serverPhoto.RawUrl) ? serverPhoto.RawUrl : serverPhoto.Url;
                    if (!string.IsNullOrWhiteSpace(hydratedUrl))
                    {
                        keptLocalPhoto.UploadedPhotoId = serverPhoto.Id;
                        keptLocalPhoto.UploadedUrl = hydratedUrl;
                        keptLocalPhoto.UploadedForListingId = _createdDraftListingId;
                        keptLocalPhoto.UploadStatus = ListingPhotoUploadStatus.Uploaded;
                        keptLocalPhoto.UploadError = null;
                        activeUploadedIds.Add(serverPhoto.Id);
                    }

                    continue;
                }

                var isExplicitlyRemoved = !string.IsNullOrWhiteSpace(serverPhoto.ClientUploadId) &&
                    _removedUnconfirmedClientUploadIds.Contains(serverPhoto.ClientUploadId);
                var isLegacyUnmatchedOrphan = string.IsNullOrWhiteSpace(serverPhoto.ClientUploadId) &&
                    !activeUploadedIds.Contains(serverPhoto.Id);

                if (!isExplicitlyRemoved && !isLegacyUnmatchedOrphan)
                {
                    continue;
                }

                cancellationToken.ThrowIfCancellationRequested();
                var deleteOrphanResult = await _mediaManagementService.DeletePhotoAsync(_createdDraftListingId!, serverPhoto.Id, cancellationToken);
                if (!deleteOrphanResult.IsSuccess && !deleteOrphanResult.IsNotFound)
                {
                    HasError = true;
                    ErrorMessage = deleteOrphanResult.ErrorMessage ?? "Could not remove an orphaned photo from the draft. Please try again.";
                    UploadProgressText = "Could not sync deleted photos";
                    return new StagedSubmitOutcome("Update Failed", ErrorMessage, false, false);
                }

                if (!string.IsNullOrWhiteSpace(serverPhoto.ClientUploadId))
                {
                    _removedUnconfirmedClientUploadIds.Remove(serverPhoto.ClientUploadId);
                }
            }

            _removedUnconfirmedClientUploadIds.Clear();
        }

        var allPhotos = Photos.Concat(PanoramaPhotos).ToList();
        var totalCount = allPhotos.Count;
        var uploadedCount = allPhotos.Count(p => p.IsConfirmedForListing(_createdDraftListingId));
        var failedCount = 0;

        UploadProgress = totalCount > 0 ? (double)uploadedCount / totalCount : 1.0;

        foreach (var photo in allPhotos)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (photo.IsConfirmedForListing(_createdDraftListingId))
            {
                continue;
            }

            photo.UploadStatus = ListingPhotoUploadStatus.Uploading;
            photo.UploadError = null;
            UploadProgressText = $"Uploading photo {Math.Min(uploadedCount + 1, totalCount)} / {totalCount}...";

            try
            {
                await using var stream = await photo.OpenReadStreamAsync();
                var uploadResult = await _mediaManagementService!.UploadPhotoAsync(
                    _createdDraftListingId!,
                    stream,
                    photo.FileName,
                    photo.ContentType,
                    photo.Is360,
                    caption: null,
                    cancellationToken,
                    clientUploadId: photo.Id);

                var canonicalUrl = uploadResult.Data is null
                    ? null
                    : !string.IsNullOrWhiteSpace(uploadResult.Data.RawUrl)
                        ? uploadResult.Data.RawUrl
                        : uploadResult.Data.Url;

                if (uploadResult.IsSuccess &&
                    uploadResult.Data is not null &&
                    !string.IsNullOrWhiteSpace(uploadResult.Data.Id) &&
                    !string.IsNullOrWhiteSpace(canonicalUrl))
                {
                    photo.UploadedPhotoId = uploadResult.Data.Id;
                    photo.UploadedUrl = canonicalUrl;
                    photo.UploadedForListingId = _createdDraftListingId;
                    photo.UploadStatus = ListingPhotoUploadStatus.Uploaded;
                    photo.UploadError = null;
                    uploadedCount++;
                    UploadProgress = totalCount > 0 ? (double)uploadedCount / totalCount : 1.0;
                }
                else
                {
                    photo.UploadStatus = ListingPhotoUploadStatus.Failed;
                    photo.UploadError = uploadResult.ErrorMessage ?? "Upload failed.";
                    failedCount++;
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                photo.UploadStatus = ListingPhotoUploadStatus.Pending;
                throw;
            }
            catch (Exception ex)
            {
                photo.UploadStatus = ListingPhotoUploadStatus.Failed;
                photo.UploadError = ex.Message;
                failedCount++;
            }
        }

        if (failedCount > 0)
        {
            HasFailedUploads = true;
            UploadProgressText = $"{uploadedCount} / {totalCount} uploaded ({failedCount} failed)";
            HasError = true;
            ErrorMessage = $"{failedCount} photo(s) failed to upload. Tap 'Retry Failed Photos' to retry without re-uploading completed photos.";
            return new StagedSubmitOutcome("Upload Incomplete", ErrorMessage, false, false);
        }

        var coverImageId = Photos.FirstOrDefault(p => p.IsCover && p.IsConfirmedForListing(_createdDraftListingId))?.UploadedPhotoId
            ?? Photos.FirstOrDefault(p => p.IsConfirmedForListing(_createdDraftListingId))?.UploadedPhotoId;

        // Sync core or extended form edits (price, address, title, coordinates, fees, Zalo, amenities, etc.) before publishing.
        // If a previous PUT had an unconfirmed response, reload server state and force PUT so reverted values still overwrite the server.
        var extendedPatch = ListingExtendedRequestMapper.BuildUpdatePayload(Extended);
        var hasCoreChanges = !string.Equals(_lastSyncedDraftSignature, currentSignature, StringComparison.Ordinal);
        var hasExtendedChanges = extendedPatch.Fields.Count > 0;
        var mustForceSync = _hasUnconfirmedDraftUpdate;

        if (mustForceSync)
        {
            UploadProgressText = "Verifying draft details...";
            var latestDetail = await _listingManagementService!.GetListingDetailAsync(_createdDraftListingId!, cancellationToken);
            if (sessionEpoch != _sessionService?.SessionEpoch)
            {
                return new StagedSubmitOutcome(null, null, false, false);
            }

            if (latestDetail is not null)
            {
                Extended.ApplyServerBaselineSnapshot(latestDetail);
                extendedPatch = ListingExtendedRequestMapper.BuildUpdatePayload(Extended);
                hasExtendedChanges = extendedPatch.Fields.Count > 0;
            }
            else if (!hasExtendedChanges)
            {
                extendedPatch = ListingExtendedRequestMapper.BuildCreatePayload(Extended);
            }
        }

        if (hasCoreChanges || hasExtendedChanges || mustForceSync)
        {
            UploadProgressText = "Updating listing details...";
            var retainedStandardUrls = Photos
                .Where(p => p.IsConfirmedForListing(_createdDraftListingId) && !string.IsNullOrWhiteSpace(p.UploadedUrl))
                .Select(p => p.UploadedUrl!)
                .ToList();
            var retainedPanoramaUrls = PanoramaPhotos
                .Where(p => p.IsConfirmedForListing(_createdDraftListingId) && !string.IsNullOrWhiteSpace(p.UploadedUrl))
                .Select(p => p.UploadedUrl!)
                .ToList();

            var syncRequest = new UpdateListingRequest(
                ListingId: _createdDraftListingId!,
                Title: Title.Trim(),
                Address: effectiveAddress,
                MonthlyRentVnd: price,
                DepositVnd: deposit,
                AreaM2: area,
                RoomType: SelectedRoomType!,
                Description: string.IsNullOrWhiteSpace(Description) ? null : Description.Trim(),
                RetainedImageUrls: retainedStandardUrls,
                NewPhotos: [],
                Location: ConfirmedLocation,
                ExtendedPayload: extendedPatch,
                NewPanoramaPhotos: [],
                RetainedPanoramaUrls: retainedPanoramaUrls,
                CoverImageId: coverImageId);

            _hasUnconfirmedDraftUpdate = true;
            var syncResult = await _listingManagementService!.UpdateListingAsync(syncRequest, cancellationToken);
            if (sessionEpoch != _sessionService?.SessionEpoch)
            {
                return new StagedSubmitOutcome(null, null, false, false);
            }

            if (!syncResult.IsSuccess)
            {
                UploadProgressText = "Draft update failed";
                var errorText = ApplyFailureValidationState(
                    syncResult.HasLocationError,
                    syncResult.ValidationErrorFields,
                    syncResult.ErrorMessage ?? "Could not update draft details before publishing. Please try again.");
                return new StagedSubmitOutcome("Update Failed", errorText, false, false);
            }

            _hasUnconfirmedDraftUpdate = false;
            if (syncResult.PersistedLocation is { } updatedLocation && ListingLocation.IsValid(updatedLocation))
            {
                SetConfirmedLocation(updatedLocation, sessionEpoch, saved: true);
                HasLocationResponseWarning = false;
            }

            _lastSyncedDraftSignature = BuildDraftSignature(effectiveAddress, price, deposit, area);
            Extended.CaptureSnapshot(ConfirmedLocation);
        }

        UploadProgressText = "Publishing listing...";
        _hasUnconfirmedPublish = true;
        var publishResult = await _listingManagementService!.PublishListingAsync(_createdDraftListingId!, coverImageId, cancellationToken);
        if (sessionEpoch != _sessionService?.SessionEpoch)
        {
            return new StagedSubmitOutcome(null, null, false, false);
        }

        if (!publishResult.IsSuccess)
        {
            UploadProgressText = "Photos uploaded — publish pending";
            var errorText = ApplyFailureValidationState(
                publishResult.HasLocationError,
                publishResult.ValidationErrorFields,
                publishResult.ErrorMessage ?? "Could not publish listing. Tap submit to retry publishing.");
            return new StagedSubmitOutcome("Publish Failed", errorText, false, false);
        }

        ResetAfterSuccessfulPublish();
        return new StagedSubmitOutcome("Published", SuccessMessage, true, true);
    }

    private async Task<StagedSubmitOutcome> CompleteAlreadyPublishedListingRetryAsync(
        string effectiveAddress,
        decimal price,
        decimal deposit,
        double area,
        string currentSignature,
        long? sessionEpoch,
        CancellationToken cancellationToken)
    {
        var retainedStandardUrls = Photos
            .Where(p => p.IsConfirmedForListing(_createdDraftListingId) && !string.IsNullOrWhiteSpace(p.UploadedUrl))
            .Select(p => p.UploadedUrl!)
            .ToList();
        var newStandardPhotos = Photos
            .Where(p => !p.IsConfirmedForListing(_createdDraftListingId))
            .ToList();
        var retainedPanoramaUrls = PanoramaPhotos
            .Where(p => p.IsConfirmedForListing(_createdDraftListingId) && !string.IsNullOrWhiteSpace(p.UploadedUrl))
            .Select(p => p.UploadedUrl!)
            .ToList();
        var newPanoramaPhotos = PanoramaPhotos
            .Where(p => !p.IsConfirmedForListing(_createdDraftListingId))
            .ToList();

        var selectedCover = Photos.FirstOrDefault(p => p.IsCover) ?? Photos.FirstOrDefault();
        string? coverImageId = null;
        int? coverPhotoIndex = null;
        if (selectedCover is not null)
        {
            if (selectedCover.IsConfirmedForListing(_createdDraftListingId) && !string.IsNullOrWhiteSpace(selectedCover.UploadedPhotoId))
            {
                coverImageId = selectedCover.UploadedPhotoId;
            }
            else
            {
                var newIndex = newStandardPhotos.IndexOf(selectedCover);
                if (newIndex >= 0)
                {
                    // Backend coverPhotoIndex indexes into newly uploaded standard photos only.
                    coverPhotoIndex = newIndex;
                }
            }
        }

        var extendedPatch = ListingExtendedRequestMapper.BuildUpdatePayload(Extended);
        var hasCoreChanges = !string.Equals(_lastSyncedDraftSignature, currentSignature, StringComparison.Ordinal);
        var hasExtendedChanges = extendedPatch.Fields.Count > 0;
        var hasPhotoChanges = _pendingDeletedUploadedPhotoIds.Count > 0 ||
            _removedUnconfirmedClientUploadIds.Count > 0 ||
            newStandardPhotos.Count > 0 ||
            newPanoramaPhotos.Count > 0;

        if (hasPhotoChanges || hasCoreChanges || hasExtendedChanges || _hasUnconfirmedDraftUpdate)
        {
            UploadProgressText = "Updating published listing...";
            if (_hasUnconfirmedDraftUpdate && !hasExtendedChanges)
            {
                extendedPatch = ListingExtendedRequestMapper.BuildCreatePayload(Extended);
            }

            var atomicUpdateRequest = new UpdateListingRequest(
                ListingId: _createdDraftListingId!,
                Title: Title.Trim(),
                Address: effectiveAddress,
                MonthlyRentVnd: price,
                DepositVnd: deposit,
                AreaM2: area,
                RoomType: SelectedRoomType!,
                Description: string.IsNullOrWhiteSpace(Description) ? null : Description.Trim(),
                RetainedImageUrls: retainedStandardUrls,
                NewPhotos: newStandardPhotos,
                Location: ConfirmedLocation,
                ExtendedPayload: extendedPatch,
                NewPanoramaPhotos: newPanoramaPhotos,
                RetainedPanoramaUrls: retainedPanoramaUrls,
                CoverImageId: coverImageId,
                CoverPhotoIndex: coverPhotoIndex);

            _hasUnconfirmedDraftUpdate = true;
            var updateResult = await _listingManagementService!.UpdateListingAsync(atomicUpdateRequest, cancellationToken);
            if (sessionEpoch != _sessionService?.SessionEpoch)
            {
                return new StagedSubmitOutcome(null, null, false, false);
            }

            if (!updateResult.IsSuccess)
            {
                UploadProgressText = "Listing update failed";
                var errorText = ApplyFailureValidationState(
                    updateResult.HasLocationError,
                    updateResult.ValidationErrorFields,
                    updateResult.ErrorMessage ?? "Could not update listing photos. Please try again.");
                return new StagedSubmitOutcome("Update Failed", errorText, false, false);
            }

            _hasUnconfirmedDraftUpdate = false;
            _pendingDeletedUploadedPhotoIds.Clear();
            _removedUnconfirmedClientUploadIds.Clear();

            if (updateResult.PersistedLocation is { } updatedLocation && ListingLocation.IsValid(updatedLocation))
            {
                SetConfirmedLocation(updatedLocation, sessionEpoch, saved: true);
                HasLocationResponseWarning = false;
            }

            _lastSyncedDraftSignature = BuildDraftSignature(effectiveAddress, price, deposit, area);
            Extended.CaptureSnapshot(ConfirmedLocation);

            if (!string.IsNullOrWhiteSpace(updateResult.CoverImageId))
            {
                coverImageId = updateResult.CoverImageId;
            }

            if (updateResult.Images is { Count: > 0 })
            {
                var retainedSet = retainedStandardUrls
                    .Concat(retainedPanoramaUrls)
                    .ToHashSet(StringComparer.Ordinal);
                var newServerStandard = updateResult.Images
                    .Where(img => !img.Is360 && !retainedSet.Contains(img.Url))
                    .ToList();
                for (var i = 0; i < Math.Min(newStandardPhotos.Count, newServerStandard.Count); i++)
                {
                    newStandardPhotos[i].UploadedPhotoId = newServerStandard[i].Id;
                    newStandardPhotos[i].UploadedUrl = newServerStandard[i].Url;
                    newStandardPhotos[i].UploadedForListingId = _createdDraftListingId;
                    newStandardPhotos[i].UploadStatus = ListingPhotoUploadStatus.Uploaded;
                    newStandardPhotos[i].UploadError = null;
                }

                var newServerPanorama = updateResult.Images
                    .Where(img => img.Is360 && !retainedSet.Contains(img.Url))
                    .ToList();
                for (var i = 0; i < Math.Min(newPanoramaPhotos.Count, newServerPanorama.Count); i++)
                {
                    newPanoramaPhotos[i].UploadedPhotoId = newServerPanorama[i].Id;
                    newPanoramaPhotos[i].UploadedUrl = newServerPanorama[i].Url;
                    newPanoramaPhotos[i].UploadedForListingId = _createdDraftListingId;
                    newPanoramaPhotos[i].UploadStatus = ListingPhotoUploadStatus.Uploaded;
                    newPanoramaPhotos[i].UploadError = null;
                }
            }
        }

        UploadProgressText = "Completing Explore sync...";
        _hasUnconfirmedPublish = true;
        var publishResult = await _listingManagementService!.PublishListingAsync(_createdDraftListingId!, coverImageId, cancellationToken);
        if (sessionEpoch != _sessionService?.SessionEpoch)
        {
            return new StagedSubmitOutcome(null, null, false, false);
        }

        if (!publishResult.IsSuccess)
        {
            UploadProgressText = "Photos updated — publish sync pending";
            var errorText = ApplyFailureValidationState(
                publishResult.HasLocationError,
                publishResult.ValidationErrorFields,
                publishResult.ErrorMessage ?? "Could not finish publishing listing. Tap submit to retry.");
            return new StagedSubmitOutcome("Publish Failed", errorText, false, false);
        }

        ResetAfterSuccessfulPublish();
        return new StagedSubmitOutcome("Published", SuccessMessage, true, true);
    }

    private static bool IsPublishedOnServer(LandlordListingDetailModel? detail) =>
        detail is not null &&
        (detail.IsPubliclyVisible ||
         string.Equals(detail.ModerationState, "Published", StringComparison.OrdinalIgnoreCase) ||
         string.Equals(detail.ModerationState, "Verified", StringComparison.OrdinalIgnoreCase) ||
         string.Equals(detail.Status, "Available", StringComparison.OrdinalIgnoreCase));

    private void ResetAfterSuccessfulPublish()
    {
        _createdDraftListingId = null;
        _draftIdempotencyKey = null;
        _lastSyncedDraftSignature = null;
        _hasUnconfirmedDraftCreate = false;
        _hasUnconfirmedDraftUpdate = false;
        _hasUnconfirmedPublish = false;
        _pendingDeletedUploadedPhotoIds.Clear();
        _removedUnconfirmedClientUploadIds.Clear();
        HasFailedUploads = false;
        UploadProgress = 1.0;
        UploadProgressText = "Published";
        PublishedStatusText = "Published";
        IsSuccess = true;
        SuccessMessage = "Listing published! Your room is now live on Explore.";
        _exploreRefreshNotifier?.NotifyListingPublished();
    }

    private string BuildDraftSignature(string effectiveAddress, decimal price, decimal deposit, double area) =>
        string.Join(
            "|",
            Title.Trim(),
            effectiveAddress,
            price.ToString(CultureInfo.InvariantCulture),
            deposit.ToString(CultureInfo.InvariantCulture),
            area.ToString("R", CultureInfo.InvariantCulture),
            SelectedRoomType ?? string.Empty,
            Description?.Trim() ?? string.Empty,
            ConfirmedLocation?.Latitude.ToString("R", CultureInfo.InvariantCulture) ?? string.Empty,
            ConfirmedLocation?.Longitude.ToString("R", CultureInfo.InvariantCulture) ?? string.Empty);

    public bool ShouldBlockNavigation(bool isForcedSessionRedirect = false)
    {
        if (isForcedSessionRedirect)
        {
            return false;
        }

        if (_sessionService is { IsAuthenticated: false })
        {
            return false;
        }

        if (IsSubmitting && _sessionService is not null && _submissionSessionEpoch != _sessionService.SessionEpoch)
        {
            return false;
        }

        return IsSubmitting;
    }

    private async Task NavigateToMainPageAsync()
    {
        if (ShouldBlockNavigation()) return;

        if (NavigationBackHandler != null)
        {
            await NavigationBackHandler.Invoke();
            return;
        }

        if (Shell.Current is { } shell)
        {
            try
            {
                await ShellNavigationService.NavigateAsync(shell, Core.Constants.AppRoutes.Explore);
                return;
            }
            catch
            {
                // Fall back to GoBackAsync below
            }
        }

        await GoBackAsync();
    }

    [RelayCommand]
    public async Task GoBackAsync()
    {
        if (ShouldBlockNavigation()) return;

        if (NavigationBackHandler != null)
        {
            await NavigationBackHandler.Invoke();
            return;
        }

        if (Shell.Current is { } shell)
        {
            if (shell.Navigation?.NavigationStack?.Count > 1)
            {
                try
                {
                    await shell.Navigation.PopAsync();
                    return;
                }
                catch
                {
                    try
                    {
                        await shell.GoToAsync("..");
                        return;
                    }
                    catch
                    {
                        // Fall back to tab navigation below
                    }
                }
            }

            try
            {
                await shell.GoToAsync($"//{Core.Constants.AppRoutes.RoomListings}");
            }
            catch
            {
                await ShellNavigationService.NavigateAsync(shell, Core.Constants.AppRoutes.Explore);
            }
        }
    }

    private async Task ShowGuardedResultPopupAsync(string title, string message, bool isSuccess)
    {
        _isShowingResultPopup = true;
        OnPropertyChanged(nameof(CanSubmit));
        OpenLocationPickerCommand.NotifyCanExecuteChanged();
        try
        {
            await ShowResultPopupAsync(title, message, isSuccess);
        }
        finally
        {
            _isShowingResultPopup = false;
            OnPropertyChanged(nameof(CanSubmit));
            OpenLocationPickerCommand.NotifyCanExecuteChanged();
        }
    }

    private Task ShowResultPopupAsync(string title, string message, bool isSuccess) =>
        ResultPopupHandler is { } handler
            ? handler(title, message, isSuccess)
            : Task.CompletedTask;

    public bool ValidateForm()
    {
        var isValid = true;

        // 1. Title validation (10 - 100 chars, BR-LST-01)
        if (string.IsNullOrWhiteSpace(Title))
        {
            TitleError = "Please enter a listing title.";
            isValid = false;
        }
        else if (Title.Trim().Length < 10 || Title.Trim().Length > 100)
        {
            TitleError = "Listing title must be between 10 and 100 characters.";
            isValid = false;
        }
        else
        {
            TitleError = null;
        }

        // 2. Room Type validation
        if (string.IsNullOrWhiteSpace(SelectedRoomType))
        {
            RoomTypeError = "Please select a property type.";
            isValid = false;
        }
        else if (RoomTypeOptions.All(o => o.Code != SelectedRoomType))
        {
            RoomTypeError = "Selected property type is invalid.";
            isValid = false;
        }
        else
        {
            RoomTypeError = null;
        }

        // 3. Area validation (5 - 200 m², BR-LST-01)
        if (string.IsNullOrWhiteSpace(AreaText))
        {
            AreaError = "Please enter the room area.";
            isValid = false;
        }
        else if (!TryParseArea(AreaText, out var area))
        {
            AreaError = "Room area must be a valid number.";
            isValid = false;
        }
        else if (!double.IsFinite(area) || area < 5 || area > 200)
        {
            AreaError = "Room area must be between 5 m² and 200 m².";
            isValid = false;
        }
        else
        {
            AreaError = null;
        }

        // 4. Address validation (validate the same effective address that will be submitted, <= 500 chars matching backend)
        var effectiveAddress = Extended.ComposedDisplayAddress ?? Address.Trim();
        if (string.IsNullOrWhiteSpace(effectiveAddress))
        {
            AddressError = "Please enter the room address.";
            isValid = false;
        }
        else if (effectiveAddress.Length > 500)
        {
            AddressError = "Room address cannot exceed 500 characters.";
            isValid = false;
        }
        else
        {
            AddressError = null;
        }

        // 5. Price validation (100,000 - 50,000,000 VND, BR-LST-01)
        var hasValidPrice = false;
        decimal parsedPrice = 0;

        if (string.IsNullOrWhiteSpace(PriceText))
        {
            PriceError = "Please enter the monthly rent.";
            isValid = false;
        }
        else if (!TryParsePrice(PriceText, out parsedPrice))
        {
            PriceError = "Monthly rent must be a valid number.";
            isValid = false;
        }
        else if (parsedPrice < 100_000 || parsedPrice > 50_000_000)
        {
            PriceError = "Monthly rent must be between 100,000 ₫ and 50,000,000 ₫/month.";
            isValid = false;
        }
        else
        {
            PriceError = null;
            hasValidPrice = true;
        }

        // 6. Deposit validation (>= 0 and <= 3 * rent, BR-LST-01)
        if (string.IsNullOrWhiteSpace(DepositText))
        {
            DepositError = "Please enter the deposit amount (enter 0 if no deposit is required).";
            isValid = false;
        }
        else if (!TryParseDeposit(DepositText, out var parsedDeposit))
        {
            DepositError = "Deposit amount must be a valid number.";
            isValid = false;
        }
        else if (parsedDeposit < 0)
        {
            DepositError = "Deposit amount cannot be negative.";
            isValid = false;
        }
        else if (hasValidPrice && parsedDeposit > 3 * parsedPrice)
        {
            DepositError = "Deposit amount cannot exceed 3 times the monthly rent.";
            isValid = false;
        }
        else
        {
            DepositError = null;
        }

        // 7. Photos validation (Min 3 standard, Max 12 total, Max 3 360°, <= 10MB each, BR-MED-01..02)
        if (PanoramaPhotos.Count > ListingFormValidator.MaxPanoramaPhotosCount)
        {
            PanoramaPhotosError = $"No more than {ListingFormValidator.MaxPanoramaPhotosCount} 360° photos are allowed.";
            isValid = false;
        }
        else
        {
            var oversizedPanorama = PanoramaPhotos.FirstOrDefault(p => p.FileSizeBytes > MaxPhotoSizeBytes);
            if (oversizedPanorama != null)
            {
                PanoramaPhotosError = $"360° photo '{oversizedPanorama.FileName}' exceeds the maximum allowed size (10 MB).";
                isValid = false;
            }
            else
            {
                PanoramaPhotosError = null;
            }
        }

        if (Photos.Count < MinPhotosCount)
        {
            PhotosError = $"Please select at least {MinPhotosCount} room photos.";
            isValid = false;
        }
        else if (Photos.Count > MaxPhotosCount)
        {
            PhotosError = $"You can select up to {MaxPhotosCount} room photos.";
            isValid = false;
        }
        else if (Photos.Count + PanoramaPhotos.Count > MaxPhotosCount)
        {
            PhotosError = $"Total standard and 360° photos cannot exceed {MaxPhotosCount} photos.";
            isValid = false;
        }
        else
        {
            var oversizedPhoto = Photos.FirstOrDefault(p => p.FileSizeBytes > MaxPhotoSizeBytes);
            if (oversizedPhoto != null)
            {
                PhotosError = $"Photo '{oversizedPhoto.FileName}' exceeds the maximum allowed size (10 MB).";
                isValid = false;
            }
            else
            {
                PhotosError = null;
            }
        }

        // 8. Description validation (<= 2000 chars, BR-LST-02)
        if (!string.IsNullOrWhiteSpace(Description) && Description.Trim().Length > 2000)
        {
            DescriptionError = "Detailed description cannot exceed 2,000 characters.";
            isValid = false;
        }
        else
        {
            DescriptionError = null;
        }

        // 9. Official extended fields validation (strictly required on Create)
        if (!Extended.ValidateExtendedFields(ConfirmedLocation, requireExtendedFieldsOnCreate: true))
        {
            isValid = false;
        }

        return isValid;
    }

    private string ApplyFailureValidationState(
        bool hasLocationError,
        IReadOnlyCollection<string>? validationErrorFields,
        string fallbackErrorMessage)
    {
        HasError = true;
        HasLocationSubmissionError = hasLocationError;
        ApplyApiValidationFields(validationErrorFields);

        var (earliestStep, firstError) = ResolveEarliestValidationError();
        if (earliestStep.HasValue)
        {
            Extended.CurrentStep = earliestStep.Value;
            ScrollToValidationErrorHandler?.Invoke();
        }

        var baseError = hasLocationError
            ? AppResources.GetString("ListingSubmit_InvalidForm")
            : fallbackErrorMessage;
        ErrorMessage = !hasLocationError &&
                       !string.IsNullOrWhiteSpace(firstError) &&
                       !baseError.Contains(firstError, StringComparison.OrdinalIgnoreCase)
            ? $"{baseError} ({firstError})"
            : baseError;

        return ErrorMessage;
    }

    private void ApplyApiValidationFields(IReadOnlyCollection<string>? fields)
    {
        if (fields is null || fields.Count == 0)
        {
            return;
        }

        Extended.ApplyApiValidationFields(fields);

        foreach (var rawField in fields)
        {
            if (string.IsNullOrWhiteSpace(rawField))
            {
                continue;
            }

            var normalized = rawField.Trim().ToLowerInvariant();
            var leaf = normalized.Contains('.')
                ? normalized[(normalized.LastIndexOf('.') + 1)..]
                : normalized;

            switch (leaf)
            {
                case "title":
                    TitleError = "Listing title was rejected by the server.";
                    break;
                case "roomtype":
                    RoomTypeError = "Room type is invalid.";
                    break;
                case "area":
                case "aream2":
                    AreaError = "Room area is invalid.";
                    break;
                case "description":
                    DescriptionError = "Description is invalid or too long.";
                    break;
                case "price":
                case "monthlyrentvnd":
                    PriceError = "Monthly rent is invalid.";
                    break;
                case "deposit":
                case "depositvnd":
                    DepositError = "Deposit amount is invalid.";
                    break;
                case "address":
                    AddressError = "Display address is invalid.";
                    break;
                case "latitude":
                case "longitude":
                case "coordinates":
                    HasLocationSubmissionError = true;
                    break;
                case "photos":
                case "photourls":
                case "coverimageid":
                case "coverphotoindex":
                case "panoramaphotos":
                case "images":
                    PhotosError = "Please check your room photos (at least 3 valid JPG/PNG images, max 10 MB each).";
                    break;
            }
        }
    }

    internal (int? Step, string? FirstError) ResolveEarliestValidationError()
    {
        var (extStep, extError) = Extended.GetEarliestExtendedValidationError();

        // Step 1: Basic Info
        if (!string.IsNullOrWhiteSpace(TitleError)) return (1, TitleError);
        if (!string.IsNullOrWhiteSpace(RoomTypeError)) return (1, RoomTypeError);
        if (!string.IsNullOrWhiteSpace(AreaError)) return (1, AreaError);
        if (extStep == 1) return (1, extError);
        if (!string.IsNullOrWhiteSpace(DescriptionError)) return (1, DescriptionError);

        // Step 2: Pricing & Location
        if (!string.IsNullOrWhiteSpace(PriceError)) return (2, PriceError);
        if (!string.IsNullOrWhiteSpace(DepositError)) return (2, DepositError);
        if (extStep == 2) return (2, extError);
        if (!string.IsNullOrWhiteSpace(AddressError)) return (2, AddressError);
        if (HasLocationSubmissionError) return (2, AppResources.GetString("ListingSubmit_InvalidLocation"));

        // Step 3: Amenities & Facilities
        if (extStep == 3) return (3, extError);

        // Step 4: Contact, Rules & Photos
        if (extStep == 4) return (4, extError);
        if (!string.IsNullOrWhiteSpace(PhotosError)) return (4, PhotosError);
        if (!string.IsNullOrWhiteSpace(PanoramaPhotosError)) return (4, PanoramaPhotosError);

        return (extStep, extError);
    }

    public void ClearStatusMessages()
    {
        HasError = false;
        ErrorMessage = null;
        IsSuccess = false;
        SuccessMessage = null;
        HasLocationSubmissionError = false;
        HasLocationResponseWarning = false;
    }

    private static bool TryParsePrice(string? input, out decimal result) =>
        ListingExtendedFormValidator.TryParseWholeVndAmount(input, out result, allowSignedOrMultiComma: true);

    private static bool TryParseDeposit(string? input, out decimal result) =>
        ListingExtendedFormValidator.TryParseWholeVndAmount(input, out result, allowSignedOrMultiComma: true);

    private static bool TryParseArea(string? input, out double result)
    {
        result = 0;
        if (string.IsNullOrWhiteSpace(input)) return false;

        var normalized = input.Replace(",", ".").Trim();
        if (double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
            && double.IsFinite(parsed))
        {
            result = parsed;
            return true;
        }

        return false;
    }
}
