using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Models.MapSearch;
using RoomToRentRadar.Models.RoomListings;
using RoomToRentRadar.Services.RoomListings;

namespace RoomToRentRadar.ViewModels.RoomListings;

/// <summary>
/// Immutable semantic snapshot of extended listing fields used for deep dirty tracking
/// and presence-aware Update mapping without reference-equality bugs.
/// </summary>
public sealed record ListingExtendedSnapshot(
    int? AvailableRoomCount,
    int? MaxOccupants,
    DateOnly? AvailableFrom,
    string? ProvinceCode,
    string? WardCode,
    string? StreetAddress,
    string? ElectricityBillingType,
    decimal? ElectricityAmount,
    string? WaterBillingType,
    decimal? WaterAmount,
    string? GarbageBillingType,
    decimal? GarbageAmount,
    string? InternetBillingType,
    decimal? InternetAmount,
    string? ParkingBillingType,
    decimal? ParkingAmount,
    IReadOnlyList<AdditionalFeeDto> OtherFees,
    string? ContactName,
    string? ContactPhone,
    string? ContactZalo,
    string? LandlordType,
    IReadOnlyList<string> Amenities,
    string? WashingMachineType,
    string? BathroomType,
    string? KitchenType,
    string? ParkingType,
    string? AccessHoursType,
    string? CurfewTime,
    bool? LivesWithLandlord,
    bool? AllowsPets,
    bool? AllowsCooking,
    string? VisitorPolicy,
    string? VisitorConditions,
    string? TenantGenderPreference,
    int? MinimumLeaseMonths,
    int? PaymentCycleMonths,
    bool? HasRentalContract,
    GeoCoordinate? SavedLocation);

/// <summary>
/// Shared observable state for extended listing fields (availability, fees, administrative address,
/// geocoding, contact info, 20 amenity chips, 4 tri-state facilities, and rental rules) reused by
/// both CreateListingViewModel and EditListingViewModel.
/// </summary>
public sealed partial class ListingExtendedFormState : ObservableObject, IDisposable
{
    public static readonly IReadOnlyList<SelectableOption> LandlordTypeOptions =
    [
        new("Owner", "Owner"),
        new("Broker", "Broker")
    ];

    public static readonly IReadOnlyList<SelectableOption> FacilityAccessOptions =
    [
        new("None", "None"),
        new("Shared", "Shared"),
        new("Private", "Private")
    ];

    public static readonly IReadOnlyList<SelectableOption> AccessHoursOptions =
    [
        new("Unrestricted", "24/7 Unrestricted"),
        new("Curfew", "Curfew")
    ];

    public static readonly IReadOnlyList<SelectableOption> VisitorPolicyOptions =
    [
        new("Allowed", "Allowed"),
        new("NotAllowed", "Not Allowed"),
        new("Conditional", "Conditional")
    ];

    public static readonly IReadOnlyList<SelectableOption> TenantGenderOptions =
    [
        new("Any", "Any"),
        new("Male", "Male Only"),
        new("Female", "Female Only")
    ];

    public static readonly IReadOnlyList<SelectableOption> MinimumLeaseOptions =
    [
        new(string.Empty, "Not specified"),
        new("0", "No minimum (0 months)"),
        new("3", "3 months"),
        new("6", "6 months"),
        new("12", "12 months")
    ];

    public static readonly IReadOnlyList<SelectableOption> PaymentCycleOptions =
    [
        new(string.Empty, "Not specified"),
        new("1", "Monthly (1 month)"),
        new("3", "Quarterly (3 months)"),
        new("6", "Semi-annual (6 months)")
    ];

    private readonly IAdministrativeDivisionService _divisionService;
    private readonly IAddressGeocodingService _geocodingService;
    private readonly List<AdministrativeWardModel> _allWardsForProvince = [];
    private readonly List<string> _preservedLegacyUnknownAmenities = [];

    private CancellationTokenSource? _wardLoadCts;
    private CancellationTokenSource? _geocodeCts;
    private long _wardLoadVersion;
    private long _geocodeVersion;
    private long _manualLocationVersion;
    private string? _lastProvinceCode;
    private string? _lastGeocodedFingerprint;
    private bool _isHydrating;
    private bool _isDisposed;

    public ListingExtendedFormState(
        IAdministrativeDivisionService? divisionService = null,
        IAddressGeocodingService? geocodingService = null)
    {
        _divisionService = divisionService ?? new VietnamAdministrativeDivisionService();
        _geocodingService = geocodingService ?? new MauiAddressGeocodingService();

        ElectricityFee = new UtilityFeeDraftItem(UtilityFeeKind.Electricity, "Electricity", ListingFeeBillingOptions.PerKwhOption);
        WaterFee = new UtilityFeeDraftItem(UtilityFeeKind.Water, "Water", ListingFeeBillingOptions.PerCubicMeterOption);
        GarbageFee = new UtilityFeeDraftItem(UtilityFeeKind.Garbage, "Garbage", ListingFeeBillingOptions.PerPersonPerMonthOption);
        InternetFee = new UtilityFeeDraftItem(UtilityFeeKind.Internet, "Internet", ListingFeeBillingOptions.PerPersonPerMonthOption);
        ParkingFee = new UtilityFeeDraftItem(UtilityFeeKind.Parking, "Parking", ListingFeeBillingOptions.PerVehiclePerMonthOption);

        AllAmenities = ListingAmenityCatalog.All
            .Select(def => new AmenityChipItem(def.Code, def.Label, def.Group))
            .ToList();
        FurnitureAmenities = AllAmenities.Where(a => a.Group == ListingAmenityCatalog.FurnitureGroup).ToList();
        LivingAmenities = AllAmenities.Where(a => a.Group == ListingAmenityCatalog.LivingGroup).ToList();
        SecurityAmenities = AllAmenities.Where(a => a.Group == ListingAmenityCatalog.SecurityGroup).ToList();

        SelectedMinimumLeaseOption = MinimumLeaseOptions[0];
        SelectedPaymentCycleOption = PaymentCycleOptions[0];
    }

    public event Action<string>? ComposedAddressChanged;
    public event Action<GeoCoordinate>? AutoLocationResolved;
    public event Action? CoordinatesInvalidated;

    /// <summary>
    /// Debounce duration for automatic address geocoding. Configurable for deterministic tests.
    /// </summary>
    public TimeSpan GeocodeDebounceDelay { get; set; } = TimeSpan.FromMilliseconds(500);

    public bool IsEditMode { get; private set; }
    public bool HasUserModifiedAmenities { get; private set; }
    public bool HasUserModifiedOtherFees { get; private set; }
    public bool HasUserModifiedAvailableFrom { get; private set; }
    public IReadOnlyList<string> PreservedLegacyUnknownAmenities => _preservedLegacyUnknownAmenities;
    public ListingExtendedSnapshot? OriginalSnapshot { get; private set; }

    public string? LegacyProvinceCode { get; private set; }
    public string? LegacyWardCode { get; private set; }

    // --- 0. 4-Step Wizard Navigation ---
    public const int TotalSteps = 4;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StepProgressText))]
    [NotifyPropertyChangedFor(nameof(CanGoPrevious))]
    [NotifyPropertyChangedFor(nameof(IsLastStep))]
    [NotifyPropertyChangedFor(nameof(IsNotLastStep))]
    [NotifyPropertyChangedFor(nameof(IsStep1Visible))]
    [NotifyPropertyChangedFor(nameof(IsStep2Visible))]
    [NotifyPropertyChangedFor(nameof(IsStep3Visible))]
    [NotifyPropertyChangedFor(nameof(IsStep4Visible))]
    [NotifyPropertyChangedFor(nameof(IsStep1Completed))]
    [NotifyPropertyChangedFor(nameof(IsStep2Completed))]
    [NotifyPropertyChangedFor(nameof(IsStep3Completed))]
    [NotifyPropertyChangedFor(nameof(IsStep1ActiveOrDone))]
    [NotifyPropertyChangedFor(nameof(IsStep2ActiveOrDone))]
    [NotifyPropertyChangedFor(nameof(IsStep3ActiveOrDone))]
    [NotifyPropertyChangedFor(nameof(IsStep4ActiveOrDone))]
    public partial int CurrentStep { get; set; } = 1;

    public string StepProgressText => $"Step {CurrentStep}/{TotalSteps}";
    public bool CanGoPrevious => CurrentStep > 1;
    public bool IsLastStep => CurrentStep >= TotalSteps;
    public bool IsNotLastStep => CurrentStep < TotalSteps;

    public bool IsStep1Visible => CurrentStep == 1;
    public bool IsStep2Visible => CurrentStep == 2;
    public bool IsStep3Visible => CurrentStep == 3;
    public bool IsStep4Visible => CurrentStep == 4;

    public bool IsStep1Completed => CurrentStep > 1;
    public bool IsStep2Completed => CurrentStep > 2;
    public bool IsStep3Completed => CurrentStep > 3;

    public bool IsStep1ActiveOrDone => CurrentStep >= 1;
    public bool IsStep2ActiveOrDone => CurrentStep >= 2;
    public bool IsStep3ActiveOrDone => CurrentStep >= 3;
    public bool IsStep4ActiveOrDone => CurrentStep >= 4;

    [RelayCommand]
    public void NextStep()
    {
        if (CurrentStep < TotalSteps)
        {
            CurrentStep++;
        }
    }

    [RelayCommand]
    public void PreviousStep()
    {
        if (CurrentStep > 1)
        {
            CurrentStep--;
        }
    }

    [RelayCommand]
    public void GoToStep(string? stepText)
    {
        if (int.TryParse(stepText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var step) &&
            step >= 1 && step <= TotalSteps)
        {
            CurrentStep = step;
        }
    }

    public void SelectAvailableFromDate(DateTime date)
    {
        AvailableFromDate = date.Date;
        HasAvailableFrom = true;
        HasUserModifiedAvailableFrom = true;
    }

    /// <summary>
    /// Finds the earliest step (1..4) containing any extended validation error and returns its message.
    /// </summary>
    public (int? Step, string? FirstError) GetEarliestExtendedValidationError()
    {
        // Step 1: Availability
        if (!string.IsNullOrWhiteSpace(AvailableRoomCountError)) return (1, AvailableRoomCountError);
        if (!string.IsNullOrWhiteSpace(MaxOccupantsError)) return (1, MaxOccupantsError);
        if (!string.IsNullOrWhiteSpace(AvailableFromError)) return (1, AvailableFromError);

        // Step 2: Utility fees, Other fees, Province/Ward/Street & Geocode
        if (!string.IsNullOrWhiteSpace(ElectricityFee.ErrorMessage)) return (2, ElectricityFee.ErrorMessage);
        if (!string.IsNullOrWhiteSpace(WaterFee.ErrorMessage)) return (2, WaterFee.ErrorMessage);
        if (!string.IsNullOrWhiteSpace(GarbageFee.ErrorMessage)) return (2, GarbageFee.ErrorMessage);
        if (!string.IsNullOrWhiteSpace(InternetFee.ErrorMessage)) return (2, InternetFee.ErrorMessage);
        if (!string.IsNullOrWhiteSpace(ParkingFee.ErrorMessage)) return (2, ParkingFee.ErrorMessage);
        if (!string.IsNullOrWhiteSpace(OtherFeesError)) return (2, OtherFeesError);
        foreach (var fee in OtherFees)
        {
            if (!string.IsNullOrWhiteSpace(fee.ErrorMessage)) return (2, fee.ErrorMessage);
        }

        if (!string.IsNullOrWhiteSpace(ProvinceError)) return (2, ProvinceError);
        if (!string.IsNullOrWhiteSpace(WardError)) return (2, WardError);
        if (!string.IsNullOrWhiteSpace(StreetAddressError)) return (2, StreetAddressError);
        if (!string.IsNullOrWhiteSpace(GeocodingErrorMessage) && HasStaleCoordinates) return (2, GeocodingErrorMessage);

        // Step 3: Facilities
        if (!string.IsNullOrWhiteSpace(WashingMachineError)) return (3, WashingMachineError);
        if (!string.IsNullOrWhiteSpace(BathroomError)) return (3, BathroomError);
        if (!string.IsNullOrWhiteSpace(KitchenError)) return (3, KitchenError);
        if (!string.IsNullOrWhiteSpace(ParkingError)) return (3, ParkingError);

        // Step 4: Contact & Rental Rules
        if (!string.IsNullOrWhiteSpace(ContactNameError)) return (4, ContactNameError);
        if (!string.IsNullOrWhiteSpace(ContactPhoneError)) return (4, ContactPhoneError);
        if (!string.IsNullOrWhiteSpace(ContactZaloError)) return (4, ContactZaloError);
        if (!string.IsNullOrWhiteSpace(LandlordTypeError)) return (4, LandlordTypeError);
        if (!string.IsNullOrWhiteSpace(AccessHoursError)) return (4, AccessHoursError);
        if (!string.IsNullOrWhiteSpace(CurfewTimeError)) return (4, CurfewTimeError);
        if (!string.IsNullOrWhiteSpace(LivesWithLandlordError)) return (4, LivesWithLandlordError);
        if (!string.IsNullOrWhiteSpace(AllowsPetsError)) return (4, AllowsPetsError);
        if (!string.IsNullOrWhiteSpace(AllowsCookingError)) return (4, AllowsCookingError);
        if (!string.IsNullOrWhiteSpace(HasRentalContractError)) return (4, HasRentalContractError);
        if (!string.IsNullOrWhiteSpace(VisitorPolicyError)) return (4, VisitorPolicyError);
        if (!string.IsNullOrWhiteSpace(VisitorConditionsError)) return (4, VisitorConditionsError);
        if (!string.IsNullOrWhiteSpace(TenantGenderError)) return (4, TenantGenderError);
        if (!string.IsNullOrWhiteSpace(MinimumLeaseError)) return (4, MinimumLeaseError);
        if (!string.IsNullOrWhiteSpace(PaymentCycleError)) return (4, PaymentCycleError);

        return (null, null);
    }

    // --- 1. Availability ---
    [ObservableProperty]
    public partial string AvailableRoomCountText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? AvailableRoomCountError { get; set; }

    [ObservableProperty]
    public partial string MaxOccupantsText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? MaxOccupantsError { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AvailableFromDisplayText))]
    public partial bool HasAvailableFrom { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AvailableFromDisplayText))]
    public partial DateTime AvailableFromDate { get; set; } = DateTime.Today;

    public string AvailableFromDisplayText => HasAvailableFrom
        ? AvailableFromDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
        : "Not specified";

    partial void OnHasAvailableFromChanged(bool value)
    {
        if (!_isHydrating)
        {
            HasUserModifiedAvailableFrom = true;
        }
    }

    partial void OnAvailableFromDateChanged(DateTime value)
    {
        if (!_isHydrating && HasAvailableFrom)
        {
            HasUserModifiedAvailableFrom = true;
        }
    }

    [RelayCommand]
    public void SetAvailableFromToday()
    {
        AvailableFromDate = DateTime.Today;
        HasAvailableFrom = true;
        HasUserModifiedAvailableFrom = true;
    }

    [RelayCommand]
    public void ClearAvailableFrom()
    {
        HasAvailableFrom = false;
        HasUserModifiedAvailableFrom = true;
    }

    // --- 2. Utility Fees & Other Fees ---
    public UtilityFeeDraftItem ElectricityFee { get; }
    public UtilityFeeDraftItem WaterFee { get; }
    public UtilityFeeDraftItem GarbageFee { get; }
    public UtilityFeeDraftItem InternetFee { get; }
    public UtilityFeeDraftItem ParkingFee { get; }

    public ObservableCollection<AdditionalFeeDraftItem> OtherFees { get; } = [];

    [ObservableProperty]
    public partial string? OtherFeesError { get; set; }

    public bool CanAddOtherFee => OtherFees.Count < ListingExtendedFormValidator.MaxOtherFeesCount;

    [RelayCommand]
    public void AddOtherFee()
    {
        if (OtherFees.Count >= ListingExtendedFormValidator.MaxOtherFeesCount)
        {
            OtherFeesError = $"A maximum of {ListingExtendedFormValidator.MaxOtherFeesCount} additional fees is allowed.";
            return;
        }

        OtherFees.Add(new AdditionalFeeDraftItem());
        HasUserModifiedOtherFees = true;
        OtherFeesError = null;
        OnPropertyChanged(nameof(CanAddOtherFee));
    }

    [RelayCommand]
    public void RemoveOtherFee(AdditionalFeeDraftItem? item)
    {
        if (item is null)
        {
            return;
        }

        if (OtherFees.Remove(item))
        {
            HasUserModifiedOtherFees = true;
            OtherFeesError = null;
            OnPropertyChanged(nameof(CanAddOtherFee));
        }
    }

    // --- 3. Administrative Address & Geocoding ---
    public ObservableCollection<AdministrativeProvinceModel> Provinces { get; } = [];
    public ObservableCollection<AdministrativeProvinceModel> FilteredProvinces { get; } = [];
    public ObservableCollection<AdministrativeWardModel> FilteredWards { get; } = [];

    [ObservableProperty]
    public partial string? AvailableFromError { get; set; }

    [ObservableProperty]
    public partial bool IsProvincePickerOpen { get; set; }

    [ObservableProperty]
    public partial bool IsWardPickerOpen { get; set; }

    [ObservableProperty]
    public partial string ProvinceSearchText { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWardSelectorEnabled))]
    public partial bool IsCatalogLoading { get; private set; }

    [ObservableProperty]
    public partial string? CatalogErrorMessage { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWardSelectorEnabled))]
    public partial bool IsWardsLoading { get; private set; }

    [ObservableProperty]
    public partial string? WardsErrorMessage { get; private set; }

    [ObservableProperty]
    public partial string? AdministrativeWarningMessage { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWardSelectorEnabled))]
    [NotifyPropertyChangedFor(nameof(HasStructuredAddressInput))]
    [NotifyPropertyChangedFor(nameof(IsStructuredAddressComplete))]
    [NotifyPropertyChangedFor(nameof(SelectedProvinceDisplayText))]
    public partial AdministrativeProvinceModel? SelectedProvince { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStructuredAddressInput))]
    [NotifyPropertyChangedFor(nameof(IsStructuredAddressComplete))]
    [NotifyPropertyChangedFor(nameof(SelectedWardDisplayText))]
    public partial AdministrativeWardModel? SelectedWard { get; set; }

    [ObservableProperty]
    public partial string WardSearchText { get; set; } = string.Empty;

    public string SelectedProvinceDisplayText => SelectedProvince?.Name ?? "Select province / city";
    public string SelectedWardDisplayText => SelectedWard?.Name ?? (SelectedProvince is null ? "Select province first" : "Select ward / commune");

    [RelayCommand]
    public void ToggleProvincePicker()
    {
        if (Provinces.Count == 0 && !IsCatalogLoading)
        {
            _ = LoadProvincesAsync();
        }

        IsProvincePickerOpen = !IsProvincePickerOpen;
        if (IsProvincePickerOpen)
        {
            IsWardPickerOpen = false;
            ApplyProvinceFilter();
        }
    }

    [RelayCommand]
    public void SelectProvince(AdministrativeProvinceModel? province)
    {
        if (province is null)
        {
            return;
        }

        SelectedProvince = province;
        IsProvincePickerOpen = false;
        ProvinceSearchText = string.Empty;
    }

    [RelayCommand]
    public void ToggleWardPicker()
    {
        if (!IsWardSelectorEnabled)
        {
            return;
        }

        IsWardPickerOpen = !IsWardPickerOpen;
        if (IsWardPickerOpen)
        {
            IsProvincePickerOpen = false;
            ApplyWardFilter();
        }
    }

    [RelayCommand]
    public void SelectWard(AdministrativeWardModel? ward)
    {
        if (ward is null)
        {
            return;
        }

        SelectedWard = ward;
        IsWardPickerOpen = false;
        WardSearchText = string.Empty;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStructuredAddressInput))]
    [NotifyPropertyChangedFor(nameof(IsStructuredAddressComplete))]
    public partial string StreetAddress { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? ProvinceError { get; set; }

    [ObservableProperty]
    public partial string? WardError { get; set; }

    [ObservableProperty]
    public partial string? StreetAddressError { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsGeocoding))]
    [NotifyPropertyChangedFor(nameof(LocationStateBadgeText))]
    public partial ListingLocationResolutionState LocationResolutionState { get; private set; } = ListingLocationResolutionState.Unknown;

    [ObservableProperty]
    public partial bool HasStaleCoordinates { get; private set; }

    [ObservableProperty]
    public partial string? GeocodingErrorMessage { get; private set; }

    public bool IsGeocoding => LocationResolutionState == ListingLocationResolutionState.Resolving;
    public bool IsWardSelectorEnabled => !IsCatalogLoading && !IsWardsLoading && SelectedProvince is not null && _allWardsForProvince.Count > 0;

    public bool HasStructuredAddressInput =>
        SelectedProvince is not null ||
        SelectedWard is not null ||
        !string.IsNullOrWhiteSpace(StreetAddress);

    public bool IsStructuredAddressComplete =>
        SelectedProvince is not null &&
        SelectedWard is not null &&
        !string.IsNullOrWhiteSpace(StreetAddress);

    public string? ComposedDisplayAddress => IsStructuredAddressComplete
        ? $"{StreetAddress.Trim()}, {SelectedWard!.Name}, {SelectedProvince!.Name}"
        : null;

    public string LocationStateBadgeText => LocationResolutionState switch
    {
        ListingLocationResolutionState.Saved => "Saved map pin",
        ListingLocationResolutionState.Resolving => "Locating address...",
        ListingLocationResolutionState.AutoLocated => "Auto-located from address (drag or tap map to adjust)",
        ListingLocationResolutionState.ManualLocated => "Manually placed pin",
        ListingLocationResolutionState.Stale => "Address changed — relocate or update map pin",
        ListingLocationResolutionState.Failed => "Could not auto-locate — place pin manually",
        _ => "No map pin selected"
    };

    public async Task LoadProvincesAsync(CancellationToken cancellationToken = default)
    {
        if (Provinces.Count > 0 && CatalogErrorMessage is null)
        {
            return;
        }

        IsCatalogLoading = true;
        CatalogErrorMessage = null;

        try
        {
            var provinces = await _divisionService.GetProvincesAsync(cancellationToken);
            if (_isDisposed)
            {
                return;
            }

            Provinces.Clear();
            foreach (var province in provinces)
            {
                Provinces.Add(province);
            }
            ApplyProvinceFilter();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            CatalogErrorMessage = "Failed to load provinces catalog. Tap Retry to try again.";
        }
        finally
        {
            IsCatalogLoading = false;
        }
    }

    [RelayCommand]
    public Task RetryLoadCatalogAsync(CancellationToken cancellationToken = default) => LoadProvincesAsync(cancellationToken);

    partial void OnSelectedProvinceChanged(AdministrativeProvinceModel? value)
    {
        ProvinceError = null;
        var newCode = value?.Code;

        if (_isHydrating)
        {
            _lastProvinceCode = newCode;
            return;
        }

        // Do not reset ward when the same province code is re-selected.
        if (string.Equals(_lastProvinceCode, newCode, StringComparison.Ordinal))
        {
            return;
        }

        _lastProvinceCode = newCode;
        LegacyProvinceCode = null;
        LegacyWardCode = null;
        AdministrativeWarningMessage = null;

        // Immediately clear ward and invalidate pending geocode/coordinates when province changes.
        SelectedWard = null;
        IsWardPickerOpen = false;
        WardSearchText = string.Empty;
        _allWardsForProvince.Clear();
        FilteredWards.Clear();
        WardsErrorMessage = null;
        OnPropertyChanged(nameof(IsWardSelectorEnabled));
        OnPropertyChanged(nameof(SelectedWardDisplayText));

        CancelPendingGeocode();
        MarkCoordinatesStaleIfPresent();

        if (value is not null)
        {
            _ = LoadWardsForProvinceAsync(value.Code);
        }
    }

    partial void OnSelectedWardChanged(AdministrativeWardModel? value)
    {
        WardError = null;
        if (_isHydrating)
        {
            return;
        }

        LegacyWardCode = null;
        OnStructuredAddressInputEdited();
    }

    partial void OnStreetAddressChanged(string value)
    {
        StreetAddressError = null;
        if (_isHydrating)
        {
            return;
        }

        OnStructuredAddressInputEdited();
    }

    partial void OnProvinceSearchTextChanged(string value)
    {
        ApplyProvinceFilter();
    }

    partial void OnWardSearchTextChanged(string value)
    {
        ApplyWardFilter();
    }

    public async Task LoadWardsForProvinceAsync(string provinceCode, string? wardCodeToRestore = null, CancellationToken cancellationToken = default)
    {
        CancelWardLoad();
        var version = Interlocked.Increment(ref _wardLoadVersion);
        _wardLoadCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var token = _wardLoadCts.Token;

        IsWardsLoading = true;
        WardsErrorMessage = null;

        try
        {
            var wards = await _divisionService.GetWardsByProvinceAsync(provinceCode, token);
            if (_isDisposed || version != _wardLoadVersion ||
                !string.Equals(SelectedProvince?.Code, provinceCode, StringComparison.Ordinal))
            {
                return;
            }

            _allWardsForProvince.Clear();
            _allWardsForProvince.AddRange(wards);
            ApplyWardFilter();

            if (!string.IsNullOrWhiteSpace(wardCodeToRestore))
            {
                var matchingWard = _allWardsForProvince.FirstOrDefault(w =>
                    string.Equals(w.Code, wardCodeToRestore.Trim(), StringComparison.Ordinal));
                if (matchingWard is not null)
                {
                    SelectedWard = matchingWard;
                }
                else
                {
                    LegacyWardCode = wardCodeToRestore.Trim();
                    AdministrativeWarningMessage =
                        $"Saved ward code '{LegacyWardCode}' is no longer in the catalog. Please re-select a ward if editing the address.";
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Ignore canceled stale ward loads.
        }
        catch (Exception)
        {
            if (!_isDisposed && version == _wardLoadVersion)
            {
                _allWardsForProvince.Clear();
                FilteredWards.Clear();
                WardsErrorMessage = "Failed to load wards for the selected province.";
                OnPropertyChanged(nameof(IsWardSelectorEnabled));
            }
        }
        finally
        {
            if (!_isDisposed && version == _wardLoadVersion)
            {
                IsWardsLoading = false;
                OnPropertyChanged(nameof(IsWardSelectorEnabled));
            }
        }
    }

    private void ApplyProvinceFilter()
    {
        var query = ProvinceSearchText?.Trim();
        FilteredProvinces.Clear();

        IEnumerable<AdministrativeProvinceModel> source = string.IsNullOrWhiteSpace(query)
            ? Provinces
            : Provinces.Where(p => MatchesSearchQuery(p.Name, query) || MatchesSearchQuery(p.Code, query));

        foreach (var province in source)
        {
            FilteredProvinces.Add(province);
        }
    }

    private void ApplyWardFilter()
    {
        var query = WardSearchText?.Trim();
        var currentSelected = SelectedWard;

        FilteredWards.Clear();
        IEnumerable<AdministrativeWardModel> source = string.IsNullOrWhiteSpace(query)
            ? _allWardsForProvince
            : _allWardsForProvince.Where(w =>
                MatchesSearchQuery(w.Name, query) ||
                MatchesSearchQuery(w.Code, query));

        foreach (var ward in source)
        {
            FilteredWards.Add(ward);
        }

        // Preserve current selection when search query is empty so bound pickers keep their selection.
        if (string.IsNullOrWhiteSpace(query) &&
            currentSelected is not null &&
            !FilteredWards.Contains(currentSelected) &&
            _allWardsForProvince.Contains(currentSelected))
        {
            FilteredWards.Insert(0, currentSelected);
        }

        OnPropertyChanged(nameof(IsWardSelectorEnabled));
    }

    internal static bool MatchesSearchQuery(string? candidate, string query)
    {
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return false;
        }

        if (candidate.Contains(query, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var normalizedCandidate = NormalizeVietnameseForSearch(candidate);
        var normalizedQuery = NormalizeVietnameseForSearch(query);
        return normalizedCandidate.Contains(normalizedQuery, StringComparison.OrdinalIgnoreCase);
    }

    private static string NormalizeVietnameseForSearch(string text)
    {
        var decomposed = text.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            builder.Append(ch switch
            {
                'đ' => 'd',
                'Đ' => 'D',
                _ => ch
            });
        }

        return builder.ToString().Normalize(NormalizationForm.FormC);
    }

    private void OnStructuredAddressInputEdited()
    {
        var composed = ComposedDisplayAddress;
        if (!string.IsNullOrWhiteSpace(composed))
        {
            ComposedAddressChanged?.Invoke(composed);
        }

        MarkCoordinatesStaleIfPresent();

        if (IsStructuredAddressComplete && StreetAddress.Trim().Length >= 3)
        {
            _ = TriggerDebouncedGeocodeAsync(composed!);
        }
        else
        {
            CancelPendingGeocode();
        }
    }

    private void MarkCoordinatesStaleIfPresent()
    {
        if (LocationResolutionState is ListingLocationResolutionState.Saved
            or ListingLocationResolutionState.AutoLocated
            or ListingLocationResolutionState.ManualLocated)
        {
            HasStaleCoordinates = true;
            LocationResolutionState = ListingLocationResolutionState.Stale;
            CoordinatesInvalidated?.Invoke();
        }
    }

    [RelayCommand]
    public async Task GeocodeAddressAsync(CancellationToken cancellationToken = default)
    {
        var query = ComposedDisplayAddress;
        if (string.IsNullOrWhiteSpace(query))
        {
            GeocodingErrorMessage = "Select a province, ward, and street address before locating on the map.";
            LocationResolutionState = ListingLocationResolutionState.Failed;
            return;
        }

        await ExecuteGeocodeAsync(query, debounce: false, cancellationToken);
    }

    public Task TriggerDebouncedGeocodeAsync(string addressQuery, CancellationToken cancellationToken = default) =>
        ExecuteGeocodeAsync(addressQuery, debounce: true, cancellationToken);

    private async Task ExecuteGeocodeAsync(string addressQuery, bool debounce, CancellationToken cancellationToken)
    {
        CancelPendingGeocode();
        var geocodeVersion = Interlocked.Increment(ref _geocodeVersion);
        var manualVersionAtStart = Volatile.Read(ref _manualLocationVersion);
        var fingerprint = addressQuery.Trim();

        _geocodeCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var token = _geocodeCts.Token;

        try
        {
            if (debounce && GeocodeDebounceDelay > TimeSpan.Zero)
            {
                await Task.Delay(GeocodeDebounceDelay, token);
            }

            if (IsStaleGeocode(geocodeVersion, manualVersionAtStart, fingerprint))
            {
                return;
            }

            GeocodingErrorMessage = null;
            LocationResolutionState = ListingLocationResolutionState.Resolving;

            var result = await _geocodingService.GeocodeAddressAsync(fingerprint, token);
            if (IsStaleGeocode(geocodeVersion, manualVersionAtStart, fingerprint))
            {
                return;
            }

            if (result.IsSuccess && result.Coordinate is { } coordinate && ListingLocation.IsValid(coordinate))
            {
                _lastGeocodedFingerprint = fingerprint;
                HasStaleCoordinates = false;
                LocationResolutionState = ListingLocationResolutionState.AutoLocated;
                GeocodingErrorMessage = null;
                AutoLocationResolved?.Invoke(coordinate);
            }
            else
            {
                LocationResolutionState = ListingLocationResolutionState.Failed;
                GeocodingErrorMessage = result.ErrorMessage ?? "Could not locate this address. Place the pin manually on the map.";
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Expected when address changes or user manually places a pin.
        }
        catch (Exception)
        {
            if (!IsStaleGeocode(geocodeVersion, manualVersionAtStart, fingerprint))
            {
                LocationResolutionState = ListingLocationResolutionState.Failed;
                GeocodingErrorMessage = "Could not locate this address right now. You can retry or place the pin manually.";
            }
        }
    }

    private bool IsStaleGeocode(long geocodeVersion, long manualVersionAtStart, string fingerprint) =>
        _isDisposed ||
        geocodeVersion != Volatile.Read(ref _geocodeVersion) ||
        manualVersionAtStart != Volatile.Read(ref _manualLocationVersion) ||
        !string.Equals(ComposedDisplayAddress?.Trim(), fingerprint, StringComparison.Ordinal);

    /// <summary>
    /// Called when the user manually taps or drags the pin on the map.
    /// Manual placement always takes precedence over any in-flight geocode request.
    /// </summary>
    public void RegisterManualLocationSelected()
    {
        Interlocked.Increment(ref _manualLocationVersion);
        CancelPendingGeocode();
        GeocodingErrorMessage = null;
        HasStaleCoordinates = false;
        LocationResolutionState = ListingLocationResolutionState.ManualLocated;
    }

    public void MarkLegacyAddressChanged()
    {
        if (!_isHydrating)
        {
            MarkCoordinatesStaleIfPresent();
        }
    }

    // --- 4. Contact Information ---
    [ObservableProperty]
    public partial string ContactName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? ContactNameError { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowUsePhoneForZaloSuggestion))]
    [NotifyPropertyChangedFor(nameof(UsePhoneForZaloSuggestionText))]
    public partial string ContactPhone { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? ContactPhoneError { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowUsePhoneForZaloSuggestion))]
    public partial string ContactZalo { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? ContactZaloError { get; set; }

    public bool ShowUsePhoneForZaloSuggestion =>
        !string.IsNullOrWhiteSpace(ContactPhone) &&
        !string.Equals(ContactZalo?.Trim(), ContactPhone.Trim(), StringComparison.Ordinal);

    public string UsePhoneForZaloSuggestionText =>
        string.IsNullOrWhiteSpace(ContactPhone)
            ? string.Empty
            : $"Use phone number ({ContactPhone.Trim()})";

    [RelayCommand]
    public void UsePhoneAsZalo()
    {
        if (!string.IsNullOrWhiteSpace(ContactPhone))
        {
            ContactZalo = ContactPhone.Trim();
            ContactZaloError = null;
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOwnerSelected))]
    [NotifyPropertyChangedFor(nameof(IsBrokerSelected))]
    public partial string? LandlordType { get; set; }

    [ObservableProperty]
    public partial string? LandlordTypeError { get; set; }

    public bool IsOwnerSelected => string.Equals(LandlordType, "Owner", StringComparison.Ordinal);
    public bool IsBrokerSelected => string.Equals(LandlordType, "Broker", StringComparison.Ordinal);

    [RelayCommand]
    public void SelectLandlordType(string? code)
    {
        LandlordType = string.IsNullOrWhiteSpace(code) ? null : code.Trim();
        LandlordTypeError = null;
    }

    // --- 5. Amenities (20 Selectable Chips) ---
    public IReadOnlyList<AmenityChipItem> AllAmenities { get; }
    public IReadOnlyList<AmenityChipItem> FurnitureAmenities { get; }
    public IReadOnlyList<AmenityChipItem> LivingAmenities { get; }
    public IReadOnlyList<AmenityChipItem> SecurityAmenities { get; }

    public int SelectedAmenitiesCount => AllAmenities.Count(a => a.IsSelected);

    [RelayCommand]
    public void ToggleAmenity(AmenityChipItem? chip)
    {
        if (chip is null)
        {
            return;
        }

        chip.IsSelected = !chip.IsSelected;
        HasUserModifiedAmenities = true;
        OnPropertyChanged(nameof(SelectedAmenitiesCount));
    }

    public IReadOnlyList<string> GetSelectedAmenityCodes() =>
        AllAmenities.Where(a => a.IsSelected).Select(a => a.Code).ToList();

    // --- 6. Tri-State Facilities ---
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWashingNone))]
    [NotifyPropertyChangedFor(nameof(IsWashingShared))]
    [NotifyPropertyChangedFor(nameof(IsWashingPrivate))]
    public partial string? WashingMachineType { get; set; }

    public bool IsWashingNone => WashingMachineType == "None";
    public bool IsWashingShared => WashingMachineType == "Shared";
    public bool IsWashingPrivate => WashingMachineType == "Private";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBathroomNone))]
    [NotifyPropertyChangedFor(nameof(IsBathroomShared))]
    [NotifyPropertyChangedFor(nameof(IsBathroomPrivate))]
    public partial string? BathroomType { get; set; }

    public bool IsBathroomNone => BathroomType == "None";
    public bool IsBathroomShared => BathroomType == "Shared";
    public bool IsBathroomPrivate => BathroomType == "Private";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsKitchenNone))]
    [NotifyPropertyChangedFor(nameof(IsKitchenShared))]
    [NotifyPropertyChangedFor(nameof(IsKitchenPrivate))]
    public partial string? KitchenType { get; set; }

    public bool IsKitchenNone => KitchenType == "None";
    public bool IsKitchenShared => KitchenType == "Shared";
    public bool IsKitchenPrivate => KitchenType == "Private";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsParkingNone))]
    [NotifyPropertyChangedFor(nameof(IsParkingShared))]
    [NotifyPropertyChangedFor(nameof(IsParkingPrivate))]
    public partial string? ParkingType { get; set; }

    public bool IsParkingNone => ParkingType == "None";
    public bool IsParkingShared => ParkingType == "Shared";
    public bool IsParkingPrivate => ParkingType == "Private";

    [ObservableProperty]
    public partial string? WashingMachineError { get; set; }

    [ObservableProperty]
    public partial string? BathroomError { get; set; }

    [ObservableProperty]
    public partial string? KitchenError { get; set; }

    [ObservableProperty]
    public partial string? ParkingError { get; set; }

    partial void OnWashingMachineTypeChanged(string? value) => WashingMachineError = null;
    partial void OnBathroomTypeChanged(string? value) => BathroomError = null;
    partial void OnKitchenTypeChanged(string? value) => KitchenError = null;
    partial void OnParkingTypeChanged(string? value) => ParkingError = null;

    [RelayCommand]
    public void SelectWashingMachine(string? code) => WashingMachineType = NormalizeFacility(code);

    [RelayCommand]
    public void SelectBathroom(string? code) => BathroomType = NormalizeFacility(code);

    [RelayCommand]
    public void SelectKitchen(string? code) => KitchenType = NormalizeFacility(code);

    [RelayCommand]
    public void SelectParking(string? code) => ParkingType = NormalizeFacility(code);

    private static string? NormalizeFacility(string? code) =>
        code is "None" or "Shared" or "Private" ? code : null;

    // --- 7. Rental Rules ---
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsUnrestrictedAccess))]
    [NotifyPropertyChangedFor(nameof(IsCurfewAccess))]
    public partial string? AccessHoursType { get; set; }

    public bool IsUnrestrictedAccess => AccessHoursType == "Unrestricted";
    public bool IsCurfewAccess => AccessHoursType == "Curfew";

    [ObservableProperty]
    public partial TimeSpan CurfewTimeValue { get; set; } = new(23, 0, 0);

    [ObservableProperty]
    public partial bool HasCurfewTime { get; set; }

    [ObservableProperty]
    public partial string? AccessHoursError { get; set; }

    [ObservableProperty]
    public partial string? CurfewTimeError { get; set; }

    partial void OnAccessHoursTypeChanged(string? value)
    {
        AccessHoursError = null;
        CurfewTimeError = null;
        if (value == "Curfew")
        {
            if (!_isHydrating && !HasCurfewTime)
            {
                HasCurfewTime = true;
            }
        }
        else
        {
            // Clear stale curfew time when switching to Unrestricted or null.
            HasCurfewTime = false;
        }
    }

    [RelayCommand]
    public void SelectAccessHours(string? code)
    {
        AccessHoursType = code is "Unrestricted" or "Curfew" ? code : null;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLivesWithLandlordYes))]
    [NotifyPropertyChangedFor(nameof(IsLivesWithLandlordNo))]
    public partial bool? LivesWithLandlord { get; set; }

    [ObservableProperty]
    public partial string? LivesWithLandlordError { get; set; }

    partial void OnLivesWithLandlordChanged(bool? value) => LivesWithLandlordError = null;

    public bool IsLivesWithLandlordYes => LivesWithLandlord == true;
    public bool IsLivesWithLandlordNo => LivesWithLandlord == false;

    [RelayCommand]
    public void SelectLivesWithLandlord(string? value) => LivesWithLandlord = ParseNullableBool(value);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAllowsPetsYes))]
    [NotifyPropertyChangedFor(nameof(IsAllowsPetsNo))]
    public partial bool? AllowsPets { get; set; }

    [ObservableProperty]
    public partial string? AllowsPetsError { get; set; }

    partial void OnAllowsPetsChanged(bool? value) => AllowsPetsError = null;

    public bool IsAllowsPetsYes => AllowsPets == true;
    public bool IsAllowsPetsNo => AllowsPets == false;

    [RelayCommand]
    public void SelectAllowsPets(string? value) => AllowsPets = ParseNullableBool(value);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAllowsCookingYes))]
    [NotifyPropertyChangedFor(nameof(IsAllowsCookingNo))]
    public partial bool? AllowsCooking { get; set; }

    [ObservableProperty]
    public partial string? AllowsCookingError { get; set; }

    partial void OnAllowsCookingChanged(bool? value) => AllowsCookingError = null;

    public bool IsAllowsCookingYes => AllowsCooking == true;
    public bool IsAllowsCookingNo => AllowsCooking == false;

    [RelayCommand]
    public void SelectAllowsCooking(string? value) => AllowsCooking = ParseNullableBool(value);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsHasRentalContractYes))]
    [NotifyPropertyChangedFor(nameof(IsHasRentalContractNo))]
    public partial bool? HasRentalContract { get; set; }

    [ObservableProperty]
    public partial string? HasRentalContractError { get; set; }

    partial void OnHasRentalContractChanged(bool? value) => HasRentalContractError = null;

    public bool IsHasRentalContractYes => HasRentalContract == true;
    public bool IsHasRentalContractNo => HasRentalContract == false;

    [RelayCommand]
    public void SelectHasRentalContract(string? value) => HasRentalContract = ParseNullableBool(value);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsVisitorAllowed))]
    [NotifyPropertyChangedFor(nameof(IsVisitorNotAllowed))]
    [NotifyPropertyChangedFor(nameof(IsVisitorConditional))]
    public partial string? VisitorPolicy { get; set; }

    [ObservableProperty]
    public partial string? VisitorPolicyError { get; set; }

    public bool IsVisitorAllowed => VisitorPolicy == "Allowed";
    public bool IsVisitorNotAllowed => VisitorPolicy == "NotAllowed";
    public bool IsVisitorConditional => VisitorPolicy == "Conditional";

    [ObservableProperty]
    public partial string VisitorConditions { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? VisitorConditionsError { get; set; }

    partial void OnVisitorPolicyChanged(string? value)
    {
        VisitorPolicyError = null;
        VisitorConditionsError = null;
        if (value != "Conditional")
        {
            // Clear stale conditional text when switching away from Conditional.
            VisitorConditions = string.Empty;
        }
    }

    [RelayCommand]
    public void SelectVisitorPolicy(string? code)
    {
        VisitorPolicy = code is "Allowed" or "NotAllowed" or "Conditional" ? code : null;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsGenderAny))]
    [NotifyPropertyChangedFor(nameof(IsGenderMale))]
    [NotifyPropertyChangedFor(nameof(IsGenderFemale))]
    public partial string? TenantGenderPreference { get; set; }

    [ObservableProperty]
    public partial string? TenantGenderError { get; set; }

    partial void OnTenantGenderPreferenceChanged(string? value) => TenantGenderError = null;

    public bool IsGenderAny => TenantGenderPreference == "Any";
    public bool IsGenderMale => TenantGenderPreference == "Male";
    public bool IsGenderFemale => TenantGenderPreference == "Female";

    [RelayCommand]
    public void SelectTenantGender(string? code)
    {
        TenantGenderPreference = code is "Any" or "Male" or "Female" ? code : null;
    }

    [ObservableProperty]
    public partial SelectableOption? SelectedMinimumLeaseOption { get; set; }

    [ObservableProperty]
    public partial string? MinimumLeaseError { get; set; }

    partial void OnSelectedMinimumLeaseOptionChanged(SelectableOption? value) => MinimumLeaseError = null;

    public int? MinimumLeaseMonths =>
        int.TryParse(SelectedMinimumLeaseOption?.Code, NumberStyles.Integer, CultureInfo.InvariantCulture, out var m)
            ? m
            : null;

    [ObservableProperty]
    public partial SelectableOption? SelectedPaymentCycleOption { get; set; }

    [ObservableProperty]
    public partial string? PaymentCycleError { get; set; }

    partial void OnSelectedPaymentCycleOptionChanged(SelectableOption? value) => PaymentCycleError = null;

    public int? PaymentCycleMonths =>
        int.TryParse(SelectedPaymentCycleOption?.Code, NumberStyles.Integer, CultureInfo.InvariantCulture, out var m)
            ? m
            : null;

    private static bool? ParseNullableBool(string? value) => value?.ToLowerInvariant() switch
    {
        "true" => true,
        "false" => false,
        _ => null
    };

    // --- Hydration & Snapshot ---
    public async Task HydrateFromDetailAsync(LandlordListingDetailModel detail, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(detail);
        IsEditMode = true;
        _isHydrating = true;
        CancelPendingGeocode();
        ClearErrors();

        try
        {
            await LoadProvincesAsync(cancellationToken);

            // 1. Availability (preserve 0 distinct from null)
            AvailableRoomCountText = detail.AvailableRoomCount.HasValue
                ? detail.AvailableRoomCount.Value.ToString(CultureInfo.InvariantCulture)
                : string.Empty;
            MaxOccupantsText = detail.MaxOccupants.HasValue
                ? detail.MaxOccupants.Value.ToString(CultureInfo.InvariantCulture)
                : string.Empty;

            if (!string.IsNullOrWhiteSpace(detail.AvailableFrom) &&
                DateOnly.TryParseExact(detail.AvailableFrom.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedDate))
            {
                AvailableFromDate = parsedDate.ToDateTime(TimeOnly.MinValue);
                HasAvailableFrom = true;
            }
            else
            {
                HasAvailableFrom = false;
            }

            HasUserModifiedAvailableFrom = false;

            // 2. Fees
            ApplyUtilityFee(ElectricityFee, detail.RentalFees?.ElectricityFee);
            ApplyUtilityFee(WaterFee, detail.RentalFees?.WaterFee);
            ApplyUtilityFee(GarbageFee, detail.RentalFees?.GarbageFee);
            ApplyUtilityFee(InternetFee, detail.RentalFees?.InternetFee);
            ApplyUtilityFee(ParkingFee, detail.RentalFees?.ParkingFee);

            OtherFees.Clear();
            if (detail.RentalFees?.OtherFees is { Count: > 0 } otherFees)
            {
                foreach (var fee in otherFees)
                {
                    var item = new AdditionalFeeDraftItem
                    {
                        Name = fee.Name ?? string.Empty,
                        SelectedOption = ListingFeeBillingOptions.AllAdditionalFeeOptions
                            .FirstOrDefault(o => string.Equals(o.Code, fee.BillingType, StringComparison.OrdinalIgnoreCase))
                            ?? ListingFeeBillingOptions.PerMonthOption
                    };
                    if (ListingFeeBillingOptions.RequiresAmount(item.BillingTypeCode) && fee.Amount.HasValue)
                    {
                        item.AmountText = fee.Amount.Value.ToString("0.##", CultureInfo.InvariantCulture);
                    }

                    OtherFees.Add(item);
                }
            }

            HasUserModifiedOtherFees = false;
            OnPropertyChanged(nameof(CanAddOtherFee));

            // 3. Administrative address (without cascade clearing saved ward)
            LegacyProvinceCode = null;
            LegacyWardCode = null;
            AdministrativeWarningMessage = null;
            WardSearchText = string.Empty;

            if (detail.AdministrativeAddress is { } admin)
            {
                StreetAddress = admin.StreetAddress ?? string.Empty;
                var matchingProvince = Provinces.FirstOrDefault(p =>
                    string.Equals(p.Code, admin.ProvinceCode?.Trim(), StringComparison.Ordinal));
                if (matchingProvince is not null)
                {
                    SelectedProvince = matchingProvince;
                    _lastProvinceCode = matchingProvince.Code;
                    await LoadWardsForProvinceAsync(matchingProvince.Code, admin.WardCode, cancellationToken);
                }
                else
                {
                    SelectedProvince = null;
                    SelectedWard = null;
                    _lastProvinceCode = null;
                    LegacyProvinceCode = admin.ProvinceCode?.Trim();
                    LegacyWardCode = admin.WardCode?.Trim();
                    AdministrativeWarningMessage =
                        $"Saved administrative division ('{admin.ProvinceName}' / '{admin.WardName}') is outside the current catalog.";
                }
            }
            else
            {
                SelectedProvince = null;
                SelectedWard = null;
                _lastProvinceCode = null;
                StreetAddress = string.Empty;
                _allWardsForProvince.Clear();
                FilteredWards.Clear();
            }

            // 4. Contact info
            ContactName = detail.ContactInformation?.ContactName ?? string.Empty;
            ContactPhone = detail.ContactInformation?.ContactPhone ?? string.Empty;
            ContactZalo = detail.ContactInformation?.ContactZalo ?? string.Empty;
            LandlordType = detail.ContactInformation?.LandlordType;

            // 5. Amenities (preserve unknown legacy codes without silently dropping)
            _preservedLegacyUnknownAmenities.Clear();
            var normalizedSet = new HashSet<string>(StringComparer.Ordinal);
            if (detail.Amenities is not null)
            {
                foreach (var raw in detail.Amenities)
                {
                    if (ListingAmenityCatalog.TryNormalize(raw, out var canonical))
                    {
                        normalizedSet.Add(canonical);
                    }
                    else if (!string.IsNullOrWhiteSpace(raw))
                    {
                        _preservedLegacyUnknownAmenities.Add(raw.Trim());
                    }
                }
            }

            foreach (var chip in AllAmenities)
            {
                chip.IsSelected = normalizedSet.Contains(chip.Code);
            }

            HasUserModifiedAmenities = false;
            OnPropertyChanged(nameof(SelectedAmenitiesCount));

            // 6. Facilities
            WashingMachineType = NormalizeFacility(detail.Facilities?.WashingMachineType);
            BathroomType = NormalizeFacility(detail.Facilities?.BathroomType);
            KitchenType = NormalizeFacility(detail.Facilities?.KitchenType);
            ParkingType = NormalizeFacility(detail.Facilities?.ParkingType);

            // 7. Rental rules
            var rules = detail.RentalRules;
            AccessHoursType = rules?.AccessHoursType is "Unrestricted" or "Curfew" ? rules.AccessHoursType : null;
            if (AccessHoursType == "Curfew" &&
                !string.IsNullOrWhiteSpace(rules?.CurfewTime) &&
                TimeOnly.TryParse(rules.CurfewTime, CultureInfo.InvariantCulture, out var parsedTime))
            {
                CurfewTimeValue = parsedTime.ToTimeSpan();
                HasCurfewTime = true;
            }
            else
            {
                HasCurfewTime = false;
            }

            LivesWithLandlord = rules?.LivesWithLandlord;
            AllowsPets = rules?.AllowsPets;
            AllowsCooking = rules?.AllowsCooking;
            VisitorPolicy = rules?.VisitorPolicy is "Allowed" or "NotAllowed" or "Conditional" ? rules.VisitorPolicy : null;
            VisitorConditions = VisitorPolicy == "Conditional" ? (rules?.VisitorConditions ?? string.Empty) : string.Empty;
            TenantGenderPreference = rules?.TenantGenderPreference is "Any" or "Male" or "Female" ? rules.TenantGenderPreference : null;
            SelectedMinimumLeaseOption = rules?.MinimumLeaseMonths is { } minLease
                ? MinimumLeaseOptions.FirstOrDefault(o => o.Code == minLease.ToString(CultureInfo.InvariantCulture)) ?? MinimumLeaseOptions[0]
                : MinimumLeaseOptions[0];
            SelectedPaymentCycleOption = rules?.PaymentCycleMonths is { } payCycle
                ? PaymentCycleOptions.FirstOrDefault(o => o.Code == payCycle.ToString(CultureInfo.InvariantCulture)) ?? PaymentCycleOptions[0]
                : PaymentCycleOptions[0];
            HasRentalContract = rules?.HasRentalContract;

            // 8. Saved coordinates (never auto-geocode over saved pin)
            HasStaleCoordinates = false;
            LocationResolutionState = detail.Location is not null
                ? ListingLocationResolutionState.Saved
                : ListingLocationResolutionState.Unknown;

            CaptureSnapshot(detail.Location);
        }
        finally
        {
            _isHydrating = false;
        }
    }

    public void CaptureSnapshot(GeoCoordinate? savedLocation)
    {
        OriginalSnapshot = BuildCurrentSnapshot(savedLocation);
    }

    /// <summary>
    /// Sets <see cref="OriginalSnapshot"/> from an authoritative server detail payload without overwriting
    /// the user's current form edits, allowing <see cref="ListingExtendedRequestMapper.BuildUpdatePayload"/>
    /// to emit exact diff patches (including explicit nulls and empty arrays for cleared fields).
    /// </summary>
    public void ApplyServerBaselineSnapshot(LandlordListingDetailModel detail)
    {
        ArgumentNullException.ThrowIfNull(detail);

        DateOnly? availableFrom = null;
        if (!string.IsNullOrWhiteSpace(detail.AvailableFrom) &&
            DateOnly.TryParseExact(detail.AvailableFrom.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedDate))
        {
            availableFrom = parsedDate;
        }

        var otherFees = detail.RentalFees?.OtherFees is { Count: > 0 } serverOtherFees
            ? serverOtherFees
                .Select(f => new AdditionalFeeDto(
                    f.Name?.Trim() ?? string.Empty,
                    f.Amount,
                    f.BillingType?.Trim() ?? string.Empty))
                .ToList()
            : new List<AdditionalFeeDto>();

        var amenities = new List<string>();
        if (detail.Amenities is { Count: > 0 })
        {
            foreach (var raw in detail.Amenities)
            {
                if (ListingAmenityCatalog.TryNormalize(raw, out var canonical) &&
                    !amenities.Contains(canonical, StringComparer.Ordinal))
                {
                    amenities.Add(canonical);
                }
            }
        }

        string? normalizedCurfew = null;
        if (string.Equals(detail.RentalRules?.AccessHoursType, "Curfew", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(detail.RentalRules?.CurfewTime))
        {
            normalizedCurfew = TimeOnly.TryParse(detail.RentalRules.CurfewTime.Trim(), CultureInfo.InvariantCulture, out var parsedTime)
                ? parsedTime.ToString("HH:mm:ss", CultureInfo.InvariantCulture)
                : detail.RentalRules.CurfewTime.Trim();
        }

        OriginalSnapshot = new ListingExtendedSnapshot(
            detail.AvailableRoomCount,
            detail.MaxOccupants,
            availableFrom,
            string.IsNullOrWhiteSpace(detail.AdministrativeAddress?.ProvinceCode) ? null : detail.AdministrativeAddress.ProvinceCode.Trim(),
            string.IsNullOrWhiteSpace(detail.AdministrativeAddress?.WardCode) ? null : detail.AdministrativeAddress.WardCode.Trim(),
            string.IsNullOrWhiteSpace(detail.AdministrativeAddress?.StreetAddress) ? null : detail.AdministrativeAddress.StreetAddress.Trim(),
            detail.RentalFees?.ElectricityFee?.BillingType,
            detail.RentalFees?.ElectricityFee?.Amount,
            detail.RentalFees?.WaterFee?.BillingType,
            detail.RentalFees?.WaterFee?.Amount,
            detail.RentalFees?.GarbageFee?.BillingType,
            detail.RentalFees?.GarbageFee?.Amount,
            detail.RentalFees?.InternetFee?.BillingType,
            detail.RentalFees?.InternetFee?.Amount,
            detail.RentalFees?.ParkingFee?.BillingType,
            detail.RentalFees?.ParkingFee?.Amount,
            otherFees,
            string.IsNullOrWhiteSpace(detail.ContactInformation?.ContactName) ? null : detail.ContactInformation.ContactName.Trim(),
            string.IsNullOrWhiteSpace(detail.ContactInformation?.ContactPhone) ? null : detail.ContactInformation.ContactPhone.Trim(),
            string.IsNullOrWhiteSpace(detail.ContactInformation?.ContactZalo) ? null : detail.ContactInformation.ContactZalo.Trim(),
            string.IsNullOrWhiteSpace(detail.ContactInformation?.LandlordType) ? null : detail.ContactInformation.LandlordType.Trim(),
            amenities,
            detail.Facilities?.WashingMachineType,
            detail.Facilities?.BathroomType,
            detail.Facilities?.KitchenType,
            detail.Facilities?.ParkingType,
            detail.RentalRules?.AccessHoursType,
            normalizedCurfew,
            detail.RentalRules?.LivesWithLandlord,
            detail.RentalRules?.AllowsPets,
            detail.RentalRules?.AllowsCooking,
            detail.RentalRules?.VisitorPolicy,
            string.Equals(detail.RentalRules?.VisitorPolicy, "Conditional", StringComparison.OrdinalIgnoreCase)
                ? (string.IsNullOrWhiteSpace(detail.RentalRules?.VisitorConditions) ? null : detail.RentalRules.VisitorConditions.Trim())
                : null,
            detail.RentalRules?.TenantGenderPreference,
            detail.RentalRules?.MinimumLeaseMonths,
            detail.RentalRules?.PaymentCycleMonths,
            detail.RentalRules?.HasRentalContract,
            detail.Location);
    }

    public bool HasUnsavedChanges(GeoCoordinate? currentLocation)
    {
        if (OriginalSnapshot is null)
        {
            return HasAnyExtendedInput();
        }

        var current = BuildCurrentSnapshot(currentLocation);
        return !SnapshotsEqual(OriginalSnapshot, current);
    }

    private bool HasAnyExtendedInput() =>
        !string.IsNullOrWhiteSpace(AvailableRoomCountText) ||
        !string.IsNullOrWhiteSpace(MaxOccupantsText) ||
        HasAvailableFrom ||
        HasStructuredAddressInput ||
        ElectricityFee.IsSpecified ||
        WaterFee.IsSpecified ||
        GarbageFee.IsSpecified ||
        InternetFee.IsSpecified ||
        ParkingFee.IsSpecified ||
        OtherFees.Count > 0 ||
        !string.IsNullOrWhiteSpace(ContactName) ||
        !string.IsNullOrWhiteSpace(ContactPhone) ||
        !string.IsNullOrWhiteSpace(ContactZalo) ||
        !string.IsNullOrWhiteSpace(LandlordType) ||
        AllAmenities.Any(a => a.IsSelected) ||
        WashingMachineType is not null ||
        BathroomType is not null ||
        KitchenType is not null ||
        ParkingType is not null ||
        AccessHoursType is not null ||
        LivesWithLandlord.HasValue ||
        AllowsPets.HasValue ||
        AllowsCooking.HasValue ||
        VisitorPolicy is not null ||
        TenantGenderPreference is not null ||
        MinimumLeaseMonths.HasValue ||
        PaymentCycleMonths.HasValue ||
        HasRentalContract.HasValue;

    public ListingExtendedSnapshot BuildCurrentSnapshot(GeoCoordinate? currentLocation)
    {
        ListingExtendedFormValidator.TryParseNonNegativeInt(AvailableRoomCountText, out var availCount);
        int? availableRoomCount = string.IsNullOrWhiteSpace(AvailableRoomCountText) ? null : availCount;

        ListingExtendedFormValidator.TryParsePositiveInt(MaxOccupantsText, out var maxOcc);
        int? maxOccupants = string.IsNullOrWhiteSpace(MaxOccupantsText) ? null : maxOcc;

        DateOnly? availableFrom = HasAvailableFrom ? DateOnly.FromDateTime(AvailableFromDate) : null;

        ListingExtendedFormValidator.ValidateUtilityFee(ElectricityFee, out var elecAmt);
        ListingExtendedFormValidator.ValidateUtilityFee(WaterFee, out var waterAmt);
        ListingExtendedFormValidator.ValidateUtilityFee(GarbageFee, out var garbAmt);
        ListingExtendedFormValidator.ValidateUtilityFee(InternetFee, out var netAmt);
        ListingExtendedFormValidator.ValidateUtilityFee(ParkingFee, out var parkAmt);

        var otherFeesSnapshot = OtherFees.Select(f =>
        {
            ListingExtendedFormValidator.ValidateAdditionalFee(f, out var amt);
            return new AdditionalFeeDto(f.Name.Trim(), amt, f.BillingTypeCode);
        }).ToList();

        var amenitiesSnapshot = GetSelectedAmenityCodes();
        var curfewText = AccessHoursType == "Curfew" && HasCurfewTime
            ? TimeOnly.FromTimeSpan(CurfewTimeValue).ToString("HH:mm:ss", CultureInfo.InvariantCulture)
            : null;

        return new ListingExtendedSnapshot(
            availableRoomCount,
            maxOccupants,
            availableFrom,
            SelectedProvince?.Code ?? LegacyProvinceCode,
            SelectedWard?.Code ?? LegacyWardCode,
            string.IsNullOrWhiteSpace(StreetAddress) ? null : StreetAddress.Trim(),
            ElectricityFee.IsSpecified ? ElectricityFee.BillingTypeCode : null,
            elecAmt,
            WaterFee.IsSpecified ? WaterFee.BillingTypeCode : null,
            waterAmt,
            GarbageFee.IsSpecified ? GarbageFee.BillingTypeCode : null,
            garbAmt,
            InternetFee.IsSpecified ? InternetFee.BillingTypeCode : null,
            netAmt,
            ParkingFee.IsSpecified ? ParkingFee.BillingTypeCode : null,
            parkAmt,
            otherFeesSnapshot,
            string.IsNullOrWhiteSpace(ContactName) ? null : ContactName.Trim(),
            string.IsNullOrWhiteSpace(ContactPhone) ? null : ContactPhone.Trim(),
            string.IsNullOrWhiteSpace(ContactZalo) ? null : ContactZalo.Trim(),
            LandlordType,
            amenitiesSnapshot,
            WashingMachineType,
            BathroomType,
            KitchenType,
            ParkingType,
            AccessHoursType,
            curfewText,
            LivesWithLandlord,
            AllowsPets,
            AllowsCooking,
            VisitorPolicy,
            VisitorPolicy == "Conditional" ? VisitorConditions.Trim() : null,
            TenantGenderPreference,
            MinimumLeaseMonths,
            PaymentCycleMonths,
            HasRentalContract,
            currentLocation);
    }

    private static bool SnapshotsEqual(ListingExtendedSnapshot a, ListingExtendedSnapshot b) =>
        a.AvailableRoomCount == b.AvailableRoomCount &&
        a.MaxOccupants == b.MaxOccupants &&
        a.AvailableFrom == b.AvailableFrom &&
        string.Equals(a.ProvinceCode, b.ProvinceCode, StringComparison.Ordinal) &&
        string.Equals(a.WardCode, b.WardCode, StringComparison.Ordinal) &&
        string.Equals(a.StreetAddress, b.StreetAddress, StringComparison.Ordinal) &&
        string.Equals(a.ElectricityBillingType, b.ElectricityBillingType, StringComparison.Ordinal) &&
        a.ElectricityAmount == b.ElectricityAmount &&
        string.Equals(a.WaterBillingType, b.WaterBillingType, StringComparison.Ordinal) &&
        a.WaterAmount == b.WaterAmount &&
        string.Equals(a.GarbageBillingType, b.GarbageBillingType, StringComparison.Ordinal) &&
        a.GarbageAmount == b.GarbageAmount &&
        string.Equals(a.InternetBillingType, b.InternetBillingType, StringComparison.Ordinal) &&
        a.InternetAmount == b.InternetAmount &&
        string.Equals(a.ParkingBillingType, b.ParkingBillingType, StringComparison.Ordinal) &&
        a.ParkingAmount == b.ParkingAmount &&
        a.OtherFees.SequenceEqual(b.OtherFees) &&
        string.Equals(a.ContactName, b.ContactName, StringComparison.Ordinal) &&
        string.Equals(a.ContactPhone, b.ContactPhone, StringComparison.Ordinal) &&
        string.Equals(a.ContactZalo, b.ContactZalo, StringComparison.Ordinal) &&
        string.Equals(a.LandlordType, b.LandlordType, StringComparison.Ordinal) &&
        a.Amenities.SequenceEqual(b.Amenities) &&
        string.Equals(a.WashingMachineType, b.WashingMachineType, StringComparison.Ordinal) &&
        string.Equals(a.BathroomType, b.BathroomType, StringComparison.Ordinal) &&
        string.Equals(a.KitchenType, b.KitchenType, StringComparison.Ordinal) &&
        string.Equals(a.ParkingType, b.ParkingType, StringComparison.Ordinal) &&
        string.Equals(a.AccessHoursType, b.AccessHoursType, StringComparison.Ordinal) &&
        string.Equals(a.CurfewTime, b.CurfewTime, StringComparison.Ordinal) &&
        a.LivesWithLandlord == b.LivesWithLandlord &&
        a.AllowsPets == b.AllowsPets &&
        a.AllowsCooking == b.AllowsCooking &&
        string.Equals(a.VisitorPolicy, b.VisitorPolicy, StringComparison.Ordinal) &&
        string.Equals(a.VisitorConditions, b.VisitorConditions, StringComparison.Ordinal) &&
        string.Equals(a.TenantGenderPreference, b.TenantGenderPreference, StringComparison.Ordinal) &&
        a.MinimumLeaseMonths == b.MinimumLeaseMonths &&
        a.PaymentCycleMonths == b.PaymentCycleMonths &&
        a.HasRentalContract == b.HasRentalContract &&
        a.SavedLocation == b.SavedLocation;

    private static void ApplyUtilityFee(UtilityFeeDraftItem target, UtilityFeeDto? dto)
    {
        if (dto is null)
        {
            target.Clear();
            return;
        }

        target.SelectByCode(dto.BillingType, dto.Amount);
    }

    // --- Validation ---
    public bool ValidateExtendedFields(
        GeoCoordinate? confirmedLocation,
        bool addressChangedOnEdit = false,
        bool requireExtendedFieldsOnCreate = false)
    {
        ClearErrors();
        var isValid = true;

        // 1. Availability
        if (!string.IsNullOrWhiteSpace(AvailableRoomCountText))
        {
            if (!ListingExtendedFormValidator.TryParseNonNegativeInt(AvailableRoomCountText, out _))
            {
                AvailableRoomCountError = "Available room count must be a whole number (0 or greater).";
                isValid = false;
            }
        }
        else if (requireExtendedFieldsOnCreate)
        {
            AvailableRoomCountError = "Please enter the number of available rooms (0 or greater).";
            isValid = false;
        }
        else if (OriginalSnapshot?.AvailableRoomCount.HasValue == true)
        {
            AvailableRoomCountError = "Available room count cannot be cleared once set. Enter 0 or a positive whole number.";
            isValid = false;
        }

        if (!string.IsNullOrWhiteSpace(MaxOccupantsText))
        {
            if (!ListingExtendedFormValidator.TryParsePositiveInt(MaxOccupantsText, out _))
            {
                MaxOccupantsError = "Maximum occupants must be a whole number greater than 0.";
                isValid = false;
            }
        }
        else if (requireExtendedFieldsOnCreate)
        {
            MaxOccupantsError = "Please enter the maximum number of occupants (1 or greater).";
            isValid = false;
        }
        else if (OriginalSnapshot?.MaxOccupants.HasValue == true)
        {
            MaxOccupantsError = "Maximum occupants cannot be cleared once set. Enter a whole number greater than 0.";
            isValid = false;
        }

        // 2. Utility Fees
        foreach (var fee in new[] { ElectricityFee, WaterFee, GarbageFee, InternetFee, ParkingFee })
        {
            fee.ErrorMessage = ListingExtendedFormValidator.ValidateUtilityFee(fee, out _);
            if (fee.ErrorMessage is not null)
            {
                isValid = false;
            }
        }

        // 3. Other Fees
        if (OtherFees.Count > ListingExtendedFormValidator.MaxOtherFeesCount)
        {
            OtherFeesError = $"A maximum of {ListingExtendedFormValidator.MaxOtherFeesCount} additional fees is allowed.";
            isValid = false;
        }
        else
        {
            foreach (var fee in OtherFees)
            {
                fee.ErrorMessage = ListingExtendedFormValidator.ValidateAdditionalFee(fee, out _);
                if (fee.ErrorMessage is not null)
                {
                    isValid = false;
                }
            }
        }

        // 4. Structured address (required on official Create; on Edit, require all 3 fields when modified)
        var currentProvinceCode = SelectedProvince?.Code ?? LegacyProvinceCode;
        var currentWardCode = SelectedWard?.Code ?? LegacyWardCode;
        var currentStreet = string.IsNullOrWhiteSpace(StreetAddress) ? null : StreetAddress.Trim();
        var structuredAddressChanged = OriginalSnapshot is null ||
            !string.Equals(currentProvinceCode, OriginalSnapshot.ProvinceCode, StringComparison.Ordinal) ||
            !string.Equals(currentWardCode, OriginalSnapshot.WardCode, StringComparison.Ordinal) ||
            !string.Equals(currentStreet, OriginalSnapshot.StreetAddress, StringComparison.Ordinal);

        if (requireExtendedFieldsOnCreate || (HasStructuredAddressInput && structuredAddressChanged))
        {
            if (SelectedProvince is null)
            {
                ProvinceError = "Please select a province/city.";
                isValid = false;
            }

            if (SelectedWard is null)
            {
                WardError = "Please select a ward/commune.";
                isValid = false;
            }
            else if (SelectedProvince is not null &&
                     !string.Equals(SelectedWard.ProvinceCode, SelectedProvince.Code, StringComparison.Ordinal))
            {
                WardError = "Selected ward does not belong to the selected province.";
                isValid = false;
            }

            if (string.IsNullOrWhiteSpace(StreetAddress))
            {
                StreetAddressError = "Please enter the street address.";
                isValid = false;
            }
            else if (StreetAddress.Trim().Length > ListingExtendedFormValidator.MaxStreetAddressLength)
            {
                StreetAddressError = $"Street address must not exceed {ListingExtendedFormValidator.MaxStreetAddressLength} characters.";
                isValid = false;
            }
        }

        // 5. Coordinate consistency on Edit when address changed
        if (addressChangedOnEdit && (confirmedLocation is null || HasStaleCoordinates))
        {
            GeocodingErrorMessage = "Address changed. Please locate on the map or drag/place a new pin before saving.";
            isValid = false;
        }

        // 6. Contact information (required on official Create; on Edit, enforce complete valid group when any field is supplied)
        var hasAnyContact =
            !string.IsNullOrWhiteSpace(ContactName) ||
            !string.IsNullOrWhiteSpace(ContactPhone) ||
            !string.IsNullOrWhiteSpace(ContactZalo) ||
            !string.IsNullOrWhiteSpace(LandlordType);

        if (requireExtendedFieldsOnCreate || hasAnyContact)
        {
            if (string.IsNullOrWhiteSpace(ContactName))
            {
                ContactNameError = "Contact name is required.";
                isValid = false;
            }
            else if (ContactName.Trim().Length > ListingExtendedFormValidator.MaxContactNameLength)
            {
                ContactNameError = $"Contact name must not exceed {ListingExtendedFormValidator.MaxContactNameLength} characters.";
                isValid = false;
            }

            if (string.IsNullOrWhiteSpace(ContactPhone))
            {
                ContactPhoneError = "Contact phone number is required.";
                isValid = false;
            }
            else if (!ListingExtendedFormValidator.IsValidVietnamPhone(ContactPhone))
            {
                ContactPhoneError = "Enter a valid Vietnamese mobile number (e.g. 0901234567).";
                isValid = false;
            }

            if (!string.IsNullOrWhiteSpace(ContactZalo) && !ListingExtendedFormValidator.IsValidVietnamPhone(ContactZalo))
            {
                ContactZaloError = "Enter a valid Vietnamese Zalo phone number or leave blank.";
                isValid = false;
            }

            if (string.IsNullOrWhiteSpace(LandlordType))
            {
                LandlordTypeError = "Please select Owner or Broker.";
                isValid = false;
            }
        }

        // 7. Tri-state facilities (all 4 required on official Create)
        if (requireExtendedFieldsOnCreate)
        {
            if (string.IsNullOrWhiteSpace(WashingMachineType))
            {
                WashingMachineError = "Please select a washing machine option.";
                isValid = false;
            }

            if (string.IsNullOrWhiteSpace(BathroomType))
            {
                BathroomError = "Please select a bathroom option.";
                isValid = false;
            }

            if (string.IsNullOrWhiteSpace(KitchenType))
            {
                KitchenError = "Please select a kitchen option.";
                isValid = false;
            }

            if (string.IsNullOrWhiteSpace(ParkingType))
            {
                ParkingError = "Please select a parking option.";
                isValid = false;
            }
        }

        // 8. Core & conditional rental rules
        if (requireExtendedFieldsOnCreate)
        {
            if (string.IsNullOrWhiteSpace(AccessHoursType))
            {
                AccessHoursError = "Please select an access hours policy.";
                isValid = false;
            }

            if (!LivesWithLandlord.HasValue)
            {
                LivesWithLandlordError = "Please specify whether tenants live with the landlord.";
                isValid = false;
            }

            if (!AllowsPets.HasValue)
            {
                AllowsPetsError = "Please specify whether pets are allowed.";
                isValid = false;
            }

            if (!AllowsCooking.HasValue)
            {
                AllowsCookingError = "Please specify whether cooking is allowed.";
                isValid = false;
            }

            if (string.IsNullOrWhiteSpace(VisitorPolicy))
            {
                VisitorPolicyError = "Please select a visitor policy.";
                isValid = false;
            }

            if (string.IsNullOrWhiteSpace(TenantGenderPreference))
            {
                TenantGenderError = "Please select a tenant gender preference.";
                isValid = false;
            }

            if (!MinimumLeaseMonths.HasValue)
            {
                MinimumLeaseError = "Please select a minimum lease term.";
                isValid = false;
            }

            if (!PaymentCycleMonths.HasValue)
            {
                PaymentCycleError = "Please select a payment cycle.";
                isValid = false;
            }

            if (!HasRentalContract.HasValue)
            {
                HasRentalContractError = "Please specify whether a rental contract is provided.";
                isValid = false;
            }
        }

        if (AccessHoursType == "Curfew" && !HasCurfewTime)
        {
            CurfewTimeError = "Please select a curfew time.";
            isValid = false;
        }

        if (VisitorPolicy == "Conditional")
        {
            if (string.IsNullOrWhiteSpace(VisitorConditions))
            {
                VisitorConditionsError = "Please describe the visitor conditions.";
                isValid = false;
            }
            else if (VisitorConditions.Trim().Length > ListingExtendedFormValidator.MaxVisitorConditionsLength)
            {
                VisitorConditionsError = $"Visitor conditions must not exceed {ListingExtendedFormValidator.MaxVisitorConditionsLength} characters.";
                isValid = false;
            }
        }

        return isValid;
    }

    public void ClearErrors()
    {
        AvailableRoomCountError = null;
        MaxOccupantsError = null;
        AvailableFromError = null;
        ProvinceError = null;
        WardError = null;
        StreetAddressError = null;
        OtherFeesError = null;
        ContactNameError = null;
        ContactPhoneError = null;
        ContactZaloError = null;
        LandlordTypeError = null;
        WashingMachineError = null;
        BathroomError = null;
        KitchenError = null;
        ParkingError = null;
        AccessHoursError = null;
        CurfewTimeError = null;
        LivesWithLandlordError = null;
        AllowsPetsError = null;
        AllowsCookingError = null;
        HasRentalContractError = null;
        VisitorPolicyError = null;
        VisitorConditionsError = null;
        TenantGenderError = null;
        MinimumLeaseError = null;
        PaymentCycleError = null;

        ElectricityFee.ErrorMessage = null;
        WaterFee.ErrorMessage = null;
        GarbageFee.ErrorMessage = null;
        InternetFee.ErrorMessage = null;
        ParkingFee.ErrorMessage = null;
        foreach (var fee in OtherFees)
        {
            fee.ErrorMessage = null;
        }
    }

    public void ApplyApiValidationFields(IReadOnlyCollection<string> fields)
    {
        if (fields is null || fields.Count == 0)
        {
            return;
        }

        foreach (var rawField in fields)
        {
            if (string.IsNullOrWhiteSpace(rawField))
            {
                continue;
            }

            var normalized = rawField.Trim().ToLowerInvariant();
            // Handle dotted or indexed backend validation keys such as "fees.electricityFee" or "otherFees[0].amount".
            var leaf = normalized.Contains('.')
                ? normalized[(normalized.LastIndexOf('.') + 1)..]
                : normalized;

            if (normalized.StartsWith("otherfees", StringComparison.Ordinal))
            {
                OtherFeesError = "One or more additional fees are invalid.";
                continue;
            }

            switch (leaf)
            {
                case "availableroomcount":
                    AvailableRoomCountError = "Available room count was rejected by the server.";
                    break;
                case "maxoccupants":
                    MaxOccupantsError = "Maximum occupants was rejected by the server.";
                    break;
                case "availablefrom":
                    AvailableFromError = "Available from date is invalid.";
                    break;
                case "provincecode":
                    ProvinceError = "Selected province is invalid.";
                    break;
                case "wardcode":
                    WardError = "Selected ward is invalid for the province.";
                    break;
                case "streetaddress":
                    StreetAddressError = "Street address is invalid.";
                    break;
                case "administrativeaddress":
                    ProvinceError ??= "Please provide a complete province, ward, and street address.";
                    break;
                case "contactname":
                    ContactNameError = "Contact name is invalid.";
                    break;
                case "contactphone":
                    ContactPhoneError = "Contact phone number is invalid.";
                    break;
                case "contactzalo":
                    ContactZaloError = "Contact Zalo number is invalid.";
                    break;
                case "landlordtype":
                    LandlordTypeError = "Landlord type is invalid.";
                    break;
                case "contactinformation":
                    ContactPhoneError ??= "Please check contact name, phone number, and landlord role.";
                    break;
                case "facilities":
                    WashingMachineError ??= "Please select all facility options (washing machine, bathroom, kitchen, and parking).";
                    break;
                case "washingmachinetype":
                    WashingMachineError = "Washing machine option is invalid.";
                    break;
                case "bathroomtype":
                    BathroomError = "Bathroom option is invalid.";
                    break;
                case "kitchentype":
                    KitchenError = "Kitchen option is invalid.";
                    break;
                case "parkingtype":
                    ParkingError = "Parking option is invalid.";
                    break;
                case "rentalrules":
                    AccessHoursError ??= "Please complete all required rental rules.";
                    break;
                case "accesshourstype":
                    AccessHoursError = "Access hours policy is invalid.";
                    break;
                case "curfewtime":
                    CurfewTimeError = "Curfew time is invalid.";
                    break;
                case "liveswithlandlord":
                    LivesWithLandlordError = "Lives with landlord selection is invalid.";
                    break;
                case "allowspets":
                    AllowsPetsError = "Pets policy selection is invalid.";
                    break;
                case "allowscooking":
                    AllowsCookingError = "Cooking policy selection is invalid.";
                    break;
                case "hasrentalcontract":
                    HasRentalContractError = "Rental contract selection is invalid.";
                    break;
                case "visitorpolicy":
                    VisitorPolicyError = "Visitor policy is invalid.";
                    break;
                case "visitorconditions":
                    VisitorConditionsError = "Visitor conditions are invalid.";
                    break;
                case "tenantgenderpreference":
                    TenantGenderError = "Tenant gender preference is invalid.";
                    break;
                case "minimumleasemonths":
                    MinimumLeaseError = "Minimum lease term is invalid.";
                    break;
                case "paymentcyclemonths":
                    PaymentCycleError = "Payment cycle is invalid.";
                    break;
                case "electricityfee":
                    ElectricityFee.ErrorMessage = "Electricity fee is invalid.";
                    break;
                case "waterfee":
                    WaterFee.ErrorMessage = "Water fee is invalid.";
                    break;
                case "garbagefee":
                    GarbageFee.ErrorMessage = "Garbage fee is invalid.";
                    break;
                case "internetfee":
                    InternetFee.ErrorMessage = "Internet fee is invalid.";
                    break;
                case "parkingfee":
                    ParkingFee.ErrorMessage = "Parking fee is invalid.";
                    break;
                case "fees":
                    ElectricityFee.ErrorMessage ??= "One or more utility fees are invalid.";
                    break;
                case "otherfees":
                    OtherFeesError = "One or more additional fees are invalid.";
                    break;
            }
        }
    }

    private void CancelWardLoad()
    {
        if (_wardLoadCts is { } cts)
        {
            _wardLoadCts = null;
            try { cts.Cancel(); } catch (ObjectDisposedException) { }
            cts.Dispose();
        }
    }

    private void CancelPendingGeocode()
    {
        if (_geocodeCts is { } cts)
        {
            _geocodeCts = null;
            try { cts.Cancel(); } catch (ObjectDisposedException) { }
            cts.Dispose();
        }
    }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        CancelWardLoad();
        CancelPendingGeocode();
    }
}
