using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Infrastructure.Api;
using RoomToRentRadar.Models.MapSearch;
using RoomToRentRadar.Models.RoomListings;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.RoomListings;
using RoomToRentRadar.Shared.Services;

namespace RoomToRentRadar.ViewModels.RoomListings;

public partial class CreateListingViewModel : ObservableObject, ISubmissionNavigationGuard
{
    private static readonly CultureInfo ViCulture = new("vi-VN");
    public const long MaxPhotoSizeBytes = 10 * 1024 * 1024; // 10 MB per BR-MED-02
    public const int MinPhotosCount = 3;
    public const int MaxPhotosCount = 20;

    private readonly ICreateListingService _createListingService;
    private readonly IMediaPickerService _mediaPickerService;
    private readonly IAuthenticationSessionService? _sessionService;
    private GeoCoordinate? _confirmedLocation;
    private long? _locationSessionEpoch;
    private long? _submissionSessionEpoch;
    private CancellationTokenSource? _submissionCancellation;
    private bool _isConfirmedLocationSaved;
    private bool _isPickingLocation;
    private bool _isShowingResultPopup;

    public CreateListingViewModel(
        ICreateListingService createListingService,
        IMediaPickerService mediaPickerService,
        IAuthenticationSessionService? sessionService = null,
        IAdministrativeDivisionService? divisionService = null,
        IAddressGeocodingService? geocodingService = null)
    {
        _createListingService = createListingService ?? throw new ArgumentNullException(nameof(createListingService));
        _mediaPickerService = mediaPickerService ?? throw new ArgumentNullException(nameof(mediaPickerService));
        _sessionService = sessionService;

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

        // Update cover status: first photo is cover
        for (int i = 0; i < Photos.Count; i++)
        {
            Photos[i].IsCover = i == 0;
        }

        if (Photos.Count >= MinPhotosCount && Photos.Count <= MaxPhotosCount)
        {
            PhotosError = null;
        }
    }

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
                ListingLocation.IsValid(result.Location) && _confirmedLocation != result.Location)
            {
                Extended.RegisterManualLocationSelected();
                SetConfirmedLocation(result.Location, sessionEpoch, saved: false);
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

            foreach (var photo in pickedPhotos)
            {
                if (Photos.Count + PanoramaPhotos.Count >= MaxPhotosCount)
                {
                    PhotosError = $"You can select up to {MaxPhotosCount} photos.";
                    break;
                }

                // Check extension
                var ext = Path.GetExtension(photo.FileName)?.ToLowerInvariant();
                if (ext is not ".jpg" and not ".jpeg" and not ".png")
                {
                    PhotosError = $"Photo '{photo.FileName}' must be in JPG or PNG format.";
                    continue;
                }

                // Check size (<= 10MB)
                if (photo.FileSizeBytes > MaxPhotoSizeBytes)
                {
                    PhotosError = $"Photo '{photo.FileName}' exceeds the maximum allowed size (10 MB).";
                    continue;
                }

                // Avoid duplicate file paths
                if (!Photos.Any(p => string.Equals(p.FilePath, photo.FilePath, StringComparison.OrdinalIgnoreCase)))
                {
                    photo.IsCover = Photos.Count == 0;
                    Photos.Add(photo);
                }
            }

            if (Photos.Count >= MinPhotosCount && Photos.Count <= MaxPhotosCount)
            {
                PhotosError = null;
            }
            else if (Photos.Count < MinPhotosCount)
            {
                PhotosError = $"Please select at least {MinPhotosCount} room photos.";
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

        Photos.Remove(photo);

        if (Photos.Count < MinPhotosCount)
        {
            PhotosError = $"Please select at least {MinPhotosCount} room photos.";
        }
        else if (Photos.Count <= MaxPhotosCount)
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
                        : $"Tổng số ảnh thường và 360° tối đa là {MaxPhotosCount} ảnh.";
                    break;
                }

                var ext = Path.GetExtension(photo.FileName)?.ToLowerInvariant();
                if (ext is not ".jpg" and not ".jpeg" and not ".png")
                {
                    PanoramaPhotosError = $"Ảnh 360° '{photo.FileName}' không đúng định dạng JPG hoặc PNG.";
                    continue;
                }

                if (photo.FileSizeBytes > MaxPhotoSizeBytes)
                {
                    PanoramaPhotosError = $"Ảnh 360° '{photo.FileName}' vượt quá dung lượng tối đa 10 MB.";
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
            PanoramaPhotosError = $"Không thể tải ảnh 360°: {ex.Message}";
        }
    }

    [RelayCommand]
    public void RemovePanoramaPhoto(ListingPhotoItem? photo)
    {
        if (photo == null || IsSubmitting) return;
        PanoramaPhotos.Remove(photo);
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
                PanoramaPhotos = PanoramaPhotos.ToList()
            };

            var result = await _createListingService.CreateListingAsync(request, submission.Token).WaitAsync(submission.Token);
            if (sessionEpoch != _sessionService?.SessionEpoch)
            {
                return;
            }

            if (result.IsSuccess)
            {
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
                SuccessMessage = "Your rental listing has been created successfully.";
                popupTitle = "Success";
                popupMessage = "Your rental listing has been created successfully.";
                popupIsSuccess = true;
                shouldNavigateToMain = true;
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

                var baseError = result.HasLocationError
                    ? AppResources.GetString("ListingSubmit_InvalidForm")
                    : result.ErrorMessage ?? AppResources.GetString("ListingSubmit_Unconfirmed");
                ErrorMessage = !result.HasLocationError && !string.IsNullOrWhiteSpace(firstError) &&
                               !baseError.Contains(firstError, StringComparison.OrdinalIgnoreCase)
                    ? $"{baseError} ({firstError})"
                    : baseError;
                popupTitle = "Submission Failed";
                popupMessage = ErrorMessage;
                popupIsSuccess = false;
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

        // 4. Address validation (<= 200 chars, BR-LST-01)
        if (string.IsNullOrWhiteSpace(Address))
        {
            AddressError = "Please enter the room address.";
            isValid = false;
        }
        else if (Address.Trim().Length > 200)
        {
            AddressError = "Room address cannot exceed 200 characters.";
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

        // 7. Photos validation (Min 3, Max 20, <= 10MB each, BR-MED-01..02)
        if (Photos.Count + PanoramaPhotos.Count > MaxPhotosCount)
        {
            PhotosError = $"Tổng số ảnh thường và 360° tối đa là {MaxPhotosCount} ảnh.";
            isValid = false;
        }

        if (PanoramaPhotos.Count > ListingFormValidator.MaxPanoramaPhotosCount)
        {
            PanoramaPhotosError = $"No more than {ListingFormValidator.MaxPanoramaPhotosCount} 360° photos are allowed.";
            isValid = false;
        }
        else
        {
            PanoramaPhotosError = null;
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

        // 9. Extended fields validation (when supplied)
        if (!Extended.ValidateExtendedFields(ConfirmedLocation))
        {
            isValid = false;
        }

        return isValid;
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

    private static bool TryParsePrice(string? input, out decimal result)
    {
        result = 0;
        if (string.IsNullOrWhiteSpace(input)) return false;

        var cleaned = input.Replace(".", string.Empty).Replace(",", string.Empty).Replace(" ", string.Empty).Trim();
        return decimal.TryParse(cleaned, NumberStyles.Integer, CultureInfo.InvariantCulture, out result);
    }

    private static bool TryParseDeposit(string? input, out decimal result)
    {
        result = 0;
        if (string.IsNullOrWhiteSpace(input)) return false;

        var cleaned = input.Replace(".", string.Empty).Replace(",", string.Empty).Replace(" ", string.Empty).Trim();
        return decimal.TryParse(cleaned, NumberStyles.Integer, CultureInfo.InvariantCulture, out result);
    }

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
