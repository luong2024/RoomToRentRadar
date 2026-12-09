using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Models.MapSearch;
using RoomToRentRadar.Models.RoomListings;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.RoomGallery;
using RoomToRentRadar.Services.RoomListings;

namespace RoomToRentRadar.ViewModels.RoomListings;

/// <summary>
/// ViewModel for editing an existing landlord-owned room listing while preserving existing photos and coordinates.
/// </summary>
public partial class EditListingViewModel : ObservableObject, IQueryAttributable, ISubmissionNavigationGuard
{
    private readonly ILandlordListingManagementService _listingManagementService;
    private readonly IMediaPickerService _mediaPickerService;
    private readonly INavigationService _navigationService;
    private readonly IAuthSessionState? _sessionState;
    private readonly IRoomMediaManagementService? _mediaManagementService;
    private readonly IExploreRefreshNotifier? _exploreRefreshNotifier;

    private GeoCoordinate? _confirmedLocation;
    private long? _locationSessionEpoch;
    private long? _loadedSessionEpoch;
    private long? _submissionSessionEpoch;
    private string? _loadedListingId;
    private string? _loadedModerationState;
    private int _loadedStandardCount;
    private int _loadedPanoramaCount;
    private bool _isConfirmedLocationSaved;
    private bool _isPickingLocation;
    private long _loadVersion;
    private string? _pendingListingId;

    private string? _originalAddress;

    public EditListingViewModel(
        ILandlordListingManagementService listingManagementService,
        IMediaPickerService mediaPickerService,
        INavigationService navigationService,
        IAuthSessionState? sessionState = null,
        IAdministrativeDivisionService? divisionService = null,
        IAddressGeocodingService? geocodingService = null,
        IRoomMediaManagementService? mediaManagementService = null,
        IExploreRefreshNotifier? exploreRefreshNotifier = null)
    {
        _listingManagementService = listingManagementService ?? throw new ArgumentNullException(nameof(listingManagementService));
        _mediaPickerService = mediaPickerService ?? throw new ArgumentNullException(nameof(mediaPickerService));
        _navigationService = navigationService ?? throw new ArgumentNullException(nameof(navigationService));
        _sessionState = sessionState;
        _mediaManagementService = mediaManagementService;
        _exploreRefreshNotifier = exploreRefreshNotifier;

        RoomTypeOptions = RoomTypeOption.DefaultOptions;
        Photos = [];
        Photos.CollectionChanged += (_, _) => OnPhotosCollectionChanged();
        PanoramaPhotos = [];
        PanoramaPhotos.CollectionChanged += (_, _) => OnPropertyChanged(nameof(PanoramaPhotosCountText));

        Extended = new ListingExtendedFormState(divisionService, geocodingService);
        Extended.ComposedAddressChanged += composed =>
        {
            Address = composed;
            AddressError = null;
        };
        Extended.AutoLocationResolved += coordinate =>
        {
            SetConfirmedLocation(coordinate, _sessionState?.SessionEpoch, saved: false);
            HasLocationSubmissionError = false;
        };
        Extended.CoordinatesInvalidated += () =>
        {
            if (_confirmedLocation is not null)
            {
                SetConfirmedLocation(null, _sessionState?.SessionEpoch, saved: false);
            }
        };
    }

    public ListingExtendedFormState Extended { get; }

    public IReadOnlyList<RoomTypeOption> RoomTypeOptions { get; }

    public ObservableCollection<EditListingPhotoItem> Photos { get; }

    public ObservableCollection<EditListingPhotoItem> PanoramaPhotos { get; }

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

    public Func<Task>? NavigationBackHandler { get; set; }

    public Func<string, string, bool, Task>? ResultPopupHandler { get; set; }

    public Action? ScrollToValidationErrorHandler { get; set; }

    internal Func<bool>? IsPageActiveHandler { get; set; }

    internal Func<GeoCoordinate?, Task<ListingLocationPickerResult>>? LocationPickerHandler { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSubmit))]
    public partial string ListingId { get; set; } = string.Empty;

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

    [ObservableProperty]
    public partial string CurrentStatusSummary { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSubmit))]
    [NotifyCanExecuteChangedFor(nameof(OpenLocationPickerCommand))]
    public partial bool IsLoading { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSubmit))]
    [NotifyPropertyChangedFor(nameof(CanGoBack))]
    [NotifyCanExecuteChangedFor(nameof(OpenLocationPickerCommand))]
    [NotifyCanExecuteChangedFor(nameof(GoBackCommand))]
    public partial bool IsSubmitting { get; set; }

    [ObservableProperty]
    public partial bool HasError { get; set; }

    [ObservableProperty]
    public partial string? ErrorMessage { get; set; }

    [ObservableProperty]
    public partial bool IsSuccess { get; set; }

    [ObservableProperty]
    public partial string? SuccessMessage { get; set; }

    [ObservableProperty]
    public partial bool HasLocationNavigationError { get; private set; }

    [ObservableProperty]
    public partial bool HasLocationSubmissionError { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSubmit))]
    public partial bool HasLoadedDetail { get; private set; }

    public GeoCoordinate? ConfirmedLocation =>
        _locationSessionEpoch == _sessionState?.SessionEpoch ? _confirmedLocation : null;

    public string LocationSummary => ListingLocation.Describe(ConfirmedLocation, _isConfirmedLocationSaved);

    public bool CanSubmit =>
        !IsLoading &&
        !IsSubmitting &&
        !_isPickingLocation &&
        HasLoadedDetail &&
        string.Equals(_loadedListingId, ListingId, StringComparison.Ordinal) &&
        _loadedSessionEpoch == _sessionState?.SessionEpoch &&
        !string.IsNullOrWhiteSpace(ListingId);

    public bool CanGoBack => !ShouldBlockNavigation();

    public string TitleCharacterCountText => $"{Title?.Length ?? 0} / 100";

    public string DescriptionCharacterCountText => $"{Description?.Length ?? 0} / 2000";

    public string PhotosCountText => $"Selected: {Photos.Count} / {ListingFormValidator.MinPhotosCount} min photos";

    public bool HasMinimumPhotos => Photos.Count >= ListingFormValidator.MinPhotosCount;

    public string FormattedPricePreview
    {
        get
        {
            if (ListingFormValidator.TryParseWholeAmount(PriceText, out var price) && price > 0)
            {
                return $"{price:N0} VND / month";
            }

            return string.Empty;
        }
    }

    public string FormattedDepositPreview
    {
        get
        {
            if (ListingFormValidator.TryParseWholeAmount(DepositText, out var deposit))
            {
                return deposit == 0 ? "No deposit (0 VND)" : $"{deposit:N0} VND";
            }

            return string.Empty;
        }
    }

    public string FormattedAreaPreview
    {
        get
        {
            if (ListingFormValidator.TryParseArea(AreaText, out var area) && area > 0)
            {
                return $"{area:0.#} m²";
            }

            return string.Empty;
        }
    }

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query is null)
        {
            return;
        }

        if (query.TryGetValue("listingId", out var rawId) && rawId is not null)
        {
            var decoded = Uri.UnescapeDataString(rawId.ToString() ?? string.Empty).Trim();
            if (!string.IsNullOrWhiteSpace(decoded))
            {
                if (!string.Equals(decoded, _loadedListingId, StringComparison.Ordinal) || !HasLoadedDetail)
                {
                    InvalidateLoadedDetail();
                    _pendingListingId = decoded;
                }

                ListingId = decoded;
            }
        }
    }

    public async Task InitializeIfNeededAsync(CancellationToken cancellationToken = default)
    {
        RefreshLocationForSession();
        if (!string.IsNullOrWhiteSpace(_pendingListingId))
        {
            var id = _pendingListingId;
            _pendingListingId = null;
            await LoadListingAsync(id, cancellationToken);
        }
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    public async Task LoadListingAsync(string? listingId = null, CancellationToken cancellationToken = default)
    {
        var targetId = string.IsNullOrWhiteSpace(listingId) ? ListingId : listingId.Trim();
        if (string.IsNullOrWhiteSpace(targetId))
        {
            InvalidateLoadedDetail();
            HasError = true;
            ErrorMessage = "Listing ID is missing.";
            return;
        }

        var loadVersion = Interlocked.Increment(ref _loadVersion);
        var sessionEpoch = _sessionState?.SessionEpoch;
        InvalidateLoadedDetail();
        ClearStatusMessages();
        IsLoading = true;

        try
        {
            var detail = await _listingManagementService.GetListingDetailAsync(targetId, cancellationToken);
            if (loadVersion != _loadVersion || sessionEpoch != _sessionState?.SessionEpoch)
            {
                return;
            }

            if (detail is null)
            {
                HasError = true;
                ErrorMessage = "Listing details could not be loaded.";
                return;
            }

            ApplyDetail(detail, sessionEpoch);
            await Extended.HydrateFromDetailAsync(detail, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            if (loadVersion == _loadVersion && sessionEpoch == _sessionState?.SessionEpoch)
            {
                HasError = true;
                ErrorMessage = "Listing details could not be loaded. Please try again.";
            }
        }
        finally
        {
            if (loadVersion == _loadVersion)
            {
                IsLoading = false;
            }
        }
    }

    internal void ApplyDetail(LandlordListingDetailModel detail, long? sessionEpoch)
    {
        ListingId = detail.ListingId;
        Title = detail.Title;
        Address = detail.Address;
        _originalAddress = detail.Address?.Trim();
        PriceText = decimal.Truncate(detail.MonthlyRentVnd).ToString(CultureInfo.InvariantCulture);
        DepositText = decimal.Truncate(detail.DepositVnd).ToString(CultureInfo.InvariantCulture);
        AreaText = detail.AreaM2.ToString("0.##", CultureInfo.InvariantCulture);
        SelectedRoomType = detail.RoomType;
        Description = detail.Description;
        CurrentStatusSummary = detail.IsPubliclyVisible
            ? "Currently Published & Verified (editing will submit it for review again)"
            : $"Current status: {detail.ModerationState}";

        Photos.Clear();
        PanoramaPhotos.Clear();
        if (detail.Images is { Count: > 0 })
        {
            var orderedImages = detail.Images
                .Where(i => !string.IsNullOrWhiteSpace(i.Url))
                .OrderBy(i => i.DisplayOrder)
                .ToList();

            var standardImages = orderedImages.Where(i => !i.Is360).ToList();
            var hasExplicitCover = standardImages.Any(i =>
                i.IsCover ||
                (!string.IsNullOrWhiteSpace(detail.CoverImageId) &&
                 string.Equals(i.Id, detail.CoverImageId, StringComparison.Ordinal)));

            foreach (var image in orderedImages)
            {
                if (image.Is360)
                {
                    PanoramaPhotos.Add(EditListingPhotoItem.FromRemoteUrl(image.Url, is360: true, remotePhotoId: image.Id, isCover: false));
                }
                else
                {
                    var isCover = image.IsCover ||
                        (!string.IsNullOrWhiteSpace(detail.CoverImageId) &&
                         string.Equals(image.Id, detail.CoverImageId, StringComparison.Ordinal));
                    Photos.Add(EditListingPhotoItem.FromRemoteUrl(image.Url, is360: false, remotePhotoId: image.Id, isCover: isCover));
                }
            }

            if (hasExplicitCover && Photos.Count > 0)
            {
                // Ensure only the server-selected cover remains marked IsCover (CollectionChanged may have defaulted index 0).
                var matchedCover = Photos.FirstOrDefault(p =>
                    (!string.IsNullOrWhiteSpace(detail.CoverImageId) && string.Equals(p.RemotePhotoId, detail.CoverImageId, StringComparison.Ordinal)) ||
                    standardImages.Any(i => i.IsCover && string.Equals(i.Url, p.RemoteUrl, StringComparison.Ordinal)));
                if (matchedCover is not null)
                {
                    foreach (var item in Photos)
                    {
                        item.IsCover = ReferenceEquals(item, matchedCover);
                    }
                }
            }
        }
        else
        {
            foreach (var imageUrl in detail.ImageUrls.Where(url => !string.IsNullOrWhiteSpace(url)))
            {
                var isCover = !string.IsNullOrWhiteSpace(detail.CoverImageUrl) &&
                    string.Equals(imageUrl, detail.CoverImageUrl, StringComparison.Ordinal);
                Photos.Add(EditListingPhotoItem.FromRemoteUrl(imageUrl, is360: false, remotePhotoId: null, isCover: isCover));
            }
        }

        SetConfirmedLocation(detail.Location, sessionEpoch, saved: detail.Location is not null);
        _loadedListingId = detail.ListingId;
        _loadedModerationState = detail.ModerationState;
        _loadedStandardCount = Photos.Count;
        _loadedPanoramaCount = PanoramaPhotos.Count;
        _loadedSessionEpoch = sessionEpoch;
        HasLoadedDetail = true;
        OnPropertyChanged(nameof(CanSubmit));
        ClearFieldErrors();
    }

    public void RefreshLocationForSession()
    {
        if (HasLoadedDetail && _loadedSessionEpoch != _sessionState?.SessionEpoch)
        {
            InvalidateLoadedDetail();
        }

        if (_confirmedLocation is not null && ConfirmedLocation is null)
        {
            SetConfirmedLocation(null, _sessionState?.SessionEpoch, saved: false);
            HasLocationSubmissionError = false;
        }
    }

    private void InvalidateLoadedDetail()
    {
        _loadedListingId = null;
        _loadedModerationState = null;
        _loadedStandardCount = 0;
        _loadedPanoramaCount = 0;
        _loadedSessionEpoch = null;
        HasLoadedDetail = false;
        OnPropertyChanged(nameof(CanSubmit));
    }

    private bool CanOpenLocationPicker() => !IsLoading && !IsSubmitting && !_isPickingLocation;

    [RelayCommand(CanExecute = nameof(CanOpenLocationPicker))]
    public async Task OpenLocationPickerAsync()
    {
        if (!CanOpenLocationPicker())
        {
            return;
        }

        var sessionEpoch = _sessionState?.SessionEpoch;
        RefreshLocationForSession();
        SetPickingLocation(true);
        HasLocationNavigationError = false;

        try
        {
            var result = LocationPickerHandler is { } openPicker
                ? await openPicker(ConfirmedLocation)
                : new ListingLocationPickerResult(ListingLocationPickerOutcome.Failed);

            if (sessionEpoch != _sessionState?.SessionEpoch)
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
            }
        }
        catch (Exception)
        {
            HasLocationNavigationError = sessionEpoch == _sessionState?.SessionEpoch;
        }
        finally
        {
            SetPickingLocation(false);
        }
    }

    [RelayCommand]
    public void SelectRoomType(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return;
        }

        SelectedRoomType = code;
        RoomTypeError = null;
    }

    [RelayCommand]
    public async Task PickPhotosAsync(CancellationToken cancellationToken = default)
    {
        if (IsLoading || IsSubmitting || _isPickingLocation)
        {
            return;
        }

        try
        {
            var pickedPhotos = await _mediaPickerService.PickPhotosAsync(cancellationToken);
            if (pickedPhotos is null || pickedPhotos.Count == 0)
            {
                return;
            }

            string? batchError = null;
            foreach (var photo in pickedPhotos)
            {
                if (Photos.Count + PanoramaPhotos.Count >= ListingFormValidator.MaxPhotosCount)
                {
                    batchError = $"No more than {ListingFormValidator.MaxPhotosCount} total photos (including 360°) are allowed.";
                    break;
                }

                if (ListingFormValidator.ValidateNewPhoto(photo) is { } validationError)
                {
                    batchError = validationError;
                    continue;
                }

                var isDuplicate = Photos.Any(p =>
                    !p.IsExisting &&
                    p.LocalPhoto is not null &&
                    string.Equals(p.LocalPhoto.FilePath, photo.FilePath, StringComparison.OrdinalIgnoreCase));

                if (!isDuplicate)
                {
                    Photos.Add(EditListingPhotoItem.FromLocalPhoto(photo));
                }
            }

            PhotosError = batchError ?? ListingFormValidator.ValidatePhotos(Photos);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            PhotosError = $"Unable to read selected images: {ex.Message}";
        }
    }

    [RelayCommand]
    public void RemovePhoto(EditListingPhotoItem? photo)
    {
        if (photo is null || IsLoading || IsSubmitting)
        {
            return;
        }

        Photos.Remove(photo);
        PhotosError = ListingFormValidator.ValidatePhotos(Photos);
    }

    [RelayCommand]
    public async Task PickPanoramaPhotosAsync(CancellationToken cancellationToken = default)
    {
        if (IsLoading || IsSubmitting || _isPickingLocation)
        {
            return;
        }

        PanoramaPhotosError = null;
        try
        {
            var pickedPhotos = await _mediaPickerService.PickPhotosAsync(cancellationToken);
            if (pickedPhotos is null || pickedPhotos.Count == 0)
            {
                return;
            }

            string? batchError = null;
            foreach (var photo in pickedPhotos)
            {
                if (PanoramaPhotos.Count >= ListingFormValidator.MaxPanoramaPhotosCount ||
                    Photos.Count + PanoramaPhotos.Count >= ListingFormValidator.MaxPhotosCount)
                {
                    batchError = PanoramaPhotos.Count >= ListingFormValidator.MaxPanoramaPhotosCount
                        ? $"No more than {ListingFormValidator.MaxPanoramaPhotosCount} 360° photos are allowed."
                        : $"No more than {ListingFormValidator.MaxPhotosCount} total photos (including 360°) are allowed.";
                    break;
                }

                if (ListingFormValidator.ValidateNewPhoto(photo) is { } validationError)
                {
                    batchError = validationError;
                    continue;
                }

                var isDuplicate = PanoramaPhotos.Any(p =>
                    !p.IsExisting &&
                    p.LocalPhoto is not null &&
                    string.Equals(p.LocalPhoto.FilePath, photo.FilePath, StringComparison.OrdinalIgnoreCase));

                if (!isDuplicate)
                {
                    photo.Is360 = true;
                    photo.IsCover = false;
                    PanoramaPhotos.Add(EditListingPhotoItem.FromLocalPhoto(photo, is360: true));
                }
            }

            PanoramaPhotosError = batchError;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            PanoramaPhotosError = $"Unable to read selected 360° images: {ex.Message}";
        }
    }

    [RelayCommand]
    public void RemovePanoramaPhoto(EditListingPhotoItem? photo)
    {
        if (photo is null || IsLoading || IsSubmitting)
        {
            return;
        }

        PanoramaPhotos.Remove(photo);
        PanoramaPhotosError = null;
    }

    [RelayCommand]
    public async Task SaveListingAsync(CancellationToken cancellationToken = default)
    {
        if (!CanSubmit)
        {
            return;
        }

        ClearStatusMessages();

        var effectiveAddress = Extended.ComposedDisplayAddress ?? Address.Trim();
        var addressChanged = _originalAddress is not null &&
                             !string.Equals(effectiveAddress, _originalAddress, StringComparison.Ordinal);

        var validation = ListingFormValidator.Validate(
            Title,
            SelectedRoomType,
            AreaText,
            effectiveAddress,
            PriceText,
            DepositText,
            Description,
            Photos,
            RoomTypeOptions);

        if (Photos.Count + PanoramaPhotos.Count > ListingFormValidator.MaxPhotosCount)
        {
            PanoramaPhotosError = $"No more than {ListingFormValidator.MaxPhotosCount} total photos (including 360°) are allowed.";
        }
        else if (PanoramaPhotos.Count > ListingFormValidator.MaxPanoramaPhotosCount)
        {
            PanoramaPhotosError = $"No more than {ListingFormValidator.MaxPanoramaPhotosCount} 360° photos are allowed.";
        }
        else
        {
            PanoramaPhotosError = null;
        }

        ApplyValidationResult(validation);
        var extendedValid = Extended.ValidateExtendedFields(ConfirmedLocation, addressChangedOnEdit: addressChanged);
        if (!validation.IsValid || !extendedValid || PanoramaPhotosError is not null)
        {
            var (earliestStep, firstError) = ResolveEarliestValidationError();
            if (earliestStep.HasValue)
            {
                Extended.CurrentStep = earliestStep.Value;
                ScrollToValidationErrorHandler?.Invoke();
            }

            HasError = true;
            ErrorMessage = string.IsNullOrWhiteSpace(firstError)
                ? "Please fix the highlighted fields before saving."
                : $"Please fix the highlighted fields before saving. ({firstError})";
            await ShowResultPopupAsync("Check Listing Details", ErrorMessage, isSuccess: false);
            return;
        }

        var sessionEpoch = _sessionState?.SessionEpoch;
        var shouldNavigateBack = false;
        string? popupTitle = null;
        string? popupMessage = null;
        var popupIsSuccess = false;
        _submissionSessionEpoch = sessionEpoch;
        IsSubmitting = true;

        try
        {
            var localNewItems = Photos
                .Concat(PanoramaPhotos)
                .Where(p => !p.IsExisting && p.LocalPhoto is not null)
                .ToList();

            var isRejectedListing = string.Equals(_loadedModerationState, "Rejected", StringComparison.OrdinalIgnoreCase);
            var existingStandardCount = Photos.Count(p => p.IsExisting);
            var existingPanoramaCount = PanoramaPhotos.Count(p => p.IsExisting);
            var removedAnyExistingPhoto = existingStandardCount < _loadedStandardCount || existingPanoramaCount < _loadedPanoramaCount;
            var newStandardCount = Photos.Count(p => !p.IsExisting && p.LocalPhoto is not null);
            var newPanoramaCount = PanoramaPhotos.Count(p => !p.IsExisting && p.LocalPhoto is not null);
            var wouldExceedServerGalleryQuotaBeforeDelete =
                (_loadedStandardCount + _loadedPanoramaCount + newStandardCount + newPanoramaCount) > ListingFormValidator.MaxPhotosCount ||
                (_loadedPanoramaCount + newPanoramaCount) > ListingFormValidator.MaxPanoramaPhotosCount;

            // Use PUT multipart directly when resubmitting a Rejected listing (Gallery API rejects edits on Rejected listings)
            // or when replacing photos on a full gallery (PUT validates quota on the final retained + new set).
            var uploadedViaGallery = false;
            var shouldUseGalleryPreUpload = _mediaManagementService is not null &&
                localNewItems.Count > 0 &&
                !isRejectedListing &&
                !(removedAnyExistingPhoto && wouldExceedServerGalleryQuotaBeforeDelete);

            if (shouldUseGalleryPreUpload)
            {
                uploadedViaGallery = true;
                HasFailedUploads = false;
                IsUploadProgressVisible = true;
                var totalCount = localNewItems.Count;
                var uploadedCount = localNewItems.Count(p => p.LocalPhoto!.HasConfirmedUpload);
                var failedCount = 0;
                UploadProgress = totalCount > 0 ? (double)uploadedCount / totalCount : 1.0;

                foreach (var item in localNewItems)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var local = item.LocalPhoto!;
                    if (local.HasConfirmedUpload)
                    {
                        continue;
                    }

                    local.UploadStatus = ListingPhotoUploadStatus.Uploading;
                    local.UploadError = null;
                    UploadProgressText = $"Uploading photo {Math.Min(uploadedCount + 1, totalCount)} / {totalCount}...";

                    try
                    {
                        await using var stream = await local.OpenReadStreamAsync();
                        var uploadResult = await _mediaManagementService!.UploadPhotoAsync(
                            ListingId,
                            stream,
                            local.FileName,
                            local.ContentType,
                            item.Is360,
                            caption: null,
                            cancellationToken,
                            clientUploadId: local.Id);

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
                            local.UploadedPhotoId = uploadResult.Data.Id;
                            local.UploadedUrl = canonicalUrl;
                            local.UploadStatus = ListingPhotoUploadStatus.Uploaded;
                            local.UploadError = null;
                            uploadedCount++;
                            UploadProgress = (double)uploadedCount / totalCount;
                        }
                        else
                        {
                            local.UploadStatus = ListingPhotoUploadStatus.Failed;
                            local.UploadError = uploadResult.ErrorMessage ?? "Upload failed.";
                            failedCount++;
                        }
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        local.UploadStatus = ListingPhotoUploadStatus.Pending;
                        throw;
                    }
                    catch (Exception ex)
                    {
                        local.UploadStatus = ListingPhotoUploadStatus.Failed;
                        local.UploadError = ex.Message;
                        failedCount++;
                    }
                }

                if (failedCount > 0)
                {
                    HasFailedUploads = true;
                    UploadProgressText = $"{uploadedCount} / {totalCount} uploaded ({failedCount} failed)";
                    HasError = true;
                    ErrorMessage = $"{failedCount} photo(s) failed to upload. Tap 'Retry Failed Photos' to retry without re-uploading completed photos.";
                    popupTitle = "Upload Incomplete";
                    popupMessage = ErrorMessage;
                    popupIsSuccess = false;
                    return;
                }

                UploadProgressText = "Saving listing changes...";
            }

            var retainedUrls = Photos
                .Select(p => p.IsExisting ? p.RemoteUrl : (uploadedViaGallery ? p.LocalPhoto?.UploadedUrl : null))
                .Where(url => !string.IsNullOrWhiteSpace(url))
                .Select(url => url!)
                .ToList();

            var retainedPanoramaUrls = PanoramaPhotos
                .Select(p => p.IsExisting ? p.RemoteUrl : (uploadedViaGallery ? p.LocalPhoto?.UploadedUrl : null))
                .Where(url => !string.IsNullOrWhiteSpace(url))
                .Select(url => url!)
                .ToList();

            var newPhotos = uploadedViaGallery
                ? new List<ListingPhotoItem>()
                : Photos
                    .Where(p => !p.IsExisting && p.LocalPhoto is not null)
                    .Select(p => p.LocalPhoto!)
                    .ToList();

            var newPanoramaPhotos = uploadedViaGallery
                ? new List<ListingPhotoItem>()
                : PanoramaPhotos
                    .Where(p => !p.IsExisting && p.LocalPhoto is not null)
                    .Select(p => p.LocalPhoto!)
                    .ToList();

            var selectedCover = Photos.FirstOrDefault(p => p.IsCover) ?? Photos.FirstOrDefault();
            string? coverImageId = null;
            int? coverPhotoIndex = null;
            if (selectedCover is not null)
            {
                if (selectedCover.IsExisting && !string.IsNullOrWhiteSpace(selectedCover.RemotePhotoId))
                {
                    coverImageId = selectedCover.RemotePhotoId;
                }
                else if (uploadedViaGallery && !string.IsNullOrWhiteSpace(selectedCover.LocalPhoto?.UploadedPhotoId))
                {
                    coverImageId = selectedCover.LocalPhoto!.UploadedPhotoId;
                }
                else if (!selectedCover.IsExisting && selectedCover.LocalPhoto is not null)
                {
                    var idx = newPhotos.IndexOf(selectedCover.LocalPhoto);
                    if (idx >= 0)
                    {
                        coverPhotoIndex = idx;
                    }
                }
            }

            var request = new UpdateListingRequest(
                ListingId: ListingId,
                Title: Title.Trim(),
                Address: effectiveAddress,
                MonthlyRentVnd: validation.ParsedPrice,
                DepositVnd: validation.ParsedDeposit,
                AreaM2: validation.ParsedArea,
                RoomType: SelectedRoomType!,
                Description: string.IsNullOrWhiteSpace(Description) ? null : Description.Trim(),
                RetainedImageUrls: retainedUrls,
                NewPhotos: newPhotos,
                Location: ConfirmedLocation,
                ExtendedPayload: ListingExtendedRequestMapper.BuildUpdatePayload(Extended),
                NewPanoramaPhotos: newPanoramaPhotos,
                RetainedPanoramaUrls: retainedPanoramaUrls,
                CoverImageId: coverImageId,
                CoverPhotoIndex: coverPhotoIndex);

            var result = await _listingManagementService.UpdateListingAsync(request, cancellationToken);
            if (sessionEpoch != _sessionState?.SessionEpoch || !IsPageStillActive())
            {
                return;
            }

            if (result.IsSuccess)
            {
                HasFailedUploads = false;
                UploadProgress = 1.0;

                if (result.Images is { Count: > 0 })
                {
                    Photos.Clear();
                    PanoramaPhotos.Clear();
                    foreach (var img in result.Images.Where(i => !string.IsNullOrWhiteSpace(i.Url)).OrderBy(i => i.DisplayOrder))
                    {
                        if (img.Is360)
                        {
                            PanoramaPhotos.Add(EditListingPhotoItem.FromRemoteUrl(img.Url, is360: true, remotePhotoId: img.Id));
                        }
                        else
                        {
                            var isCover = img.IsCover ||
                                (!string.IsNullOrWhiteSpace(result.CoverImageId) &&
                                 string.Equals(img.Id, result.CoverImageId, StringComparison.Ordinal));
                            Photos.Add(EditListingPhotoItem.FromRemoteUrl(img.Url, is360: false, remotePhotoId: img.Id, isCover: isCover));
                        }
                    }
                }
                else if (result.UpdatedImageUrls is { Count: > 0 })
                {
                    Photos.Clear();
                    foreach (var url in result.UpdatedImageUrls)
                    {
                        Photos.Add(EditListingPhotoItem.FromRemoteUrl(url));
                    }
                }

                if (result.PersistedLocation is { } persisted && ListingLocation.IsValid(persisted))
                {
                    SetConfirmedLocation(persisted, sessionEpoch, saved: true);
                }

                _originalAddress = effectiveAddress;
                Extended.CaptureSnapshot(ConfirmedLocation);

                IsSuccess = true;
                if (result.IsPublished)
                {
                    CurrentStatusSummary = "Current status: Published";
                    UploadProgressText = "Published";
                    SuccessMessage = "Listing updated and published on Explore.";
                    popupTitle = "Published";
                    popupMessage = SuccessMessage;
                    _exploreRefreshNotifier?.NotifyListingPublished();
                }
                else
                {
                    CurrentStatusSummary = "Current status: PendingReview";
                    UploadProgressText = "Saved";
                    SuccessMessage = "Your listing changes have been saved successfully.";
                    popupTitle = "Success";
                    popupMessage = SuccessMessage;
                }
                popupIsSuccess = true;
                shouldNavigateBack = true;
            }
            else
            {
                HasError = true;
                HasLocationSubmissionError = result.HasLocationError;
                ApplyApiValidationFields(result.ValidationErrorFields);

                var (earliestStep, firstError) = ResolveEarliestValidationError();
                if (earliestStep.HasValue)
                {
                    Extended.CurrentStep = earliestStep.Value;
                    ScrollToValidationErrorHandler?.Invoke();
                }

                var baseError = result.ErrorMessage ?? "Could not save listing changes.";
                ErrorMessage = !result.HasLocationError && !string.IsNullOrWhiteSpace(firstError) &&
                               !baseError.Contains(firstError, StringComparison.OrdinalIgnoreCase)
                    ? $"{baseError} ({firstError})"
                    : baseError;
                popupTitle = "Update Failed";
                popupMessage = ErrorMessage;
                popupIsSuccess = false;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            if (sessionEpoch == _sessionState?.SessionEpoch && IsPageStillActive())
            {
                HasError = true;
                ErrorMessage = "Could not save listing changes. Please try again.";
                popupTitle = "Update Failed";
                popupMessage = ErrorMessage;
                popupIsSuccess = false;
            }
        }
        finally
        {
            IsSubmitting = false;
            _submissionSessionEpoch = null;
        }

        if (popupTitle is not null && popupMessage is not null &&
            sessionEpoch == _sessionState?.SessionEpoch && IsPageStillActive())
        {
            await ShowResultPopupAsync(popupTitle, popupMessage, popupIsSuccess);
        }

        if (shouldNavigateBack && sessionEpoch == _sessionState?.SessionEpoch && IsPageStillActive())
        {
            await GoBackAsync();
        }
    }

    public bool ShouldBlockNavigation(bool isForcedSessionRedirect = false)
    {
        if (isForcedSessionRedirect)
        {
            return false;
        }

        if (_sessionState is { IsAuthenticated: false })
        {
            return false;
        }

        if (IsSubmitting && _sessionState is not null && _submissionSessionEpoch != _sessionState.SessionEpoch)
        {
            return false;
        }

        return IsSubmitting;
    }

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    public async Task GoBackAsync()
    {
        if (ShouldBlockNavigation())
        {
            return;
        }

        if (NavigationBackHandler is not null)
        {
            await NavigationBackHandler();
            return;
        }

        await _navigationService.GoToAsync("..");
    }

    private bool IsPageStillActive() => IsPageActiveHandler?.Invoke() ?? true;

    private Task ShowResultPopupAsync(string title, string message, bool isSuccess) =>
        ResultPopupHandler is { } handler
            ? handler(title, message, isSuccess)
            : Task.CompletedTask;

    [RelayCommand]
    public void SelectCoverPhoto(EditListingPhotoItem? photo)
    {
        if (photo is null || IsLoading || IsSubmitting || !Photos.Contains(photo))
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
        SaveListingAsync(cancellationToken);

    private void OnPhotosCollectionChanged()
    {
        OnPropertyChanged(nameof(PhotosCountText));
        OnPropertyChanged(nameof(HasMinimumPhotos));

        if (Photos.Count > 0 && !Photos.Any(p => p.IsCover))
        {
            Photos[0].IsCover = true;
        }
    }

    private void SetPickingLocation(bool value)
    {
        _isPickingLocation = value;
        OnPropertyChanged(nameof(CanSubmit));
        OnPropertyChanged(nameof(CanGoBack));
        OpenLocationPickerCommand.NotifyCanExecuteChanged();
        GoBackCommand.NotifyCanExecuteChanged();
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

    private void ApplyValidationResult(ListingFormValidationResult validation)
    {
        TitleError = validation.TitleError;
        RoomTypeError = validation.RoomTypeError;
        AreaError = validation.AreaError;
        AddressError = validation.AddressError;
        PriceError = validation.PriceError;
        DepositError = validation.DepositError;
        PhotosError = validation.PhotosError;
        DescriptionError = validation.DescriptionError;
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
                case "imageurlstoretain":
                case "coverphotoindex":
                case "panoramaphotos":
                    PhotosError = "Please check your room photos (at least 3 valid JPG/PNG images, max 10 MB each).";
                    break;
            }
        }
    }

    internal (int? Step, string? FirstError) ResolveEarliestValidationError()
    {
        var (extStep, extError) = Extended.GetEarliestExtendedValidationError();

        if (!string.IsNullOrWhiteSpace(TitleError)) return (1, TitleError);
        if (!string.IsNullOrWhiteSpace(RoomTypeError)) return (1, RoomTypeError);
        if (!string.IsNullOrWhiteSpace(AreaError)) return (1, AreaError);
        if (extStep == 1) return (1, extError);
        if (!string.IsNullOrWhiteSpace(DescriptionError)) return (1, DescriptionError);

        if (!string.IsNullOrWhiteSpace(PriceError)) return (2, PriceError);
        if (!string.IsNullOrWhiteSpace(DepositError)) return (2, DepositError);
        if (extStep == 2) return (2, extError);
        if (!string.IsNullOrWhiteSpace(AddressError)) return (2, AddressError);
        if (HasLocationSubmissionError) return (2, AppResources.GetString("ListingSubmit_InvalidLocation"));

        if (extStep == 4) return (4, extError);
        if (!string.IsNullOrWhiteSpace(PhotosError)) return (4, PhotosError);
        if (!string.IsNullOrWhiteSpace(PanoramaPhotosError)) return (4, PanoramaPhotosError);

        return (extStep, extError);
    }

    private void ClearFieldErrors()
    {
        TitleError = null;
        RoomTypeError = null;
        AreaError = null;
        AddressError = null;
        PriceError = null;
        DepositError = null;
        PhotosError = null;
        DescriptionError = null;
    }

    private void ClearStatusMessages()
    {
        HasError = false;
        ErrorMessage = null;
        IsSuccess = false;
        SuccessMessage = null;
        HasLocationSubmissionError = false;
    }
}
