using System.ComponentModel;
using System.Globalization;
using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Core.Localization;
using RoomToRentRadar.Core.Models.Authentication;
using RoomToRentRadar.Infrastructure.Services;
using RoomToRentRadar.Models.Deposits;
using RoomToRentRadar.Models.RoomDetails;
using RoomToRentRadar.Services.Chat;
using RoomToRentRadar.Services.Deposits;
using RoomToRentRadar.Services.RoomDetails;
using RoomToRentRadar.Services.RoomGallery;
using RoomToRentRadar.Services.RoomListings;
using RoomToRentRadar.Services.Viewings;
using RoomToRentRadar.Shared.Services;
using RoomToRentRadar.ViewModels.Deposits;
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
    private CancellationTokenSource? _houseRulesHistoryCts;
    private CancellationTokenSource? _houseRulesSaveCts;
    private readonly RoomComparisonSelection? _comparisonSelection;
    private CancellationTokenSource? _reportCts;
    private CancellationTokenSource? _viewingRequestCts;
    private readonly IViewingAppointmentService? _viewingAppointmentService;
    private readonly IConversationService? _conversationService;
    private readonly IDepositAttemptStore? _depositAttemptStore;
    private Guid? _activeDepositTransactionId;
    private bool _hasActiveDepositAttempt;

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
    private (bool IsAuthenticated, long SessionEpoch, Guid? UserId)? _loadedRoomSession;
    private bool _isPageActive;
    private bool _pendingSessionReload;

    [ObservableProperty]
    public partial string Title { get; set; } = "Room details";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanToggleFavorite))]
    [NotifyPropertyChangedFor(nameof(CanReportListing))]
    [NotifyPropertyChangedFor(nameof(CanAddToComparison))]
    [NotifyPropertyChangedFor(nameof(CanStartDeposit))]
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
    [NotifyPropertyChangedFor(nameof(IsRoomInComparison))]
    [NotifyPropertyChangedFor(nameof(BookButtonText))]
    [NotifyPropertyChangedFor(nameof(RoomPriceDisplay))]
    [NotifyPropertyChangedFor(nameof(AdditionalDetailsDisplay))]
    [NotifyPropertyChangedFor(nameof(DisplayAddress))]
    [NotifyPropertyChangedFor(nameof(AvailabilityItems))]
    [NotifyPropertyChangedFor(nameof(HasAvailabilityDetails))]
    [NotifyPropertyChangedFor(nameof(FeeItems))]
    [NotifyPropertyChangedFor(nameof(HasFeeDetails))]
    [NotifyPropertyChangedFor(nameof(FacilityItems))]
    [NotifyPropertyChangedFor(nameof(HasFacilityDetails))]
    [NotifyPropertyChangedFor(nameof(ExtendedRuleItems))]
    [NotifyPropertyChangedFor(nameof(HasExtendedRuleDetails))]
    [NotifyPropertyChangedFor(nameof(LandlordTypeDisplay))]
    [NotifyPropertyChangedFor(nameof(HasLandlordType))]
    [NotifyPropertyChangedFor(nameof(LandlordZaloDisplay))]
    [NotifyPropertyChangedFor(nameof(HasLandlordZalo))]
    [NotifyPropertyChangedFor(nameof(HasLandlordContact))]
    [NotifyPropertyChangedFor(nameof(CanCallLandlord))]
    [NotifyPropertyChangedFor(nameof(RequiresSignInForContact))]
    [NotifyPropertyChangedFor(nameof(ShowCallLandlordButton))]
    [NotifyPropertyChangedFor(nameof(DisplayPhoneNumber))]
    [NotifyPropertyChangedFor(nameof(RoomDepositDisplay))]
    [NotifyPropertyChangedFor(nameof(RoomBedroomsDisplay))]
    [NotifyPropertyChangedFor(nameof(RoomBathroomsDisplay))]
    [NotifyPropertyChangedFor(nameof(RoomUpdatedDisplay))]
    [NotifyPropertyChangedFor(nameof(RoomRatingDisplay))]
    [NotifyPropertyChangedFor(nameof(RoomTotalDisplay))]
    [NotifyPropertyChangedFor(nameof(LandlordNameDisplay))]
    [NotifyPropertyChangedFor(nameof(ShowDepositAction))]
    [NotifyPropertyChangedFor(nameof(ShowInspectionChecklistAction))]
    [NotifyPropertyChangedFor(nameof(CanStartDeposit))]
    [NotifyPropertyChangedFor(nameof(DepositActionButtonText))]
    public partial RoomDetailModel? Room { get; set; }

    private string? _comparisonMessageKey;

    public string? ComparisonMessage => _comparisonMessageKey is { } key
        ? LocalizationResourceManager.Instance[key]
        : null;

    public bool HasComparison => _comparisonSelection is not null;
    public bool CanAddToComparison => HasComparison && !IsBusy && Room is not null;
    public bool IsRoomInComparison => Room is { Id: { } roomId } &&
        _comparisonSelection?.GetRooms().Any(item => item.Id == roomId.Trim()) == true;
    public string ComparisonCount => $"{_comparisonSelection?.GetRooms().Count ?? 0}/{RoomComparisonSelection.MaximumRooms}";

    public string ViewComparisonText => string.Format(
        LocalizationResourceManager.Instance.CurrentCulture,
        LocalizationResourceManager.Instance["Comparison_View"],
        _comparisonSelection?.GetRooms().Count ?? 0,
        RoomComparisonSelection.MaximumRooms);

    partial void OnRoomChanged(RoomDetailModel? value)
    {
        SetComparisonMessage(null);
        OnPropertyChanged(nameof(CanMessageLandlord));
    }

    private void SetComparisonMessage(string? key) =>
        SetProperty(ref _comparisonMessageKey, key, nameof(ComparisonMessage));

    public void RefreshComparison()
    {
        SetComparisonMessage(null);
        NotifyComparisonSelectionChanged();
    }

    [RelayCommand]
    private void AddToComparison()
    {
        if (!CanAddToComparison || Room is not { } room || _comparisonSelection is null)
        {
            return;
        }

        SetComparisonMessage(_comparisonSelection.Add(room) switch
        {
            AddRoomToComparisonResult.Added => "Comparison_Added",
            AddRoomToComparisonResult.AlreadySelected => "Comparison_Duplicate",
            AddRoomToComparisonResult.LimitReached => "Comparison_LimitReached",
            _ => "Comparison_UnavailableRoom"
        });
        NotifyComparisonSelectionChanged();
    }

    private void NotifyComparisonSelectionChanged()
    {
        OnPropertyChanged(nameof(IsRoomInComparison));
        OnPropertyChanged(nameof(ComparisonCount));
        OnPropertyChanged(nameof(ViewComparisonText));
    }

    [RelayCommand]
    private Task OpenComparisonAsync() => NavigateAsync(AppRoutes.RoomComparison);

    [RelayCommand]
    private Task OpenRentalConfirmationAsync() =>
        !IsBusy && Room is { } room && !string.IsNullOrWhiteSpace(room.Id)
            ? NavigateAsync($"{AppRoutes.RentalConfirmationForm}?roomId={Uri.EscapeDataString(room.Id)}")
            : Task.CompletedTask;

    public bool ShowInspectionChecklistAction => HasRoom && _sessionService.IsAuthenticated &&
        string.Equals(_sessionService.CurrentUser?.Role, UserRoleConstants.Student, StringComparison.OrdinalIgnoreCase);

    [RelayCommand]
    private Task OpenInspectionChecklistAsync() => ShowInspectionChecklistAction && !IsBusy && Room is { } room
        ? NavigateAsync($"{AppRoutes.InspectionChecklist}?roomId={Uri.EscapeDataString(room.Id)}" +
            $"&title={Uri.EscapeDataString(room.Title ?? string.Empty)}&address={Uri.EscapeDataString(DisplayAddress ?? string.Empty)}")
        : Task.CompletedTask;

    public bool ShowDepositAction =>
        HasRoom &&
        (!_sessionService.IsAuthenticated ||
         string.Equals(_sessionService.CurrentUser?.Role, UserRoleConstants.Student, StringComparison.OrdinalIgnoreCase));

    public bool HasActiveDepositAttempt => _hasActiveDepositAttempt;

    public bool CanStartDeposit =>
        HasRoom &&
        !IsBusy &&
        ShowDepositAction &&
        (HasActiveDepositAttempt ||
         (IsAvailable &&
          (Room?.AvailableRoomCount is null or > 0) &&
          Room?.Deposit is decimal deposit &&
          deposit >= DepositCheckoutSummary.MinSandboxDepositVnd &&
          deposit <= DepositCheckoutSummary.MaxSandboxDepositVnd &&
          decimal.Truncate(deposit) == deposit));

    public string DepositActionButtonText =>
        LocalizationResourceManager.Instance[HasActiveDepositAttempt
            ? "Deposit_RoomDetail_ResumeAction"
            : "Deposit_RoomDetail_PayAction"];

    [RelayCommand]
    private Task OpenDepositCheckoutAsync()
    {
        if (!CanStartDeposit || Room is not { } room || string.IsNullOrWhiteSpace(room.Id))
        {
            return Task.CompletedTask;
        }

        if (_sessionService.IsAuthenticated &&
            string.Equals(_sessionService.CurrentUser?.Role, UserRoleConstants.Student, StringComparison.OrdinalIgnoreCase) &&
            _activeDepositTransactionId is { } activeTxId &&
            activeTxId != Guid.Empty)
        {
            return NavigateAsync(
                $"{AppRoutes.DepositPaymentResult}?{DepositNavigationKeys.TransactionIdQueryKey}={activeTxId:D}&{DepositNavigationKeys.TriggerReconcileParameter}=true");
        }

        return NavigateAsync(
            $"{AppRoutes.DepositCheckout}?{DepositNavigationKeys.RoomIdQueryKey}={Uri.EscapeDataString(room.Id)}");
    }

    public async Task RefreshActiveDepositStatusAsync()
    {
        var roomId = Room?.Id;
        var user = _sessionService.CurrentUser;
        var sessionEpoch = _sessionService.SessionEpoch;

        if (_depositAttemptStore is null ||
            string.IsNullOrWhiteSpace(roomId) ||
            !_sessionService.IsAuthenticated ||
            user is null ||
            !string.Equals(user.Role, UserRoleConstants.Student, StringComparison.OrdinalIgnoreCase))
        {
            SetActiveDepositAttemptState(hasActiveAttempt: false, transactionId: null);
            return;
        }

        try
        {
            var attempt = await _depositAttemptStore.GetActiveAttemptForRoomAsync(user.Id, roomId);
            if (_sessionService.SessionEpoch != sessionEpoch ||
                _sessionService.CurrentUser?.Id != user.Id ||
                !string.Equals(Room?.Id, roomId, StringComparison.Ordinal))
            {
                return;
            }

            SetActiveDepositAttemptState(
                hasActiveAttempt: attempt is { IsActive: true },
                transactionId: attempt is { IsActive: true, HasTransactionId: true, AwaitingAmountReconfirmation: false }
                    ? attempt.TransactionId
                    : null);
        }
        catch
        {
            SetActiveDepositAttemptState(hasActiveAttempt: false, transactionId: null);
        }
    }

    private void SetActiveDepositAttemptState(bool hasActiveAttempt, Guid? transactionId)
    {
        var changed = _hasActiveDepositAttempt != hasActiveAttempt || _activeDepositTransactionId != transactionId;
        _hasActiveDepositAttempt = hasActiveAttempt;
        _activeDepositTransactionId = transactionId;
        if (changed)
        {
            OnPropertyChanged(nameof(HasActiveDepositAttempt));
            OnPropertyChanged(nameof(CanStartDeposit));
            OnPropertyChanged(nameof(DepositActionButtonText));
        }
    }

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

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditCurfewTimeVisible))]
    public partial int EditAccessHoursIndex { get; set; }

    [ObservableProperty]
    public partial string EditCurfewTimeText { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditVisitorConditionsVisible))]
    public partial int EditVisitorPolicyIndex { get; set; }

    [ObservableProperty]
    public partial string EditVisitorConditions { get; set; } = string.Empty;

    [ObservableProperty]
    public partial int EditAllowsPetsIndex { get; set; }

    [ObservableProperty]
    public partial int EditAllowsCookingIndex { get; set; }

    [ObservableProperty]
    public partial int EditLivesWithLandlordIndex { get; set; }

    [ObservableProperty]
    public partial int EditTenantGenderIndex { get; set; }

    [ObservableProperty]
    public partial int EditMinimumLeaseIndex { get; set; }

    [ObservableProperty]
    public partial int EditPaymentCycleIndex { get; set; }

    [ObservableProperty]
    public partial int EditHasRentalContractIndex { get; set; }

    public bool IsEditCurfewTimeVisible => EditAccessHoursIndex == 2;
    public bool IsEditVisitorConditionsVisible => EditVisitorPolicyIndex == 3;

    private bool _isPopulatingHouseRulesEdit;

    private static bool IsDefaultGuestPolicyText(string? value) =>
        string.IsNullOrWhiteSpace(value) ||
        string.Equals(value.Trim(), "Visitors allowed", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(value.Trim(), "No visitors allowed", StringComparison.OrdinalIgnoreCase);

    private static bool IsDefaultCookingRulesText(string? value) =>
        string.IsNullOrWhiteSpace(value) ||
        string.Equals(value.Trim(), "Cooking allowed", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(value.Trim(), "No cooking", StringComparison.OrdinalIgnoreCase);

    partial void OnEditVisitorPolicyIndexChanged(int value)
    {
        if (_isPopulatingHouseRulesEdit || !IsDefaultGuestPolicyText(EditGuestPolicy))
        {
            return;
        }

        EditGuestPolicy = value switch
        {
            1 => "Visitors allowed",
            2 => "No visitors allowed",
            _ => EditGuestPolicy
        };
    }

    partial void OnEditAllowsCookingIndexChanged(int value)
    {
        if (_isPopulatingHouseRulesEdit || !IsDefaultCookingRulesText(EditCookingRules))
        {
            return;
        }

        EditCookingRules = value switch
        {
            1 => "Cooking allowed",
            2 => "No cooking",
            _ => EditCookingRules
        };
    }

    public IReadOnlyList<string> AccessHoursPickerOptions { get; } = ["Not specified", "Unrestricted (24/7)", "Curfew"];
    public IReadOnlyList<string> VisitorPolicyPickerOptions { get; } = ["Not specified", "Allowed", "Not allowed", "Conditional"];
    public IReadOnlyList<string> YesNoPickerOptions { get; } = ["Not specified", "Yes", "No"];
    public IReadOnlyList<string> TenantGenderPickerOptions { get; } = ["Not specified", "Any", "Male", "Female"];
    public IReadOnlyList<string> MinimumLeasePickerOptions { get; } = ["Not specified", "No minimum", "3 months", "6 months", "12 months"];
    public IReadOnlyList<string> PaymentCyclePickerOptions { get; } = ["Not specified", "1 month", "3 months", "6 months"];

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
    public string AdditionalDetailsTitle => LocalizationResourceManager.Instance.IsVietnamese ? "Thông tin thuê bổ sung" : "Additional rental information";
    public string AdditionalDetailsDisplay => Room?.AdditionalDetails ?? string.Empty;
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

    public string DisplayAddress => !IsAvailable
        ? LocalizationResourceManager.Instance["Room_AddressHidden"]
        : Room?.FormattedFullAddress ?? string.Empty;

    public IReadOnlyList<RoomDetailFieldItem> AvailabilityItems => Room?.AvailabilityItems ?? [];
    public bool HasAvailabilityDetails => Room?.HasAvailabilityDetails == true;
    public IReadOnlyList<RoomDetailFieldItem> FeeItems => Room?.FeeItems ?? [];
    public bool HasFeeDetails => Room?.HasFeeDetails == true;
    public IReadOnlyList<RoomDetailFieldItem> FacilityItems => Room?.FacilityItems ?? [];
    public bool HasFacilityDetails => Room?.HasFacilityDetails == true;
    public IReadOnlyList<RoomDetailFieldItem> ExtendedRuleItems => Room?.ExtendedRuleItems ?? [];
    public bool HasExtendedRuleDetails => Room?.HasExtendedRuleDetails == true;

    public string LandlordTypeDisplay => IsAvailable ? (Room?.LandlordTypeDisplay ?? string.Empty) : string.Empty;
    public bool HasLandlordType => !string.IsNullOrWhiteSpace(LandlordTypeDisplay);
    public bool CanSeeLandlordContact => _sessionService.IsAuthenticated && _sessionService.CurrentUser?.IsVerified == true;
    public bool ShowContactVerificationHint => IsAvailable && _sessionService.IsAuthenticated && !CanSeeLandlordContact;
    public bool HasLandlordZalo => IsAvailable && CanSeeLandlordContact && !string.IsNullOrWhiteSpace(Room?.ContactInformation?.ContactZalo);
    public string LandlordZaloDisplay => HasLandlordZalo
        ? string.Format(LocalizationResourceManager.Instance["Room_ContactZaloFormat"], Room!.ContactInformation!.ContactZalo)
        : string.Empty;

    private static bool IsMaskedPhone(string? phone) =>
        string.IsNullOrWhiteSpace(phone) || phone.TrimStart().StartsWith("***", StringComparison.Ordinal);

    private string? EffectiveLandlordPhone
    {
        get
        {
            if (!IsAvailable || !CanSeeLandlordContact || Room is null)
            {
                return null;
            }

            if (!IsMaskedPhone(Room.LandlordPhone))
            {
                return Room.LandlordPhone!.Trim();
            }

            if (!IsMaskedPhone(Room.ContactInformation?.ContactPhone))
            {
                return Room.ContactInformation!.ContactPhone!.Trim();
            }

            return null;
        }
    }

    public bool HasLandlordContact => !string.IsNullOrWhiteSpace(EffectiveLandlordPhone);
    public bool CanCallLandlord => IsAvailable && HasLandlordContact;
    public bool CanMessageLandlord => IsAvailable && CanSeeLandlordContact && _conversationService is not null &&
        string.Equals(_sessionService.CurrentUser?.Role, UserRoleConstants.Student, StringComparison.OrdinalIgnoreCase);
    public bool RequiresSignInForContact => IsAvailable && !_sessionService.IsAuthenticated;
    public bool ShowCallLandlordButton => IsAvailable && CanSeeLandlordContact;
    public string DisplayPhoneNumber
    {
        get
        {
            if (!IsAvailable)
            {
                return LocalizationResourceManager.Instance["G4_RoomStatus_15"];
            }

            if (!_sessionService.IsAuthenticated)
            {
                return LocalizationResourceManager.Instance["Room_ContactSignInRequired"];
            }

            return EffectiveLandlordPhone ?? LocalizationResourceManager.Instance["G4_RoomStatus_15"];
        }
    }
    public string LandlordNameDisplay => string.IsNullOrWhiteSpace(Room?.LandlordName) || Room.LandlordName == "Landlord information unavailable"
        ? LocalizationResourceManager.Instance["Room_LandlordUnavailable"] : Room.LandlordName;

    // House Rules & Versioning (US11)
    public bool HasStructuredHouseRules => HouseRules is not null && !HouseRules.IsLegacyFallback;
    public bool ShowStructuredPolicies => HouseRules?.HasStructuredDetails == true && !HasExtendedRuleDetails;
    public bool ShowLegacyHouseRulesFallback =>
        !HasStructuredHouseRules && (Room?.HouseRules.Count ?? 0) > 0;
    public bool ShowEmptyHouseRulesState => !HasStructuredHouseRules && !ShowLegacyHouseRulesFallback && !ShowStructuredPolicies && !HasExtendedRuleDetails;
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
        RoomComparisonSelection? comparisonSelection = null,
        IViewingAppointmentService? viewingAppointmentService = null,
        IConversationService? conversationService = null,
        IDepositAttemptStore? depositAttemptStore = null)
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
        _comparisonSelection = comparisonSelection;
        _viewingAppointmentService = viewingAppointmentService;
        _conversationService = conversationService;
        _depositAttemptStore = depositAttemptStore;
        _travel = new RoomTravelViewModel(() => Room, _errorHandler, travelTimeService);
        _travel.PropertyChanging += (_, args) => OnPropertyChanging(args.PropertyName);
        _travel.PropertyChanged += (_, args) => OnPropertyChanged(args.PropertyName);
        Gallery = galleryViewModel ?? new RoomGalleryViewModel(
            _navigationService,
            roomGalleryService);

        SubscribeToChanges(sessionService);
    }

    private void SubscribeToChanges(IAuthenticationSessionService sessionService)
    {
        var weakViewModel = new WeakReference<RoomDetailViewModel>(this);

        EventHandler<AuthUser?>? currentUserChangedHandler = null;
        currentUserChangedHandler = (_, _) =>
        {
            if (weakViewModel.TryGetTarget(out var viewModel))
            {
                viewModel.OnSessionChanged();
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
                    viewModel.OnPropertyChanged(nameof(DestinationCoordinates));
                    viewModel.OnPropertyChanged(nameof(ListingStatusTitle));
                    viewModel.OnPropertyChanged(nameof(ListingStatusMessage));
                    viewModel.OnPropertyChanged(nameof(DisplayPhoneNumber));
                    viewModel.OnPropertyChanged(nameof(DisplayAddress));
                    viewModel.OnPropertyChanged(nameof(AvailabilityItems));
                    viewModel.OnPropertyChanged(nameof(HasAvailabilityDetails));
                    viewModel.OnPropertyChanged(nameof(FeeItems));
                    viewModel.OnPropertyChanged(nameof(HasFeeDetails));
                    viewModel.OnPropertyChanged(nameof(FacilityItems));
                    viewModel.OnPropertyChanged(nameof(HasFacilityDetails));
                    viewModel.OnPropertyChanged(nameof(ExtendedRuleItems));
                    viewModel.OnPropertyChanged(nameof(HasExtendedRuleDetails));
                    viewModel.OnPropertyChanged(nameof(LandlordTypeDisplay));
                    viewModel.OnPropertyChanged(nameof(HasLandlordType));
                    viewModel.OnPropertyChanged(nameof(LandlordZaloDisplay));
                    viewModel.OnPropertyChanged(nameof(HasLandlordZalo));
                    viewModel.OnPropertyChanged(nameof(BookButtonText));
                    viewModel.OnPropertyChanged(nameof(RoomPriceDisplay));
                    viewModel.OnPropertyChanged(nameof(AdditionalDetailsTitle));
                    viewModel.OnPropertyChanged(nameof(AdditionalDetailsDisplay));
                    viewModel.OnPropertyChanged(nameof(RoomDepositDisplay));
                    viewModel.OnPropertyChanged(nameof(RoomBedroomsDisplay));
                    viewModel.OnPropertyChanged(nameof(RoomBathroomsDisplay));
                    viewModel.OnPropertyChanged(nameof(RoomUpdatedDisplay));
                    viewModel.OnPropertyChanged(nameof(RoomRatingDisplay));
                    viewModel.OnPropertyChanged(nameof(RoomTotalDisplay));
                    viewModel.OnPropertyChanged(nameof(LandlordNameDisplay));
                    viewModel.OnPropertyChanged(nameof(ViewComparisonText));
                    viewModel.OnPropertyChanged(nameof(ComparisonMessage));
                    viewModel.OnPropertyChanged(nameof(DepositActionButtonText));
                }
            }
            else
            {
                LocalizationResourceManager.Instance.PropertyChanged -= localizationHandler;
            }
        };
        LocalizationResourceManager.Instance.PropertyChanged += localizationHandler;
    }

    private void OnSessionChanged()
    {
#if ANDROID || IOS || MACCATALYST || WINDOWS
        if (!MainThread.IsMainThread)
        {
            MainThread.BeginInvokeOnMainThread(OnSessionChanged);
            return;
        }
#endif
        if (!_sessionService.IsAuthenticated && Room is { } loadedRoom)
        {
            loadedRoom.LandlordPhone = null;
            if (loadedRoom.ContactInformation is { } contact)
            {
                contact.ContactPhone = null;
                contact.ContactZalo = null;
            }
        }

        OnPropertyChanged(nameof(CanEditHouseRules));
        OnPropertyChanged(nameof(CanSeeLandlordContact));
        OnPropertyChanged(nameof(ShowContactVerificationHint));
        OnPropertyChanged(nameof(CanMessageLandlord));
        OnPropertyChanged(nameof(CanToggleFavorite));
        OnPropertyChanged(nameof(HasLandlordContact));
        OnPropertyChanged(nameof(CanCallLandlord));
        OnPropertyChanged(nameof(RequiresSignInForContact));
        OnPropertyChanged(nameof(ShowCallLandlordButton));
        OnPropertyChanged(nameof(DisplayPhoneNumber));
        OnPropertyChanged(nameof(HasLandlordZalo));
        OnPropertyChanged(nameof(LandlordZaloDisplay));
        OnPropertyChanged(nameof(LandlordTypeDisplay));
        OnPropertyChanged(nameof(HasLandlordType));
        OnPropertyChanged(nameof(ShowDepositAction));
        OnPropertyChanged(nameof(ShowInspectionChecklistAction));
        OnPropertyChanged(nameof(CanStartDeposit));
        OnPropertyChanged(nameof(DepositActionButtonText));
        _ = RefreshActiveDepositStatusAsync();
        RefreshComparison();

        if (!string.IsNullOrWhiteSpace(RoomId) && Room is not null && HasSessionChangedSinceLoad())
        {
            if (_sessionService.IsAuthenticated)
            {
                _pendingSessionReload = true;
                if (_isPageActive && !IsBusy)
                {
                    _ = RefreshForSessionChangeIfNeededAsync();
                }
            }
        }
    }

    public void SetPageActive(bool isActive) => _isPageActive = isActive;

    public async Task RefreshForSessionChangeIfNeededAsync()
    {
        if (string.IsNullOrWhiteSpace(RoomId) || IsBusy)
        {
            return;
        }

        if (!_pendingSessionReload && !HasSessionChangedSinceLoad())
        {
            return;
        }

        _pendingSessionReload = false;
        await LoadRoomDetailsAsync();
    }

    private (bool IsAuthenticated, long SessionEpoch, Guid? UserId) CaptureSessionStamp() =>
        (_sessionService.IsAuthenticated, _sessionService.SessionEpoch, _sessionService.CurrentUser?.Id);

    private bool HasSessionChangedSinceLoad() =>
        _loadedRoomSession is { } loaded && loaded != CaptureSessionStamp();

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
        CancelPendingHouseRulesOperations();
        ResetHouseRulesUiState();
        Interlocked.Exchange(ref _reportCts, null)?.Cancel();
        IsReportSubmitting = false;
        HasSubmittedReport = false;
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
            HouseRules = null;
            HouseRulesHistory = [];
            Gallery.Reset();
            ResetViewingRequestUiState();
            IsNotFound = false;
            HasLoadError = false;
            StatusMessage = string.Empty;
            SimilarRooms = [];
            NotifyStatusPropertiesChanged();

            RoomDetailModel? room = null;
            (bool IsAuthenticated, long SessionEpoch, Guid? UserId) requestSession = default;
            var sessionStale = false;

            for (var attempt = 0; attempt < 2; attempt++)
            {
                requestSession = CaptureSessionStamp();
                try
                {
                    room = await _roomDetailService.GetRoomDetailAsync(roomId, token);
                }
                catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
                {
                    room = null;
                }
                catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.Unauthorized && !_sessionService.IsAuthenticated)
                {
                    // An expired token whose refresh failed and cleared the session may cause a 401 on the first call;
                    // retry once as an anonymous guest so room details remain viewable with contact info masked.
                    requestSession = CaptureSessionStamp();
                    try
                    {
                        room = await _roomDetailService.GetRoomDetailAsync(roomId, token);
                    }
                    catch (HttpRequestException retryEx) when (retryEx.StatusCode == HttpStatusCode.NotFound)
                    {
                        room = null;
                    }
                }

                if (token.IsCancellationRequested || !ReferenceEquals(_loadCts, currentCts))
                {
                    return;
                }

                sessionStale = CaptureSessionStamp() != requestSession;
                if (!sessionStale)
                {
                    break;
                }

                // Session changed while the request was in flight; discard stale response and re-fetch for the current session.
                room = null;
            }

            if (sessionStale)
            {
                _loadedRoomSession = null;
                _pendingSessionReload = true;
                return;
            }

            if (room is null)
            {
                Room = null;
                _loadedRoomSession = null;
                SimilarRooms = [];
                IsNotFound = true;
                HasLoadError = false;
                StatusMessage = LocalizationResourceManager.Instance["G4_RoomStatus_9"];
                NotifyStatusPropertiesChanged();
                return;
            }

            Room = room;
            _loadedRoomSession = requestSession;
            _pendingSessionReload = false;
            Title = room.Title;
            IsFavorite = false;
            FavoriteErrorMessage = string.Empty;
            HasSubmittedReport = false;
            SetActiveDepositAttemptState(hasActiveAttempt: false, transactionId: null);
            await RefreshActiveDepositStatusAsync();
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
                SyncRoomRentalRulesFromHouseRules(room, room.StructuredHouseRules);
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
                    SyncRoomRentalRulesFromHouseRules(room, loadedHouseRules);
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
            var shouldTriggerPendingReload = false;
            if (ReferenceEquals(_loadCts, currentCts))
            {
                IsBusy = false;
                _loadCts = null;
                shouldTriggerPendingReload = _pendingSessionReload && _isPageActive;
            }

            currentCts.Dispose();

            if (shouldTriggerPendingReload)
            {
                _ = RefreshForSessionChangeIfNeededAsync();
            }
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

    [ObservableProperty]
    public partial bool IsRequestViewingVisible { get; set; }

    [ObservableProperty]
    public partial DateTime ViewingDate { get; set; } = DateTime.Today.AddDays(1);

    [ObservableProperty]
    public partial TimeSpan ViewingTime { get; set; } = new(14, 0, 0);

    [ObservableProperty]
    public partial string ViewingNote { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRequestViewingError))]
    public partial string RequestViewingError { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSubmitViewingRequest))]
    public partial bool IsRequestViewingSubmitting { get; set; }

    public DateTime MinViewingDate => DateTime.Today;
    public bool HasRequestViewingError => !string.IsNullOrWhiteSpace(RequestViewingError);
    public bool CanSubmitViewingRequest => !IsRequestViewingSubmitting;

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

        if (_viewingAppointmentService is null)
        {
            await DisplayAlertAsync(
                LocalizationResourceManager.Instance["RoomDialog_0"],
                LocalizationResourceManager.Instance["RoomDialog_1"],
                LocalizationResourceManager.Instance["RoomDialog_2"],
                null);
            return;
        }

        var role = _sessionService.CurrentUser?.Role;
        if (!string.Equals(role, "STUDENT", StringComparison.OrdinalIgnoreCase))
        {
            await DisplayAlertAsync(
                "Viewing Request",
                "Only signed-in student (tenant) accounts can request a room viewing.",
                "OK",
                null);
            return;
        }

        ViewingDate = DateTime.Today.AddDays(1);
        ViewingTime = new TimeSpan(14, 0, 0);
        ViewingNote = string.Empty;
        RequestViewingError = string.Empty;
        IsRequestViewingSubmitting = false;
        IsRequestViewingVisible = true;
    }

    [RelayCommand]
    private void CloseRequestViewing()
    {
        if (IsRequestViewingSubmitting)
        {
            return;
        }

        IsRequestViewingVisible = false;
        RequestViewingError = string.Empty;
    }

    [RelayCommand]
    public async Task SubmitViewingRequestAsync()
    {
        if (_viewingAppointmentService is null || Room is not { } room || IsRequestViewingSubmitting)
        {
            return;
        }

        var localDateTime = ViewingDate.Date + ViewingTime;
        var scheduledStart = new DateTimeOffset(localDateTime, TimeZoneInfo.Local.GetUtcOffset(localDateTime));
        if (scheduledStart.ToUniversalTime() <= DateTimeOffset.UtcNow)
        {
            RequestViewingError = "Please select a future date and time.";
            return;
        }

        var currentCts = new CancellationTokenSource();
        Interlocked.Exchange(ref _viewingRequestCts, currentCts)?.Cancel();

        var roomId = room.Id;
        IsRequestViewingSubmitting = true;
        RequestViewingError = string.Empty;

        try
        {
            var result = await _viewingAppointmentService.RequestViewingAsync(
                roomId,
                scheduledStart.ToUniversalTime(),
                ViewingNote,
                currentCts.Token);

            if (!ReferenceEquals(_viewingRequestCts, currentCts) || !IsSameRoomContext(room, roomId))
            {
                return;
            }

            if (!result.IsSuccess || result.Appointment is null)
            {
                RequestViewingError = result.ErrorMessage ?? "Unable to submit viewing request.";
                return;
            }

            IsRequestViewingVisible = false;
            ViewingNote = string.Empty;
            var openList = await DisplayAlertAsync(
                "Viewing Requested",
                $"Your viewing request is now {result.Appointment.StatusDisplayText} for {result.Appointment.LocalDateText} ({result.Appointment.LocalTimeRangeText}).",
                "View My Viewings",
                "OK");
            if (openList)
            {
                await NavigateAsync($"//{AppRoutes.ViewingAppointments}");
            }
        }
        catch (OperationCanceledException) when (currentCts.IsCancellationRequested)
        {
            // Superseded by room switch or close.
        }
        catch (Exception ex)
        {
            if (ReferenceEquals(_viewingRequestCts, currentCts) && IsSameRoomContext(room, roomId))
            {
                _errorHandler.HandleError(ex);
                RequestViewingError = "Unable to submit viewing request right now.";
            }
        }
        finally
        {
            if (ReferenceEquals(_viewingRequestCts, currentCts))
            {
                _viewingRequestCts = null;
                IsRequestViewingSubmitting = false;
            }
            else if (_viewingRequestCts is null)
            {
                IsRequestViewingSubmitting = false;
            }

            currentCts.Dispose();
        }
    }

    [RelayCommand]
    private async Task StartConversationAsync()
    {
        if (!CanMessageLandlord || Room is not { } room || _conversationService is null)
        {
            return;
        }

        var roomId = RoomId;
        var sessionEpoch = _sessionService.SessionEpoch;
        var userId = _sessionService.CurrentUser?.Id;
        var result = await _conversationService.CreateOrGetConversationAsync(room.Id);
        if (sessionEpoch != _sessionService.SessionEpoch || userId != _sessionService.CurrentUser?.Id ||
            !CanSeeLandlordContact || !IsSameRoomContext(room, roomId))
        {
            return;
        }

        if (!result.IsSuccess || result.Data is null)
        {
            await ShowFeedbackAsync("Messages", result.ErrorMessage ?? "Unable to start a conversation.");
            return;
        }

        await _navigationService.GoToAsync($"{AppRoutes.Conversation}?id={Uri.EscapeDataString(result.Data.Id)}");
    }

    private void ResetViewingRequestUiState()
    {
        Interlocked.Exchange(ref _viewingRequestCts, null)?.Cancel();
        IsRequestViewingVisible = false;
        IsRequestViewingSubmitting = false;
        RequestViewingError = string.Empty;
        ViewingNote = string.Empty;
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
        var phoneNumber = EffectiveLandlordPhone;
        if (CanCallLandlord && !string.IsNullOrWhiteSpace(phoneNumber) && PhoneDialer.Default.IsSupported)
        {
            PhoneDialer.Default.Open(phoneNumber);
        }
    }

    [RelayCommand]
    public async Task SignInToViewContactAsync()
    {
        if (!RequiresSignInForContact)
        {
            return;
        }

        var targetRoomId = !string.IsNullOrWhiteSpace(Room?.Id) ? Room.Id : RoomId;
        var loginRoute = !string.IsNullOrWhiteSpace(targetRoomId)
            ? RouteGuardService.BuildLoginRedirectRoute($"{AppRoutes.RoomDetail}?id={Uri.EscapeDataString(targetRoomId)}")
            : $"//{AppRoutes.Login}";

        await NavigateAsync(loginRoute);
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    public async Task ReportListingAsync()
    {
        if (Room is not { } room || IsBusy || IsReportSubmitting || HasSubmittedReport)
        {
            return;
        }

        var roomId = RoomId;
        if (!_sessionService.IsAuthenticated)
        {
            var signIn = await DisplayAlertAsync(
                LocalizationResourceManager.Instance["RoomDialog_3"],
                LocalizationResourceManager.Instance["RoomDialog_4"],
                LocalizationResourceManager.Instance["RoomDialog_5"],
                LocalizationResourceManager.Instance["RoomDialog_6"]);
            if (signIn && IsSameRoomContext(room, roomId))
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
            if (IsSameRoomContext(room, roomId))
            {
                _errorHandler.HandleError(ex);
            }
            return;
        }

        if (dialogResult is null || _listingReportService is null || !IsSameRoomContext(room, roomId))
        {
            return;
        }

        var currentCts = new CancellationTokenSource();
        Interlocked.Exchange(ref _reportCts, currentCts)?.Cancel();

        IsReportSubmitting = true;
        try
        {
            var result = await _listingReportService.SubmitReportAsync(
                room.Id,
                dialogResult.Reason,
                dialogResult.Note,
                currentCts.Token);

            if (currentCts.IsCancellationRequested ||
                !ReferenceEquals(_reportCts, currentCts) ||
                !IsSameRoomContext(room, roomId))
            {
                return;
            }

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
        catch (OperationCanceledException) when (currentCts.IsCancellationRequested)
        {
            // Superseded by room navigation or a newer report request.
        }
        catch (Exception ex)
        {
            if (ReferenceEquals(_reportCts, currentCts) && IsSameRoomContext(room, roomId))
            {
                _errorHandler.HandleError(ex);
                await ShowFeedbackAsync(
                    LocalizationResourceManager.Instance["RoomDialog_9"],
                    LocalizationResourceManager.Instance["RoomDialog_10"]);
            }
        }
        finally
        {
            if (ReferenceEquals(_reportCts, currentCts))
            {
                _reportCts = null;
                IsReportSubmitting = false;
            }

            currentCts.Dispose();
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
            PopulateStructuredEditFieldsFromHouseRules(HouseRules);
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
            if (HouseRules is not null && HouseRules.HasStructuredDetails)
            {
                PopulateStructuredEditFieldsFromHouseRules(HouseRules);
            }
            else if (Room?.RentalRules is { } legacyRentalRules)
            {
                PopulateStructuredEditFieldsFromRentalRules(legacyRentalRules);
            }
            else
            {
                ResetStructuredEditFields();
            }
        }

        EditChangeNote = string.Empty;
        IsEditHouseRulesVisible = true;
    }

    [RelayCommand]
    public void CloseEditHouseRules()
    {
        if (IsSavingHouseRules)
        {
            return;
        }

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

        if (EditQuietHours.Trim().Length > 200)
        {
            HouseRulesEditError = "Quiet hours must not exceed 200 characters.";
            OnPropertyChanged(nameof(HasHouseRulesEditError));
            return;
        }

        if (EditGuestPolicy.Trim().Length > 300 ||
            EditCookingRules.Trim().Length > 300 ||
            EditParkingRules.Trim().Length > 300)
        {
            HouseRulesEditError = "Guest policy, cooking rules, and parking rules must not exceed 300 characters each.";
            OnPropertyChanged(nameof(HasHouseRulesEditError));
            return;
        }

        if (!string.IsNullOrWhiteSpace(EditChangeNote) && EditChangeNote.Trim().Length > 250)
        {
            HouseRulesEditError = "Change note must not exceed 250 characters.";
            OnPropertyChanged(nameof(HasHouseRulesEditError));
            return;
        }

        var additional = EditAdditionalRulesText
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();
        if (additional.Count > 10)
        {
            HouseRulesEditError = "A maximum of 10 additional rules is allowed.";
            OnPropertyChanged(nameof(HasHouseRulesEditError));
            return;
        }

        if (additional.Any(r => r.Length > 200))
        {
            HouseRulesEditError = "Each additional rule must not exceed 200 characters.";
            OnPropertyChanged(nameof(HasHouseRulesEditError));
            return;
        }

        var accessHoursType = EditAccessHoursIndex switch
        {
            1 => HouseRulesAccessHoursType.Unrestricted,
            2 => HouseRulesAccessHoursType.Curfew,
            _ => (HouseRulesAccessHoursType?)null
        };

        string? normalizedCurfewTime = null;
        if (accessHoursType == HouseRulesAccessHoursType.Curfew)
        {
            if (string.IsNullOrWhiteSpace(EditCurfewTimeText) ||
                !TimeOnly.TryParseExact(
                    EditCurfewTimeText.Trim(),
                    ["HH:mm", "H:mm"],
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out var parsedCurfew))
            {
                HouseRulesEditError = "Please enter a valid curfew time in HH:mm format (e.g., 23:00).";
                OnPropertyChanged(nameof(HasHouseRulesEditError));
                return;
            }

            normalizedCurfewTime = parsedCurfew.ToString("HH:mm", CultureInfo.InvariantCulture);
        }

        var visitorPolicy = EditVisitorPolicyIndex switch
        {
            1 => HouseRulesVisitorPolicy.Allowed,
            2 => HouseRulesVisitorPolicy.NotAllowed,
            3 => HouseRulesVisitorPolicy.Conditional,
            _ => (HouseRulesVisitorPolicy?)null
        };

        string? visitorConditions = null;
        if (visitorPolicy == HouseRulesVisitorPolicy.Conditional)
        {
            if (string.IsNullOrWhiteSpace(EditVisitorConditions))
            {
                HouseRulesEditError = "Visitor conditions are required when visitor policy is Conditional.";
                OnPropertyChanged(nameof(HasHouseRulesEditError));
                return;
            }

            visitorConditions = EditVisitorConditions.Trim();
            if (visitorConditions.Length > 500)
            {
                HouseRulesEditError = "Visitor conditions must not exceed 500 characters.";
                OnPropertyChanged(nameof(HasHouseRulesEditError));
                return;
            }
        }

        if (HasClearedExistingStructuredField())
        {
            HouseRulesEditError = "Previously configured structured policies cannot be cleared back to 'Not specified'.";
            OnPropertyChanged(nameof(HasHouseRulesEditError));
            return;
        }

        var allowsCooking = IndexToNullableBool(EditAllowsCookingIndex);

        var roomId = RoomId;
        var currentCts = new CancellationTokenSource();
        Interlocked.Exchange(ref _houseRulesSaveCts, currentCts)?.Cancel();

        IsSavingHouseRules = true;
        HouseRulesEditError = string.Empty;
        OnPropertyChanged(nameof(HasHouseRulesEditError));

        try
        {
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
                ExpectedVersion: expectedVersion,
                AccessHoursType: accessHoursType,
                CurfewTime: normalizedCurfewTime,
                LivesWithLandlord: IndexToNullableBool(EditLivesWithLandlordIndex),
                AllowsPets: IndexToNullableBool(EditAllowsPetsIndex),
                AllowsCooking: allowsCooking,
                VisitorPolicy: visitorPolicy,
                VisitorConditions: visitorConditions,
                TenantGenderPreference: EditTenantGenderIndex switch
                {
                    1 => HouseRulesTenantGenderPreference.Any,
                    2 => HouseRulesTenantGenderPreference.Male,
                    3 => HouseRulesTenantGenderPreference.Female,
                    _ => null
                },
                MinimumLeaseMonths: EditMinimumLeaseIndex switch
                {
                    1 => 0,
                    2 => 3,
                    3 => 6,
                    4 => 12,
                    _ => null
                },
                PaymentCycleMonths: EditPaymentCycleIndex switch
                {
                    1 => 1,
                    2 => 3,
                    3 => 6,
                    _ => null
                },
                HasRentalContract: IndexToNullableBool(EditHasRentalContractIndex));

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
            SyncRoomRentalRulesFromHouseRules(room, updated, forceOverwrite: true);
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

    private void PopulateStructuredEditFieldsFromHouseRules(RoomHouseRulesModel rules)
    {
        _isPopulatingHouseRulesEdit = true;
        try
        {
            EditAccessHoursIndex = rules.AccessHoursType switch
            {
                HouseRulesAccessHoursType.Unrestricted => 1,
                HouseRulesAccessHoursType.Curfew => 2,
                _ => 0
            };
            EditCurfewTimeText = HouseRulesFormattingHelper.NormalizeCurfewTime(rules.CurfewTime);
            EditVisitorPolicyIndex = rules.VisitorPolicy switch
            {
                HouseRulesVisitorPolicy.Allowed => 1,
                HouseRulesVisitorPolicy.NotAllowed => 2,
                HouseRulesVisitorPolicy.Conditional => 3,
                _ => 0
            };
            EditVisitorConditions = rules.VisitorConditions ?? string.Empty;
            EditAllowsPetsIndex = NullableBoolToIndex(rules.AllowsPets);
            EditAllowsCookingIndex = NullableBoolToIndex(rules.AllowsCooking);
            EditLivesWithLandlordIndex = NullableBoolToIndex(rules.LivesWithLandlord);
            EditTenantGenderIndex = rules.TenantGenderPreference switch
            {
                HouseRulesTenantGenderPreference.Any => 1,
                HouseRulesTenantGenderPreference.Male => 2,
                HouseRulesTenantGenderPreference.Female => 3,
                _ => 0
            };
            EditMinimumLeaseIndex = rules.MinimumLeaseMonths switch
            {
                0 => 1,
                3 => 2,
                6 => 3,
                12 => 4,
                _ => 0
            };
            EditPaymentCycleIndex = rules.PaymentCycleMonths switch
            {
                1 => 1,
                3 => 2,
                6 => 3,
                _ => 0
            };
            EditHasRentalContractIndex = NullableBoolToIndex(rules.HasRentalContract);
        }
        finally
        {
            _isPopulatingHouseRulesEdit = false;
        }
    }

    private void ResetStructuredEditFields()
    {
        _isPopulatingHouseRulesEdit = true;
        try
        {
            EditAccessHoursIndex = 0;
            EditCurfewTimeText = string.Empty;
            EditVisitorPolicyIndex = 0;
            EditVisitorConditions = string.Empty;
            EditAllowsPetsIndex = 0;
            EditAllowsCookingIndex = 0;
            EditLivesWithLandlordIndex = 0;
            EditTenantGenderIndex = 0;
            EditMinimumLeaseIndex = 0;
            EditPaymentCycleIndex = 0;
            EditHasRentalContractIndex = 0;
        }
        finally
        {
            _isPopulatingHouseRulesEdit = false;
        }
    }

    private void PopulateStructuredEditFieldsFromRentalRules(RentalRulesApiDto rules)
    {
        var model = new RoomHouseRulesModel
        {
            AccessHoursType = Enum.TryParse<HouseRulesAccessHoursType>(rules.AccessHoursType, ignoreCase: true, out var access) && Enum.IsDefined(access)
                ? access
                : null,
            CurfewTime = rules.CurfewTime,
            LivesWithLandlord = rules.LivesWithLandlord,
            AllowsPets = rules.AllowsPets,
            AllowsCooking = rules.AllowsCooking,
            VisitorPolicy = Enum.TryParse<HouseRulesVisitorPolicy>(rules.VisitorPolicy, ignoreCase: true, out var visitor) && Enum.IsDefined(visitor)
                ? visitor
                : null,
            VisitorConditions = rules.VisitorConditions,
            TenantGenderPreference = Enum.TryParse<HouseRulesTenantGenderPreference>(rules.TenantGenderPreference, ignoreCase: true, out var gender) && Enum.IsDefined(gender)
                ? gender
                : null,
            MinimumLeaseMonths = rules.MinimumLeaseMonths,
            PaymentCycleMonths = rules.PaymentCycleMonths,
            HasRentalContract = rules.HasRentalContract
        };
        PopulateStructuredEditFieldsFromHouseRules(model);
    }

    private void SyncRoomRentalRulesFromHouseRules(
        RoomDetailModel room,
        RoomHouseRulesModel? houseRules,
        bool forceOverwrite = false)
    {
        if (houseRules is null || houseRules.IsLegacyFallback || !houseRules.HasStructuredDetails)
        {
            return;
        }

        // Only gate on timestamps during load; a just-committed Save response is always authoritative.
        if (!forceOverwrite && room.LastUpdated is { } roomUpdated && houseRules.UpdatedAtUtc is { } rulesUpdated)
        {
            var utcDateTime = roomUpdated.Kind switch
            {
                DateTimeKind.Utc => roomUpdated,
                DateTimeKind.Local => roomUpdated.ToUniversalTime(),
                _ => DateTime.SpecifyKind(roomUpdated, DateTimeKind.Utc)
            };
            var roomUpdatedUtc = new DateTimeOffset(utcDateTime, TimeSpan.Zero);
            if (roomUpdatedUtc > rulesUpdated)
            {
                return;
            }
        }

        room.RentalRules = houseRules.ToRentalRulesApiDto(room.RentalRules);
        OnPropertyChanged(nameof(ExtendedRuleItems));
        OnPropertyChanged(nameof(HasExtendedRuleDetails));
    }

    private bool HasClearedExistingStructuredField()
    {
        var rules = HouseRules;
        if (rules is not null && rules.HasStructuredDetails)
        {
            var isPresetMinimumLease = rules.MinimumLeaseMonths is 0 or 3 or 6 or 12;
            var isPresetPaymentCycle = rules.PaymentCycleMonths is 1 or 3 or 6;

            return (rules.AccessHoursType.HasValue && EditAccessHoursIndex == 0) ||
                   (rules.VisitorPolicy.HasValue && EditVisitorPolicyIndex == 0) ||
                   (rules.AllowsPets.HasValue && EditAllowsPetsIndex == 0) ||
                   (rules.AllowsCooking.HasValue && EditAllowsCookingIndex == 0) ||
                   (rules.LivesWithLandlord.HasValue && EditLivesWithLandlordIndex == 0) ||
                   (rules.TenantGenderPreference.HasValue && EditTenantGenderIndex == 0) ||
                   (isPresetMinimumLease && EditMinimumLeaseIndex == 0) ||
                   (isPresetPaymentCycle && EditPaymentCycleIndex == 0) ||
                   (rules.HasRentalContract.HasValue && EditHasRentalContractIndex == 0);
        }

        if (Room?.RentalRules is { } legacyRules)
        {
            var isPresetMinimumLease = legacyRules.MinimumLeaseMonths is 0 or 3 or 6 or 12;
            var isPresetPaymentCycle = legacyRules.PaymentCycleMonths is 1 or 3 or 6;

            return (!string.IsNullOrWhiteSpace(legacyRules.AccessHoursType) && EditAccessHoursIndex == 0) ||
                   (!string.IsNullOrWhiteSpace(legacyRules.VisitorPolicy) && EditVisitorPolicyIndex == 0) ||
                   (legacyRules.AllowsPets.HasValue && EditAllowsPetsIndex == 0) ||
                   (legacyRules.AllowsCooking.HasValue && EditAllowsCookingIndex == 0) ||
                   (legacyRules.LivesWithLandlord.HasValue && EditLivesWithLandlordIndex == 0) ||
                   (!string.IsNullOrWhiteSpace(legacyRules.TenantGenderPreference) && EditTenantGenderIndex == 0) ||
                   (isPresetMinimumLease && EditMinimumLeaseIndex == 0) ||
                   (isPresetPaymentCycle && EditPaymentCycleIndex == 0) ||
                   (legacyRules.HasRentalContract.HasValue && EditHasRentalContractIndex == 0);
        }

        return false;
    }

    private static int NullableBoolToIndex(bool? value) => value switch
    {
        true => 1,
        false => 2,
        null => 0
    };

    private static bool? IndexToNullableBool(int index) => index switch
    {
        1 => true,
        2 => false,
        _ => null
    };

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
        OnPropertyChanged(nameof(ShowContactVerificationHint));
        OnPropertyChanged(nameof(ShowSimilarRooms));
        OnPropertyChanged(nameof(ListingStatusTitle));
        OnPropertyChanged(nameof(ListingStatusMessage));
        OnPropertyChanged(nameof(HasLandlordContact));
        OnPropertyChanged(nameof(CanCallLandlord));
        OnPropertyChanged(nameof(CanMessageLandlord));
        OnPropertyChanged(nameof(RequiresSignInForContact));
        OnPropertyChanged(nameof(ShowCallLandlordButton));
        OnPropertyChanged(nameof(DisplayPhoneNumber));
        OnPropertyChanged(nameof(DisplayAddress));
        OnPropertyChanged(nameof(AvailabilityItems));
        OnPropertyChanged(nameof(HasAvailabilityDetails));
        OnPropertyChanged(nameof(FeeItems));
        OnPropertyChanged(nameof(HasFeeDetails));
        OnPropertyChanged(nameof(FacilityItems));
        OnPropertyChanged(nameof(HasFacilityDetails));
        OnPropertyChanged(nameof(ExtendedRuleItems));
        OnPropertyChanged(nameof(HasExtendedRuleDetails));
        OnPropertyChanged(nameof(LandlordTypeDisplay));
        OnPropertyChanged(nameof(HasLandlordType));
        OnPropertyChanged(nameof(LandlordZaloDisplay));
        OnPropertyChanged(nameof(HasLandlordZalo));
        OnPropertyChanged(nameof(HasStructuredHouseRules));
        OnPropertyChanged(nameof(ShowStructuredPolicies));
        OnPropertyChanged(nameof(ShowLegacyHouseRulesFallback));
        OnPropertyChanged(nameof(ShowEmptyHouseRulesState));
        OnPropertyChanged(nameof(HouseRulesVersionText));
        OnPropertyChanged(nameof(HouseRulesSubtitleText));
        OnPropertyChanged(nameof(CanViewHouseRulesHistory));
        OnPropertyChanged(nameof(CanEditHouseRules));
        OnPropertyChanged(nameof(HasHouseRulesHistory));
        OnPropertyChanged(nameof(HasHouseRulesEditError));
        OnPropertyChanged(nameof(ShowDepositAction));
        OnPropertyChanged(nameof(ShowInspectionChecklistAction));
        OnPropertyChanged(nameof(HasActiveDepositAttempt));
        OnPropertyChanged(nameof(CanStartDeposit));
        OnPropertyChanged(nameof(DepositActionButtonText));
    }
}
