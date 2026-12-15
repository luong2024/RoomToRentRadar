using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Converters;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Services;
using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.PageModels.Base;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Responses.Addresses;
using RoomToRentRadar.Ports.Contracts.Responses.Listings;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Listings.Core;
using RoomToRentRadar.Services.Maps.Core;
using RoomToRentRadar.Services.Navigation.Core;
using ViewState = RoomToRentRadar.PageModels.Base.ViewState;

namespace RoomToRentRadar.PageModels;

/// <summary>
/// SCR-LL-02 listing editor (US08 / T08.1, UC-30, BR-LST-01..03, BR-MED-01..05, BR-AUTH-03):
/// four wizard steps, review, photo uploads, local draft and the createListing submit. All rules live
/// in <see cref="ListingFormValidator"/> / <see cref="ListingRequestMapper"/>; this class only wires state.
/// </summary>
public sealed partial class ListingEditorPageModel : ObservableObject, IDisposable
{
    public static readonly GeoPoint DefaultCampusPosition = new(21.5851, 105.8066);
    public static readonly TimeSpan DraftSaveDelay = TimeSpan.FromSeconds(1);

    private const double CampusViewWidthMeters = 1500;
    private const double PinViewWidthMeters = 900;

    private static readonly (string Field, string Property)[] ErrorProperties =
    [
        (ListingFormFields.Title, nameof(TitleError)),
        (ListingFormFields.RoomType, nameof(RoomTypeError)),
        (ListingFormFields.MonthlyRentVnd, nameof(RentError)),
        (ListingFormFields.DepositVnd, nameof(DepositError)),
        (ListingFormFields.AreaM2, nameof(AreaError)),
        (ListingFormFields.MaxOccupants, nameof(OccupantsError)),
        (ListingFormFields.Description, nameof(DescriptionError)),
        (ListingFormFields.AddressLine, nameof(AddressError)),
        (ListingFormFields.ProvinceId, nameof(ProvinceError)),
        (ListingFormFields.WardId, nameof(WardError)),
        (ListingFormFields.HamletId, nameof(HamletError)),
        (ListingFormFields.Location, nameof(PinError)),
        (ListingFormFields.ElectricityPriceVndPerKwh, nameof(ElectricityError)),
        (ListingFormFields.WaterPriceVnd, nameof(WaterError)),
        (ListingFormFields.WaterPriceUnit, nameof(WaterUnitError)),
        (ListingFormFields.InternetFeeVnd, nameof(InternetFeeError)),
        (ListingFormFields.ParkingFeeVnd, nameof(ParkingFeeError)),
        (ListingFormFields.OtherFeesNote, nameof(OtherFeesError))
    ];

    /// <summary>Client field names, used to map a server 400 validation key onto our form (M2).</summary>
    private static readonly string[] ServerFieldNames =
    [
        ListingFormFields.Title,
        ListingFormFields.Description,
        ListingFormFields.RoomType,
        ListingFormFields.MonthlyRentVnd,
        ListingFormFields.DepositVnd,
        ListingFormFields.AreaM2,
        ListingFormFields.MaxOccupants,
        ListingFormFields.AddressLine,
        ListingFormFields.ProvinceId,
        ListingFormFields.WardId,
        ListingFormFields.HamletId,
        ListingFormFields.Ward,
        ListingFormFields.District,
        ListingFormFields.Location,
        ListingFormFields.PhotoIds,
        ListingFormFields.ElectricityPriceVndPerKwh,
        ListingFormFields.WaterPriceVnd,
        ListingFormFields.WaterPriceUnit,
        ListingFormFields.InternetFeeVnd,
        ListingFormFields.ParkingFeeVnd,
        ListingFormFields.OtherFeesNote
    ];

    private readonly IMyListingGateway _listingGateway;
    private readonly ISessionStore _sessionStore;
    private readonly IListingDraftStore _draftStore;
    private readonly IListingPhotoPickerService _photoPicker;
    private readonly ICampusSelectionService _campusSelection;
    private readonly INavigationService _navigation;
    private readonly TimeProvider _timeProvider;
    private readonly PropertyChangedEventHandler _cultureChangedHandler;

    private readonly Dictionary<string, string> _errors = new(StringComparer.Ordinal);
    private readonly List<Task> _uploads = [];
    private readonly object _uploadGate = new();

    private string? _userId;
    private string? _photosErrorKey;
    private string? _submitErrorKey;
    private string _campusName = "ICTU";
    private GeoPoint _campusPosition = DefaultCampusPosition;
    private MapViewport? _viewport;
    private long _cameraVersion;
    private ListingDraftModel? _pendingDraft;
    private CancellationTokenSource? _draftDebounce;
    private DateTime? _ambiguousSubmitStartedAtUtc;
    private Exception? _lastSubmitException;
    private bool _cultureSubscribed;
    private bool _initialized;
    private bool _syncingFields;
    private bool _suppressDraftSave;
    private bool _editingFromReview;
    private bool _legacyAddressReselect;
    private bool _disposed;

    [ObservableProperty]
    public partial ListingEditorAccessState AccessState { get; set; } = ListingEditorAccessState.Checking;

    [ObservableProperty]
    public partial ListingEditorStep CurrentStep { get; set; } = ListingEditorStep.Photos;

    [ObservableProperty]
    public partial bool IsSubmitting { get; set; }

    [ObservableProperty]
    public partial bool IsSubmitted { get; set; }

    [ObservableProperty]
    public partial string PhotosErrorMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SubmitErrorMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasDraftToRestore { get; set; }

    [ObservableProperty]
    public partial DateTime? LastDraftSavedAtUtc { get; set; }

    [ObservableProperty]
    public partial string? SubmittedListingId { get; set; }

    [ObservableProperty]
    public partial string SubmittedListingTitle { get; set; } = string.Empty;

    [ObservableProperty]
    public partial MapScene Scene { get; set; } = MapScene.Empty;

    [ObservableProperty]
    public partial MapCamera? Camera { get; set; }

    public ListingEditorPageModel(
        IMyListingGateway listingGateway,
        ISessionStore sessionStore,
        IListingDraftStore draftStore,
        IListingPhotoPickerService photoPicker,
        ICampusSelectionService campusSelection,
        INavigationService navigation,
        IAddressCatalogGateway addressCatalogGateway,
        TimeProvider? timeProvider = null)
    {
        _listingGateway = listingGateway ?? throw new ArgumentNullException(nameof(listingGateway));
        _sessionStore = sessionStore ?? throw new ArgumentNullException(nameof(sessionStore));
        _draftStore = draftStore ?? throw new ArgumentNullException(nameof(draftStore));
        _photoPicker = photoPicker ?? throw new ArgumentNullException(nameof(photoPicker));
        _campusSelection = campusSelection ?? throw new ArgumentNullException(nameof(campusSelection));
        _navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));
        _timeProvider = timeProvider ?? TimeProvider.System;
        AddressSelection = new AddressSelectionController(
            addressCatalogGateway ?? throw new ArgumentNullException(nameof(addressCatalogGateway)));

        PopulateSelections();
        Photos.CollectionChanged += (_, _) => NotifyPhotosChanged();

        _cultureChangedHandler = (_, _) => OnCultureChanged();
        ResumeCultureUpdates();
    }

    public ListingEditorFormState Form { get; private set; } = new();

    /// <summary>Province → Ward → optional Hamlet cascade state of the Location step (BR-ADDR-01..04).</summary>
    public AddressSelectionController AddressSelection { get; }

    public ObservableCollection<ListingPhotoItem> Photos { get; } = [];

    public ObservableCollection<SelectableAmenityItem> Amenities { get; } = [];

    public ObservableCollection<SelectableSafetyItem> SafetyFeatures { get; } = [];

    public ObservableCollection<RoomTypeOption> RoomTypes { get; } = [];

    public ObservableCollection<FurnishingOption> Furnishings { get; } = [];

    public ObservableCollection<WaterUnitOption> WaterUnits { get; } = [];

    public double StepProgress => CurrentStep switch
    {
        ListingEditorStep.Details => 0.25,
        ListingEditorStep.Location => 0.5,
        ListingEditorStep.Amenities => 0.75,
        ListingEditorStep.Review or ListingEditorStep.Submitted => 1.0,
        _ => 0.0
    };

    // ----- Steps and access (UC-30 pre, BR-AUTH-03) -------------------------------------------------

    public bool IsPhotosStep => CurrentStep == ListingEditorStep.Photos;
    public bool IsDetailsStep => CurrentStep == ListingEditorStep.Details;
    public bool IsLocationStep => CurrentStep == ListingEditorStep.Location;
    public bool IsAmenitiesStep => CurrentStep == ListingEditorStep.Amenities;
    public bool IsReviewStep => CurrentStep == ListingEditorStep.Review;
    public bool IsSubmittedStep => CurrentStep == ListingEditorStep.Submitted;
    public bool IsInputStep => CurrentStep is not (ListingEditorStep.Review or ListingEditorStep.Submitted);
    public bool IsContinueVisible => IsInputStep;
    public bool IsSubmitVisible => IsReviewStep;
    public bool IsBackVisible => CurrentStep is ListingEditorStep.Details or ListingEditorStep.Location
        or ListingEditorStep.Amenities or ListingEditorStep.Review;

    public bool IsChecking => AccessState == ListingEditorAccessState.Checking;
    public bool IsGuest => AccessState == ListingEditorAccessState.Guest;
    public bool IsForbiddenRole => AccessState == ListingEditorAccessState.ForbiddenRole;
    public bool IsUnverifiedLandlord => AccessState == ListingEditorAccessState.UnverifiedLandlord;
    public bool IsReady => AccessState == ListingEditorAccessState.Ready;
    public bool IsWizardVisible => AccessState is ListingEditorAccessState.Ready or ListingEditorAccessState.UnverifiedLandlord;
    public bool CanUpload => AccessState == ListingEditorAccessState.Ready;

    public string HeaderTitleText => GetString(CurrentStep switch
    {
        ListingEditorStep.Details => "ListingEditor_Header_Details",
        ListingEditorStep.Location => "ListingEditor_Header_Location",
        ListingEditorStep.Amenities => "ListingEditor_Header_Amenities",
        ListingEditorStep.Review => "ListingEditor_Header_Review",
        ListingEditorStep.Submitted => "ListingEditor_Header_Submitted",
        _ => "ListingEditor_Header_Photos"
    });

    public string StepLabelText => GetString(CurrentStep switch
    {
        ListingEditorStep.Details => "ListingEditor_Step_Details",
        ListingEditorStep.Location => "ListingEditor_Step_Location",
        ListingEditorStep.Amenities => "ListingEditor_Step_Amenities",
        ListingEditorStep.Review => "ListingEditor_Step_Review",
        _ => "ListingEditor_Step_Photos"
    });

    public string ContinueText => GetString("ListingEditor_Continue");
    public string SubmitText => GetString("ListingEditor_Submit");
    public string SubmitButtonText => IsSubmitting ? GetString("ListingEditor_Submitting") : SubmitText;
    public string AccessCheckingText => GetString("ListingEditor_Access_Checking");
    public string SignInRequiredText => GetString("ListingEditor_Access_SignInRequired");
    public string RoleForbiddenText => GetString("ListingEditor_Access_RoleForbidden");
    public string UnverifiedTitleText => GetString("ListingEditor_Access_UnverifiedTitle");
    public string UnverifiedMessageText => GetString("ListingEditor_Access_UnverifiedMessage");
    public string DraftSavedText => GetString("ListingEditor_DraftSaved");
    public bool IsDraftSavedVisible => LastDraftSavedAtUtc.HasValue;

    public string DraftRestoreTitle => GetString("ListingEditor_Draft_RestoreTitle");
    public string DraftRestoreMessage => GetString("ListingEditor_Draft_RestoreMessage");
    public string DraftRestoreText => GetString("ListingEditor_Draft_Restore");
    public string DraftDiscardText => GetString("ListingEditor_Draft_Discard");

    // ----- Details fields ---------------------------------------------------------------------------

    [ObservableProperty]
    public partial string TitleText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DescriptionText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial RoomType? SelectedRoomType { get; set; }

    [ObservableProperty]
    public partial Furnishing SelectedFurnishing { get; set; } = Furnishing.Unfurnished;

    [ObservableProperty]
    public partial string RentText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DepositText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string AreaText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial int MaxOccupants { get; set; }

    [ObservableProperty]
    public partial DateOnly? AvailableFrom { get; set; }

    public DateTime? AvailableFromDate
    {
        get => AvailableFrom?.ToDateTime(TimeOnly.MinValue);
        set => AvailableFrom = value is { } date ? DateOnly.FromDateTime(date) : null;
    }

    public bool HasAvailableFrom => AvailableFrom.HasValue;
    public string AvailableFromText => AvailableFrom is { } date
        ? CultureFormatting.FormatDate(date, Culture)
        : GetString("ListingEditor_Details_AvailableFromNone");

    public int TitleLength => (TitleText ?? string.Empty).Trim().Length;
    public string TitleCounterText => string.Format(Culture, "{0}/{1}", TitleLength, Room.TitleMaxLength);
    public string DescriptionCounterText => string.Format(
        Culture, "{0}/{1}", (DescriptionText ?? string.Empty).Trim().Length, Room.DescriptionMaxLength);
    public string MaxOccupantsText => MaxOccupants > 0
        ? MaxOccupants.ToString(Culture)
        : GetString("ListingEditor_Details_OccupantsUnlimited");
    public DateTime MaximumAvailableFromDate => _timeProvider.GetUtcNow().UtcDateTime.Date.AddYears(2);

    public string TitleLabelText => GetString("ListingEditor_Details_Title");
    public string TitlePlaceholderText => GetString("ListingEditor_Details_TitlePlaceholder");
    public string RoomTypeLabelText => GetString("ListingEditor_Details_RoomType");
    public string FurnishingLabelText => GetString("ListingEditor_Details_Furnishing");
    public string RentLabelText => GetString("ListingEditor_Details_Rent");
    public string RentPlaceholderText => GetString("ListingEditor_Details_RentPlaceholder");
    public string DepositLabelText => GetString("ListingEditor_Details_Deposit");
    public string DepositPlaceholderText => GetString("ListingEditor_Details_DepositPlaceholder");
    public string AreaLabelText => GetString("ListingEditor_Details_Area");
    public string AreaPlaceholderText => GetString("ListingEditor_Details_AreaPlaceholder");
    public string OccupantsLabelText => GetString("ListingEditor_Details_Occupants");
    public string AvailableFromLabelText => GetString("ListingEditor_Details_AvailableFrom");
    public string ClearDateText => GetString("ListingEditor_Details_ClearDate");
    public string DescriptionLabelText => GetString("ListingEditor_Details_Description");
    public string DescriptionPlaceholderText => GetString("ListingEditor_Details_DescriptionPlaceholder");

    // ----- Location fields --------------------------------------------------------------------------

    [ObservableProperty]
    public partial string AddressLine { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Ward { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string District { get; set; } = ListingEditorFormState.DefaultDistrict;

    [ObservableProperty]
    public partial double? PinLatitude { get; set; }

    [ObservableProperty]
    public partial double? PinLongitude { get; set; }

    [ObservableProperty]
    public partial bool HasConfirmedPin { get; set; }

    [ObservableProperty]
    public partial bool IsAddressPickerOpen { get; set; }

    [ObservableProperty]
    public partial AddressLevel AddressPickerLevel { get; set; } = AddressLevel.Province;

    [ObservableProperty]
    public partial string AddressPickerSearchText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<AddressPickerOption> AddressPickerOptions { get; set; } = [];

    [ObservableProperty]
    public partial ViewState AddressPickerState { get; set; } = ViewState.Content;

    [ObservableProperty]
    public partial string AddressPickerErrorMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool CanClearAddressPicker { get; set; }

    public string ProvinceLabelText => GetString("ListingEditor_Location_Province");
    public string ProvincePlaceholderText => GetString("ListingEditor_Location_ProvincePlaceholder");
    public string HamletLabelText => GetString("ListingEditor_Location_Hamlet");
    public string HamletPlaceholderText => GetString("ListingEditor_Location_HamletPlaceholder");
    public string ReselectAreaHintText => GetString("ListingEditor_Location_ReselectArea");

    public string AddressPickerTitle => AddressPickerLevel switch
    {
        AddressLevel.Ward => GetString("ListingEditor_AddressPicker_TitleWard"),
        AddressLevel.Hamlet => GetString("ListingEditor_AddressPicker_TitleHamlet"),
        _ => GetString("ListingEditor_AddressPicker_TitleProvince")
    };

    public string ProvinceValueText => AddressSelection.SelectedProvinceName
        ?? (Form.ProvinceName ?? string.Empty).Trim();
    public string WardValueText => AddressSelection.SelectedWardName
        ?? ((string.IsNullOrWhiteSpace(Form.WardName) ? Form.Ward : Form.WardName) ?? string.Empty).Trim();
    public string HamletValueText => AddressSelection.SelectedHamletName
        ?? (Form.HamletName ?? string.Empty).Trim();

    public bool CanOpenWardPicker => AddressSelection.SelectedProvince is not null;
    public bool CanOpenHamletPicker => AddressSelection.SelectedWard is not null;

    /// <summary>ADD-12: a draft with an address but no ward id asks the landlord to pick the area again.</summary>
    public bool ShowAreaReselectHint => _legacyAddressReselect && string.IsNullOrWhiteSpace(Form.WardId);

    public bool HasPendingPin => PinLatitude.HasValue && PinLongitude.HasValue;

    public bool CanConfirmPin => HasPendingPin && !HasConfirmedPin;

    public string PinStateText => HasConfirmedPin
        ? GetString("ListingEditor_Location_PinConfirmed")
        : GetString("ListingEditor_Location_PinHint");

    public string LocationDistanceHintText => GetString("ListingEditor_Location_DistanceHint");
    public string PlacePinAtCenterText => GetString("ListingEditor_Location_PlacePinAtCenter");
    public string ConfirmPinText => GetString("ListingEditor_Location_ConfirmPin");
    public string AddressLabelText => GetString("ListingEditor_Location_Address");
    public string AddressPlaceholderText => GetString("ListingEditor_Location_AddressPlaceholder");
    public string WardLabelText => GetString("ListingEditor_Location_Ward");
    public string WardPlaceholderText => GetString("ListingEditor_Location_WardPlaceholder");
    public string DistrictLabelText => GetString("ListingEditor_Location_District");
    public string DistrictPlaceholderText => GetString("ListingEditor_Location_DistrictPlaceholder");
    public string PinHintText => GetString("ListingEditor_Location_PinHint");

    public string DistanceToCampusText
    {
        get
        {
            if (PinLatitude is not double latitude || PinLongitude is not double longitude)
            {
                return string.Empty;
            }

            var distanceKm = HaversineDistanceCalculator.CalculateDistanceKm(
                latitude, longitude, _campusPosition.Latitude, _campusPosition.Longitude);
            if (!double.IsFinite(distanceKm))
            {
                return string.Empty;
            }

            var distance = CultureFormatting.FormatDistance(distanceKm * 1000.0, Culture);
            return string.Format(Culture, GetString("ListingEditor_Location_DistanceToCampus"), distance, _campusName);
        }
    }

    // ----- Amenities, costs and safety --------------------------------------------------------------

    [ObservableProperty]
    public partial string ElectricityText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string WaterText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string InternetText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ParkingText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string OtherFeesNote { get; set; } = string.Empty;

    [ObservableProperty]
    public partial WaterPriceUnit SelectedWaterUnit { get; set; } = WaterPriceUnit.Included;

    public string AmenitiesTitleText => GetString("ListingEditor_Amenities_Title");
    public string AmenitiesHintText => GetString("ListingEditor_Amenities_Hint");
    public string SafetyTitleText => GetString("ListingEditor_Safety_Title");
    public string SafetyHintText => GetString("ListingEditor_Safety_Hint");
    public string CostsTitleText => GetString("ListingEditor_Costs_Title");
    public string ElectricityLabelText => GetString("ListingEditor_Costs_Electricity");
    public string WaterLabelText => GetString("ListingEditor_Costs_Water");
    public string WaterUnitLabelText => GetString("ListingEditor_Costs_WaterUnit");
    public string InternetLabelText => GetString("ListingEditor_Costs_Internet");
    public string ParkingLabelText => GetString("ListingEditor_Costs_Parking");
    public string OtherFeesLabelText => GetString("ListingEditor_Costs_OtherFees");
    public string OtherFeesPlaceholderText => GetString("ListingEditor_Costs_OtherFeesPlaceholder");
    public string EstimatedTotalLabelText => GetString("ListingEditor_Costs_EstimatedTotal");
    public string EstimatedTotalHintText => GetString("ListingEditor_Costs_EstimatedHint");
    public string HouseRulesNoteText => GetString("ListingEditor_Amenities_HouseRulesNote");

    public string EstimatedMonthlyTotalText
    {
        get
        {
            var total = ListingNumberAndCostHelper.EstimateMonthlyTotal(Form);
            return total is long amount
                ? string.Format(Culture, GetString("RoomDetail_EstimatedMonthlyFormat"), CultureFormatting.FormatCurrency(amount, Culture))
                : string.Empty;
        }
    }

    // ----- Photos -----------------------------------------------------------------------------------

    public int StandardPhotoCount => Photos.Count(photo => photo.Kind == PhotoKind.Standard);
    public int PanoramaPhotoCount => Photos.Count(photo => photo.Kind == PhotoKind.Panorama);
    public bool HasPhotosError => !string.IsNullOrWhiteSpace(PhotosErrorMessage);

    public string PhotosTitleText => GetString("ListingEditor_Photos_Add");
    public string PhotosAddHintText => GetString("ListingEditor_Photos_AddHint");
    public string PhotosMinHintText => GetString("ListingEditor_Photos_MinHint");
    public string PhotosLimitHintText => GetString("ListingEditor_Photos_LimitHint");
    public string CoverBadgeText => GetString("ListingEditor_Photos_Cover");
    public string PanoramaBadgeText => GetString("ListingEditor_Photos_360");
    public string PhotoSheetTitleText => GetString("ListingEditor_Photos_SheetTitle");
    public string SetCoverText => GetString("ListingEditor_Photos_SetCover");
    public string MarkPanoramaText => GetString("ListingEditor_Photos_Mark360");
    public string UnmarkPanoramaText => GetString("ListingEditor_Photos_Unmark360");
    public string MovePhotoLeftText => GetString("ListingEditor_Photos_MoveLeft");
    public string MovePhotoRightText => GetString("ListingEditor_Photos_MoveRight");
    public string DeletePhotoText => GetString("ListingEditor_Photos_Delete");

    public string PhotoCounterText => string.Format(
        Culture,
        GetString("ListingEditor_Photos_Counter"),
        Math.Min(StandardPhotoCount, PhotoFileRules.MinStandardPhotos),
        PhotoFileRules.MinStandardPhotos);

    public bool CanAddMorePhotos => CanUpload &&
        StandardPhotoCount < PhotoFileRules.MaxStandardPhotos &&
        Photos.Count < PhotoFileRules.MaxStandardPhotos + PhotoFileRules.MaxPanoramaPhotos;

    // ----- Review -----------------------------------------------------------------------------------

    public string ReviewTitleText => GetString("ListingEditor_Review_Title");
    public string ReviewPhotosLabel => GetString("ListingEditor_Review_Photos");
    public string ReviewDetailsLabel => GetString("ListingEditor_Review_Details");
    public string ReviewLocationLabel => GetString("ListingEditor_Review_Location");
    public string ReviewAmenitiesLabel => GetString("ListingEditor_Review_Amenities");
    public string ReviewSubmitHintText => GetString("ListingEditor_Review_SubmitHint");
    public string ReviewStatusPendingText => GetString("ListingEditor_Review_StatusPending");
    public string EditText => GetString("ListingEditor_Edit");
    public string DoneText => GetString("ListingEditor_Done");
    public string CloseText => GetString("ListingEditor_Close");
    public string BackText => GetString("ListingEditor_Back");
    public string SuccessTitleText => GetString("ListingEditor_Success_Title");
    public string SuccessMessageText => GetString("ListingEditor_Success_Message");

    public string ReviewTitleValue => (TitleText ?? string.Empty).Trim();
    public string ReviewRentValue => Form.MonthlyRentVnd is long rent
        ? CultureFormatting.FormatCurrency(rent, Culture) : string.Empty;
    public string ReviewDepositValue => Form.DepositVnd is long deposit
        ? CultureFormatting.FormatCurrency(deposit, Culture) : string.Empty;
    public string ReviewAreaValue => Form.AreaM2 is double area
        ? CultureFormatting.FormatArea(area, Culture) : string.Empty;
    public string ReviewRoomTypeValue => SelectedRoomType is RoomType roomType
        ? GetString(RoomTypeOption.All.First(option => option.Value == roomType).LabelKey) : string.Empty;
    public string ReviewFurnishingValue => SelectedFurnishing switch
    {
        Furnishing.Basic => GetString("Furnishing_Partial"),
        Furnishing.Full => GetString("Furnishing_Full"),
        _ => GetString("Furnishing_None")
    };
    /// <summary>BR-ADDR-04: AddressLine, Hamlet, Ward, Province; legacy Ward/District only as fallbacks.</summary>
    public string ReviewAddressValue => string.Join(", ",
        new[]
        {
            AddressLine,
            Form.HamletName,
            string.IsNullOrWhiteSpace(Form.WardName) ? Ward : Form.WardName,
            string.IsNullOrWhiteSpace(Form.ProvinceName) ? District : Form.ProvinceName
        }.Select(part => (part ?? string.Empty).Trim())
            .Where(part => part.Length > 0));
    public string ReviewPhotoSummaryValue => string.Format(
        Culture, GetString("ListingEditor_Review_PhotoSummary"), StandardPhotoCount, PanoramaPhotoCount);
    public string ReviewAmenitiesValue => string.Join(", ",
        Amenities.Where(item => item.IsSelected).Select(item => GetString(item.LabelKey)));
    public string ReviewSafetyValue => string.Join(", ",
        SafetyFeatures.Where(item => item.IsSelected).Select(item => GetString(item.LabelKey)));
    public string ReviewCostsValue => string.Join(" · ", new[]
    {
        Form.ElectricityPriceVndPerKwh is long electricity
            ? $"{GetString("ListingEditor_Costs_Electricity")}: {CultureFormatting.FormatCurrency(electricity, Culture)}" : null,
        Form.WaterPriceVnd is long water
            ? $"{GetString("ListingEditor_Costs_Water")}: {CultureFormatting.FormatCurrency(water, Culture)}" : null,
        Form.InternetFeeVnd is long internet
            ? $"{GetString("ListingEditor_Costs_Internet")}: {CultureFormatting.FormatCurrency(internet, Culture)}" : null,
        Form.ParkingFeeVnd is long parking
            ? $"{GetString("ListingEditor_Costs_Parking")}: {CultureFormatting.FormatCurrency(parking, Culture)}" : null,
        string.IsNullOrWhiteSpace(OtherFeesNote) ? null : OtherFeesNote.Trim()
    }.Where(part => !string.IsNullOrWhiteSpace(part)));
    public string ReviewEstimatedTotalValue => EstimatedMonthlyTotalText;

    /// <summary>L1 / Guide §3.5: the review repeats every detail, with explicit "Not set"/"Unlimited" states.</summary>
    public string ReviewDescriptionValue => string.IsNullOrWhiteSpace(DescriptionText)
        ? GetString("ListingEditor_Details_AvailableFromNone")
        : DescriptionText.Trim();
    public string ReviewOccupantsValue => MaxOccupantsText;
    public string ReviewAvailableFromValue => AvailableFromText;
    public string? ReviewCoverPhotoPath =>
        (Photos.FirstOrDefault(photo => photo.IsCover) ?? Photos.FirstOrDefault())?.LocalFilePath;
    public bool HasReviewCoverPhoto => !string.IsNullOrWhiteSpace(ReviewCoverPhotoPath);

    // ----- Live money formatting (ui-ux-spec §6) ----------------------------------------------------

    public string RentDisplay => Form.MonthlyRentVnd is long rent
        ? CultureFormatting.FormatCurrency(rent, Culture) : string.Empty;
    public string DepositDisplay => Form.DepositVnd is long deposit
        ? CultureFormatting.FormatCurrency(deposit, Culture) : string.Empty;
    public string ElectricityDisplay => Form.ElectricityPriceVndPerKwh is long electricity
        ? CultureFormatting.FormatCurrency(electricity, Culture) : string.Empty;
    public string WaterDisplay => Form.WaterPriceVnd is long water
        ? CultureFormatting.FormatCurrency(water, Culture) : string.Empty;
    public string InternetDisplay => Form.InternetFeeVnd is long internet
        ? CultureFormatting.FormatCurrency(internet, Culture) : string.Empty;
    public string ParkingDisplay => Form.ParkingFeeVnd is long parking
        ? CultureFormatting.FormatCurrency(parking, Culture) : string.Empty;

    // ----- Field errors -----------------------------------------------------------------------------

    /// <summary>M1: photo errors live in the photos banner; every other field lives in <see cref="_errors"/>.</summary>
    public bool HasErrors => _errors.Count > 0 || HasPhotosError;

    public string TitleError => GetErrorText(ListingFormFields.Title);
    public string RoomTypeError => GetErrorText(ListingFormFields.RoomType);
    public string RentError => GetErrorText(ListingFormFields.MonthlyRentVnd);
    public string DepositError => GetErrorText(ListingFormFields.DepositVnd);
    public string AreaError => GetErrorText(ListingFormFields.AreaM2);
    public string OccupantsError => GetErrorText(ListingFormFields.MaxOccupants);
    public string DescriptionError => GetErrorText(ListingFormFields.Description);
    public string AddressError => GetErrorText(ListingFormFields.AddressLine);
    public string WardError => GetErrorText(ListingFormFields.WardId);
    public string ProvinceError => GetErrorText(ListingFormFields.ProvinceId);
    public string HamletError => GetErrorText(ListingFormFields.HamletId);
    public string DistrictError => GetErrorText(ListingFormFields.District);
    public string PinError => GetErrorText(ListingFormFields.Location);
    public string ElectricityError => GetErrorText(ListingFormFields.ElectricityPriceVndPerKwh);
    public string WaterError => GetErrorText(ListingFormFields.WaterPriceVnd);
    public string WaterUnitError => GetErrorText(ListingFormFields.WaterPriceUnit);
    public string InternetFeeError => GetErrorText(ListingFormFields.InternetFeeVnd);
    public string ParkingFeeError => GetErrorText(ListingFormFields.ParkingFeeVnd);
    public string OtherFeesError => GetErrorText(ListingFormFields.OtherFeesNote);

    public bool HasSubmitError => !string.IsNullOrWhiteSpace(SubmitErrorMessage);

    public bool HasRoomTypeError => !string.IsNullOrWhiteSpace(RoomTypeError);
    public bool HasOccupantsError => !string.IsNullOrWhiteSpace(OccupantsError);
    public bool HasPinError => !string.IsNullOrWhiteSpace(PinError);
    public bool HasWaterUnitError => !string.IsNullOrWhiteSpace(WaterUnitError);

    /// <summary>True when the review step may send: access, every rule and every upload are settled.</summary>
    public bool CanSubmit => IsReviewStep && CanUpload && !IsSubmitting && !IsSubmitted && ValidateAll().IsValid;

    // ----- Initialization, access and draft ---------------------------------------------------------

    [RelayCommand]
    public async Task InitializeAsync()
    {
        AccessState = ListingEditorAccessState.Checking;

        if (!await _sessionStore.HasValidTokenAsync())
        {
            AccessState = ListingEditorAccessState.Guest;
            return;
        }

        var profile = await _sessionStore.GetCachedUserProfileAsync();
        if (profile is null)
        {
            AccessState = ListingEditorAccessState.Guest;
            return;
        }

        // BR-AUTH-03: only a landlord may post, and only a verified one may upload and submit.
        if (!string.Equals(profile.Role, nameof(UserRole.Landlord), StringComparison.OrdinalIgnoreCase))
        {
            AccessState = ListingEditorAccessState.ForbiddenRole;
            return;
        }

        _userId = profile.Id;
        AccessState = profile.IsVerified
            ? ListingEditorAccessState.Ready
            : ListingEditorAccessState.UnverifiedLandlord;

        await ApplyCampusAsync();

        if (!_initialized)
        {
            _initialized = true;
            await LoadDraftAsync();
        }
    }

    private async Task ApplyCampusAsync()
    {
        try
        {
            var campuses = await _campusSelection.GetCampusesAsync();
            var campus = campuses.FirstOrDefault(c =>
                             string.Equals(c.Id, _campusSelection.SelectedCampusId, StringComparison.Ordinal))
                         ?? campuses.FirstOrDefault();
            if (campus is not null)
            {
                _campusPosition = new GeoPoint(campus.Latitude, campus.Longitude);
                _campusName = string.IsNullOrWhiteSpace(campus.ShortName) ? campus.Name : campus.ShortName;
            }
        }
        catch (Exception)
        {
            // Offline: the map still opens at the default ICTU position.
        }

        Scene = Scene with { Campus = new MapMarker(_campusPosition, _campusName) };
    }

    private async Task LoadDraftAsync()
    {
        if (_userId is null)
        {
            return;
        }

        _pendingDraft = await _draftStore.LoadAsync(_userId);
        HasDraftToRestore = _pendingDraft is not null;
    }

    [RelayCommand]
    private async Task RestoreDraftAsync()
    {
        if (_pendingDraft is not { } draft)
        {
            return;
        }

        _pendingDraft = null;
        HasDraftToRestore = false;
        ApplyDraft(draft);

        if (CurrentStep == ListingEditorStep.Location)
        {
            await EnsureAddressCatalogAsync();
        }
    }

    [RelayCommand]
    private async Task DiscardDraftAsync()
    {
        _pendingDraft = null;
        HasDraftToRestore = false;
        if (_userId is not null)
        {
            await _draftStore.DeleteAsync(_userId);
        }
    }

    /// <summary>L3a: the first edit wins; a stale restore prompt must never overwrite newer values.</summary>
    private void DismissDraftPrompt()
    {
        if (_pendingDraft is null && !HasDraftToRestore)
        {
            return;
        }

        _pendingDraft = null;
        HasDraftToRestore = false;
    }

    private void ApplyDraft(ListingDraftModel draft)
    {
        _suppressDraftSave = true;
        try
        {
            Form = draft.Form ?? new ListingEditorFormState();
            _legacyAddressReselect = string.IsNullOrEmpty(Form.ProvinceId) && HasLegacyAddress(Form);
            PushFormToBindings(Form);

            // MAP-09: restore the settled camera with a fresh version so the map applies it once.
            if (draft.Camera is { } camera)
            {
                Camera = camera with { Version = ++_cameraVersion };
            }

            Photos.Clear();
            foreach (var entry in draft.Photos.OrderBy(photo => photo.DisplayOrder))
            {
                var item = new ListingPhotoItem
                {
                    LocalId = string.IsNullOrWhiteSpace(entry.LocalId) ? Guid.NewGuid().ToString("N") : entry.LocalId,
                    LocalFilePath = entry.StoredFilePath,
                    FileName = entry.FileName,
                    ContentType = entry.ContentType,
                    SizeBytes = entry.SizeBytes,
                    Width = entry.Width,
                    Height = entry.Height,
                    Kind = Enum.IsDefined(entry.Kind) ? entry.Kind : PhotoKind.Standard,
                    UploadedPhotoId = entry.UploadedPhotoId,
                    UploadedAtUtc = entry.UploadedAtUtc,
                    IsCover = entry.IsCover
                };

                item.UploadStatus = entry.UploadedPhotoId is null
                    ? PhotoUploadStatus.Queued
                    : entry.UploadedAtUtc is DateTime uploadedAt && FileListingDraftStore.IsUploadExpired(uploadedAt, UtcNow)
                        ? PhotoUploadStatus.Expired
                        : PhotoUploadStatus.Uploaded;
                WatchPhoto(item);
                Photos.Add(item);
            }

            EnsureCover();
            GoToStep(draft.Step is ListingEditorStep.Submitted ? ListingEditorStep.Review : draft.Step);

            // BR-MED-03: an upload older than 23.5 h is replaced from the local copy.
            foreach (var item in Photos.Where(item => item.UploadStatus is PhotoUploadStatus.Queued or PhotoUploadStatus.Expired))
            {
                QueueUpload(item);
            }
        }
        finally
        {
            _suppressDraftSave = false;
        }
    }

    private void PushFormToBindings(ListingEditorFormState form)
    {
        _syncingFields = true;
        try
        {
            SelectedWaterUnit = form.WaterPriceUnit;
            SelectedRoomType = form.RoomType;
            SelectedFurnishing = form.Furnishing;
            TitleText = form.TitleText;
            DescriptionText = form.DescriptionText;
            RentText = form.RentText;
            DepositText = form.DepositText;
            AreaText = form.AreaText;
            MaxOccupants = form.MaxOccupants ?? 0;
            AvailableFrom = form.AvailableFrom;
            AddressLine = form.AddressLine;
            Ward = form.Ward;
            District = form.District;
            // Read both first: the latitude setter syncs Form and would clobber a not-yet-restored longitude.
            var latitude = form.Latitude;
            var longitude = form.Longitude;
            PinLatitude = latitude;
            PinLongitude = longitude;
            HasConfirmedPin = form.HasConfirmedPin;
            ElectricityText = form.ElectricityText;
            WaterText = form.WaterText;
            InternetText = form.InternetText;
            ParkingText = form.ParkingText;
            OtherFeesNote = form.OtherFeesNote;

            foreach (var item in Amenities)
            {
                item.IsSelected = form.Amenities.Contains(item.Value);
            }

            foreach (var item in SafetyFeatures)
            {
                item.IsSelected = form.SafetyFeatures.Contains(item.Value);
            }
        }
        finally
        {
            _syncingFields = false;
        }

        UpdateLocationScene();
        NotifyAddressProperties();
    }

    // ----- Draft persistence ------------------------------------------------------------------------

    public async Task SaveDraftAsync()
    {
        if (_suppressDraftSave || _userId is null || IsSubmitting || IsSubmitted ||
            AccessState is not (ListingEditorAccessState.Ready or ListingEditorAccessState.UnverifiedLandlord))
        {
            return;
        }

        try
        {
            await _draftStore.SaveAsync(_userId, BuildDraft());
            LastDraftSavedAtUtc = UtcNow;
            OnPropertyChanged(nameof(IsDraftSavedVisible));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A failed autosave never interrupts the form.
        }
    }

    private void ScheduleDraftSave()
    {
        if (_suppressDraftSave || _userId is null || _disposed)
        {
            return;
        }

        _draftDebounce?.Cancel();
        _draftDebounce?.Dispose();
        var source = new CancellationTokenSource();
        _draftDebounce = source;
        _ = SaveDraftAfterDelayAsync(source.Token);
    }

    private async Task SaveDraftAfterDelayAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(DraftSaveDelay, cancellationToken).ConfigureAwait(true);
            await SaveDraftAsync();
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer edit.
        }
    }

    private ListingDraftModel BuildDraft() => new()
    {
        Step = CurrentStep == ListingEditorStep.Submitted ? ListingEditorStep.Review : CurrentStep,
        Form = Form,
        Photos = Photos.Select((photo, index) => new ListingDraftPhotoEntry
        {
            LocalId = photo.LocalId,
            StoredFilePath = photo.LocalFilePath,
            FileName = photo.FileName,
            ContentType = photo.ContentType,
            SizeBytes = photo.SizeBytes,
            Width = photo.Width,
            Height = photo.Height,
            Kind = photo.Kind,
            UploadedPhotoId = photo.UploadedPhotoId,
            UploadedAtUtc = photo.UploadedAtUtc,
            IsCover = photo.IsCover,
            DisplayOrder = index
        }).ToList(),
        Camera = BuildDraftCamera()
    };

    /// <summary>MAP-09: the settled viewport is the truthful camera; otherwise keep the current request.</summary>
    private MapCamera? BuildDraftCamera() =>
        _viewport is { } viewport
            ? new MapCamera(viewport.Center, MapGeometry.WidthMeters(viewport), _cameraVersion)
            : Camera;

    // ----- Wizard navigation ------------------------------------------------------------------------

    [RelayCommand]
    private async Task ContinueAsync()
    {
        if (IsSubmitting || IsSubmittedStep || !IsInputStep)
        {
            return;
        }

        var result = ValidateStep(CurrentStep);
        ApplyErrors(result);
        if (!result.IsValid)
        {
            return;
        }

        await SaveDraftAsync();

        if (_editingFromReview)
        {
            _editingFromReview = false;
            GoToStep(ListingEditorStep.Review);
            return;
        }

        GoToStep(CurrentStep switch
        {
            ListingEditorStep.Photos => ListingEditorStep.Details,
            ListingEditorStep.Details => ListingEditorStep.Location,
            ListingEditorStep.Location => ListingEditorStep.Amenities,
            _ => ListingEditorStep.Review
        });

        if (CurrentStep == ListingEditorStep.Location)
        {
            await EnsureAddressCatalogAsync();
        }
    }

    [RelayCommand]
    private async Task BackAsync()
    {
        if (IsSubmitting || IsSubmittedStep)
        {
            return;
        }

        if (_editingFromReview)
        {
            _editingFromReview = false;
            GoToStep(ListingEditorStep.Review);
            return;
        }

        if (CurrentStep == ListingEditorStep.Photos)
        {
            await CloseAsync();
            return;
        }

        await SaveDraftAsync();
        GoToStep(CurrentStep switch
        {
            ListingEditorStep.Details => ListingEditorStep.Photos,
            ListingEditorStep.Location => ListingEditorStep.Details,
            ListingEditorStep.Amenities => ListingEditorStep.Location,
            _ => ListingEditorStep.Amenities
        });

        if (CurrentStep == ListingEditorStep.Location)
        {
            await EnsureAddressCatalogAsync();
        }
    }

    [RelayCommand]
    private async Task EditStepAsync(ListingEditorStep step)
    {
        if (IsSubmitting || IsSubmittedStep || step is ListingEditorStep.Review or ListingEditorStep.Submitted)
        {
            return;
        }

        _editingFromReview = true;
        GoToStep(step);

        if (step == ListingEditorStep.Location)
        {
            await EnsureAddressCatalogAsync();
        }
    }

    private void GoToStep(ListingEditorStep step)
    {
        ClearErrors();
        CurrentStep = step;

        if (step == ListingEditorStep.Location && Camera is null)
        {
            EnsureLocationCamera();
        }

        ScheduleDraftSave();
    }

    private void EnsureLocationCamera()
    {
        if (HasPendingPin)
        {
            MoveCamera(new GeoPoint(PinLatitude!.Value, PinLongitude!.Value), PinViewWidthMeters);
        }
        else
        {
            MoveCamera(_campusPosition, CampusViewWidthMeters);
        }
    }

    private void UpdateLocationScene()
    {
        if (TryCreatePin(out var pin))
        {
            Scene = Scene with { DroppedPin = new MapMarker(pin, GetString("ListingEditor_PinLabel")), CanDragDroppedPin = true };
        }
        else
        {
            Scene = Scene with { DroppedPin = null, CanDragDroppedPin = false };
        }
    }

    private bool TryCreatePin(out GeoPoint pin)
    {
        pin = DefaultCampusPosition;
        if (PinLatitude is not double latitude || PinLongitude is not double longitude ||
            !double.IsFinite(latitude) || latitude is < -90.0 or > 90.0 ||
            !double.IsFinite(longitude) || longitude is < -180.0 or > 180.0)
        {
            return false;
        }

        pin = new GeoPoint(latitude, longitude);
        return true;
    }

    [RelayCommand]
    private async Task CloseAsync()
    {
        await SaveDraftAsync();
        await _navigation.GoBackAsync();
    }

    [RelayCommand]
    private async Task SignInAsync()
    {
        if (await _navigation.RequireSignInAsync(AppRoutes.ListingEditor))
        {
            await InitializeAsync();
        }
    }

    [RelayCommand]
    private Task DoneAsync() => _navigation.GoToTabAsync(AppRoutes.MyListings);

    // ----- Details field handlers -------------------------------------------------------------------

    partial void OnTitleTextChanged(string value)
    {
        Form.TitleText = value ?? string.Empty;
        ClearFieldError(ListingFormFields.Title);
        OnPropertyChanged(nameof(TitleLength));
        OnPropertyChanged(nameof(TitleCounterText));
        OnPropertyChanged(nameof(ReviewTitleValue));
        FormChanged();
    }

    partial void OnDescriptionTextChanged(string value)
    {
        Form.DescriptionText = value ?? string.Empty;
        ClearFieldError(ListingFormFields.Description);
        OnPropertyChanged(nameof(DescriptionCounterText));
        OnPropertyChanged(nameof(ReviewDescriptionValue));
        FormChanged();
    }

    partial void OnSelectedRoomTypeChanged(RoomType? value)
    {
        Form.RoomType = value;
        foreach (var option in RoomTypes)
        {
            option.IsSelected = value == option.Value;
        }

        ClearFieldError(ListingFormFields.RoomType);
        OnPropertyChanged(nameof(ReviewRoomTypeValue));
        FormChanged();
    }

    partial void OnSelectedFurnishingChanged(Furnishing value)
    {
        Form.Furnishing = value;
        foreach (var option in Furnishings)
        {
            option.IsSelected = value == option.Value;
        }

        OnPropertyChanged(nameof(ReviewFurnishingValue));
        FormChanged();
    }

    partial void OnRentTextChanged(string value)
    {
        Form.RentText = value ?? string.Empty;
        Form.MonthlyRentVnd = ListingNumberAndCostHelper.TryParseVnd(value, Culture, out var rent) ? rent : null;
        ClearFieldError(ListingFormFields.MonthlyRentVnd);
        // The deposit limit is 3 × rent, so its error is re-evaluated as well.
        ClearFieldError(ListingFormFields.DepositVnd);
        OnPropertyChanged(nameof(RentDisplay));
        EstimateChanged();
        FormChanged();
    }

    partial void OnDepositTextChanged(string value)
    {
        Form.DepositText = value ?? string.Empty;
        Form.DepositVnd = ListingNumberAndCostHelper.TryParseVnd(value, Culture, out var deposit) ? deposit : null;
        ClearFieldError(ListingFormFields.DepositVnd);
        OnPropertyChanged(nameof(DepositDisplay));
        OnPropertyChanged(nameof(ReviewDepositValue));
        FormChanged();
    }

    partial void OnAreaTextChanged(string value)
    {
        Form.AreaText = value ?? string.Empty;
        Form.AreaM2 = ListingNumberAndCostHelper.TryParseArea(value, Culture, out var area) ? area : null;
        ClearFieldError(ListingFormFields.AreaM2);
        OnPropertyChanged(nameof(ReviewAreaValue));
        FormChanged();
    }

    partial void OnMaxOccupantsChanged(int value)
    {
        Form.MaxOccupants = value <= 0 ? null : value;
        ClearFieldError(ListingFormFields.MaxOccupants);
        OnPropertyChanged(nameof(MaxOccupantsText));
        OnPropertyChanged(nameof(ReviewOccupantsValue));
        FormChanged();
    }

    partial void OnAvailableFromChanged(DateOnly? value)
    {
        Form.AvailableFrom = value;
        OnPropertyChanged(nameof(AvailableFromDate));
        OnPropertyChanged(nameof(AvailableFromText));
        OnPropertyChanged(nameof(HasAvailableFrom));
        OnPropertyChanged(nameof(ReviewAvailableFromValue));
        FormChanged();
    }

    [RelayCommand]
    private void IncreaseOccupants() => MaxOccupants = Math.Min(MaxOccupants + 1, ListingFormValidator.MaxOccupantsAllowed);

    [RelayCommand]
    private void DecreaseOccupants() => MaxOccupants = Math.Max(MaxOccupants - 1, 0);

    [RelayCommand]
    private void ClearAvailableFrom() => AvailableFrom = null;

    // ----- Location field handlers ------------------------------------------------------------------

    partial void OnAddressLineChanged(string value)
    {
        Form.AddressLine = value ?? string.Empty;
        ClearFieldError(ListingFormFields.AddressLine);
        OnPropertyChanged(nameof(ReviewAddressValue));
        FormChanged();
    }

    partial void OnWardChanged(string value)
    {
        Form.Ward = value ?? string.Empty;
        ClearFieldError(ListingFormFields.Ward);
        OnPropertyChanged(nameof(ReviewAddressValue));
        FormChanged();
    }

    partial void OnDistrictChanged(string value)
    {
        Form.District = value ?? string.Empty;
        ClearFieldError(ListingFormFields.District);
        OnPropertyChanged(nameof(ReviewAddressValue));
        FormChanged();
    }

    partial void OnHasConfirmedPinChanged(bool value)
    {
        Form.HasConfirmedPin = value;
        ClearFieldError(ListingFormFields.Location);
        OnPropertyChanged(nameof(CanConfirmPin));
        OnPropertyChanged(nameof(PinStateText));
        FormChanged();
    }

    partial void OnPinLatitudeChanged(double? value) => OnPinPositionChanged();

    partial void OnPinLongitudeChanged(double? value) => OnPinPositionChanged();

    private void OnPinPositionChanged()
    {
        Form.Latitude = PinLatitude;
        Form.Longitude = PinLongitude;
        OnPropertyChanged(nameof(HasPendingPin));
        OnPropertyChanged(nameof(CanConfirmPin));
        OnPropertyChanged(nameof(DistanceToCampusText));
        UpdateLocationScene();
        FormChanged();
    }

    [RelayCommand]
    private void TapMap(MapTap? tap)
    {
        if (tap is null || !IsLocationStep)
        {
            return;
        }

        SetPin(tap.Position);
    }

    [RelayCommand]
    private void MoveDroppedPin(GeoPoint? move)
    {
        if (move is null)
        {
            return;
        }

        SetPin(move);
    }

    [RelayCommand]
    private void ViewportChanged(MapViewport? viewport)
    {
        if (viewport is not null)
        {
            _viewport = viewport;
        }
    }

    [RelayCommand]
    private void PlacePinAtCenter()
    {
        if (_viewport is { } viewport)
        {
            SetPin(viewport.Center);
        }
    }

    [RelayCommand]
    private void ConfirmPin()
    {
        if (HasPendingPin)
        {
            HasConfirmedPin = true;
        }
    }

    private void SetPin(GeoPoint position)
    {
        // A moved pin is a new location: the landlord confirms it again.
        HasConfirmedPin = false;
        PinLatitude = position.Latitude;
        PinLongitude = position.Longitude;
    }

    private void MoveCamera(GeoPoint center, double widthMeters) =>
        Camera = new MapCamera(center, widthMeters, ++_cameraVersion);

    // ----- Address catalog selection (BR-ADDR-01..04, ADD-01..12) ----------------------------------

    /// <summary>Loads the catalog when the Location step opens and restores/auto-selects the province.</summary>
    private async Task EnsureAddressCatalogAsync()
    {
        var preserveLegacyText = ShouldPreserveLegacyText();

        if (HasCatalogSelection(Form))
        {
            await RestoreFormAddressAsync();
        }
        else
        {
            await AddressSelection.EnsureInitializedAsync();
        }

        // ADD-11 / H1: a failed or in-flight level load must not erase ids that the draft already restored.
        SyncFormWithController(preserveLegacyText, preserveOnLoadFailure: MustPreserveAddressSelection());
    }

    /// <summary>Restores the form's stored catalog ids without guessing a missing level (ADD-11, ADD-12).</summary>
    private Task RestoreFormAddressAsync() =>
        AddressSelection.RestoreAsync(new AddressRestoreSelection(
            Form.ProvinceId,
            Form.ProvinceName,
            Form.WardId,
            Form.WardName,
            Form.HamletId,
            Form.HamletName,
            Form.HamletKind));

    /// <summary>
    /// H1: an Error level is authoritative (genuine not-found may still clear) but an in-flight Loading level
    /// is not, so a superseded restore must never erase ids the draft already restored.
    /// </summary>
    private bool MustPreserveAddressSelection() =>
        AddressSelection.ProvinceState is AddressLoadState.Error or AddressLoadState.Loading ||
        AddressSelection.WardState is AddressLoadState.Error or AddressLoadState.Loading ||
        AddressSelection.HamletState is AddressLoadState.Error or AddressLoadState.Loading;

    [RelayCommand]
    private Task OpenProvincePickerAsync() => OpenAddressPickerAsync(AddressLevel.Province);

    [RelayCommand]
    private Task OpenWardPickerAsync() =>
        CanOpenWardPicker ? OpenAddressPickerAsync(AddressLevel.Ward) : Task.CompletedTask;

    [RelayCommand]
    private Task OpenHamletPickerAsync() =>
        CanOpenHamletPicker ? OpenAddressPickerAsync(AddressLevel.Hamlet) : Task.CompletedTask;

    private async Task OpenAddressPickerAsync(AddressLevel level)
    {
        AddressPickerLevel = level;
        AddressPickerSearchText = string.Empty;
        IsAddressPickerOpen = true;

        if (level == AddressLevel.Province && (HasCatalogSelection(Form) || !AddressSelection.IsInitialized))
        {
            AddressPickerState = ViewState.Loading;
            AddressPickerOptions = [];
            if (HasCatalogSelection(Form))
            {
                // ADD-11: reopening the picker after a failed load retries and reconnects the preserved ids.
                await RestoreFormAddressAsync();
            }
            else
            {
                await AddressSelection.EnsureInitializedAsync();
            }

            // Same H1 rule as EnsureAddressCatalogAsync: a failed or in-flight province load keeps restored children.
            SyncFormWithController(ShouldPreserveLegacyText(), preserveOnLoadFailure: MustPreserveAddressSelection());
        }
        else if (level == AddressLevel.Ward && CanOpenWardPicker &&
                 AddressSelection.WardState == AddressLoadState.Idle)
        {
            AddressPickerState = ViewState.Loading;
            await AddressSelection.RetryAsync(AddressLevel.Ward);
        }
        else if (level == AddressLevel.Hamlet && CanOpenHamletPicker &&
                 AddressSelection.HamletState == AddressLoadState.Idle)
        {
            AddressPickerState = ViewState.Loading;
            await AddressSelection.RetryAsync(AddressLevel.Hamlet);
        }

        RefreshAddressPickerOptions();
    }

    [RelayCommand]
    private void CloseAddressPicker() => IsAddressPickerOpen = false;

    [RelayCommand]
    private async Task SelectAddressPickerOptionAsync(AddressPickerOption? option)
    {
        if (option is null)
        {
            return;
        }

        switch (option.Level)
        {
            case AddressLevel.Province:
            {
                if (AddressSelection.Provinces.FirstOrDefault(p =>
                        string.Equals(p.ProvinceId, option.Id, StringComparison.Ordinal)) is not { } province)
                {
                    return;
                }

                // M1: a changed parent always drops its children, even when the new child list fails to load.
                var previousProvinceId = AddressSelection.SelectedProvince?.ProvinceId ?? Form.ProvinceId;
                await AddressSelection.SelectProvinceAsync(province);
                if (!string.Equals(
                        previousProvinceId, AddressSelection.SelectedProvince?.ProvinceId, StringComparison.Ordinal))
                {
                    ClearFormFrom(AddressLevel.Ward);
                }

                break;
            }
            case AddressLevel.Ward:
            {
                if (AddressSelection.Wards.FirstOrDefault(w =>
                        string.Equals(w.WardId, option.Id, StringComparison.Ordinal)) is not { } ward)
                {
                    return;
                }

                var previousWardId = AddressSelection.SelectedWard?.WardId ?? Form.WardId;
                await AddressSelection.SelectWardAsync(ward);
                if (!string.Equals(
                        previousWardId, AddressSelection.SelectedWard?.WardId, StringComparison.Ordinal))
                {
                    ClearFormFrom(AddressLevel.Hamlet);
                }

                break;
            }
            case AddressLevel.Hamlet:
                if (AddressSelection.Hamlets.FirstOrDefault(h =>
                        string.Equals(h.HamletId, option.Id, StringComparison.Ordinal)) is not { } hamlet)
                {
                    return;
                }

                AddressSelection.SelectHamlet(hamlet);
                break;
            default:
                return;
        }

        await ReconcileFormSelectionAsync();
        SyncFormWithController(preserveLegacyText: false);
        IsAddressPickerOpen = false;
    }

    /// <summary>
    /// Reconnects a preserved form child after its parent list finally loaded (only ids that exist in the
    /// freshly loaded list); a genuine parent change already cleared the form, so this is a no-op there.
    /// </summary>
    private async Task ReconcileFormSelectionAsync()
    {
        if (AddressSelection.SelectedProvince is not null &&
            AddressSelection.SelectedWard is null &&
            !string.IsNullOrEmpty(Form.WardId) &&
            AddressSelection.Wards.FirstOrDefault(ward =>
                string.Equals(ward.WardId, Form.WardId, StringComparison.Ordinal)) is { } matchingWard)
        {
            await AddressSelection.SelectWardAsync(matchingWard);
        }

        if (AddressSelection.SelectedWard is not null &&
            AddressSelection.SelectedHamlet is null &&
            !string.IsNullOrEmpty(Form.HamletId) &&
            AddressSelection.Hamlets.FirstOrDefault(hamlet =>
                string.Equals(hamlet.HamletId, Form.HamletId, StringComparison.Ordinal)) is { } matchingHamlet)
        {
            AddressSelection.SelectHamlet(matchingHamlet);
        }
    }

    [RelayCommand]
    private async Task RetryAddressPickerAsync()
    {
        // Show the sheet loading immediately instead of leaving the stale error visible (ADD-10).
        AddressPickerState = ViewState.Loading;
        AddressPickerErrorMessage = string.Empty;
        await AddressSelection.RetryAsync(AddressPickerLevel);
        await ReconcileSelectionAfterRetryAsync();
        NotifyAddressProperties();
        RefreshAddressPickerOptions();
    }

    /// <summary>
    /// ADD-10 / ADD-11 / H1: once a failed level finally loads, reconnect the selection the draft kept;
    /// a province load matches the preserved id, or auto-selects the only supported province.
    /// </summary>
    private async Task ReconcileSelectionAfterRetryAsync()
    {
        if (AddressPickerLevel == AddressLevel.Province &&
            AddressSelection.ProvinceState is AddressLoadState.Loaded or AddressLoadState.Empty &&
            AddressSelection.SelectedProvince is null)
        {
            var province = !string.IsNullOrEmpty(Form.ProvinceId)
                ? AddressSelection.Provinces.FirstOrDefault(p =>
                    string.Equals(p.ProvinceId, Form.ProvinceId, StringComparison.Ordinal))
                : AddressSelection.Provinces.Count == 1 ? AddressSelection.Provinces[0] : null;
            if (province is not null)
            {
                await AddressSelection.SelectProvinceAsync(province);
            }
        }

        await ReconcileFormSelectionAsync();
    }

    [RelayCommand]
    private void ClearAddressPickerSelection()
    {
        if (AddressPickerLevel != AddressLevel.Hamlet)
        {
            return;
        }

        AddressSelection.SelectHamlet(null);
        SyncFormWithController(preserveLegacyText: false);
        IsAddressPickerOpen = false;
    }

    /// <summary>
    /// Mirrors the controller selection into the form; legacy text survives a draft restore and
    /// <paramref name="preserveOnLoadFailure"/> keeps already-restored ids when a level load failed (H1).
    /// </summary>
    private void SyncFormWithController(bool preserveLegacyText, bool preserveOnLoadFailure = false)
    {
        var mayClear = !preserveLegacyText && !preserveOnLoadFailure;
        _syncingFields = true;
        try
        {
            if (AddressSelection.SelectedProvince is { } province)
            {
                Form.ProvinceId = province.ProvinceId;
                Form.ProvinceName = province.Name;
                Form.District = province.Name;
                District = province.Name;
            }
            else if (mayClear &&
                     AddressSelection.ProvinceState is AddressLoadState.Loaded or AddressLoadState.Empty
                         or AddressLoadState.Idle)
            {
                Form.ProvinceId = null;
                Form.ProvinceName = null;
                Form.District = ListingEditorFormState.DefaultDistrict;
                District = ListingEditorFormState.DefaultDistrict;
            }

            if (AddressSelection.SelectedWard is { } ward)
            {
                Form.WardId = ward.WardId;
                Form.WardName = ward.Name;
                Form.Ward = ward.Name;
                Ward = ward.Name;
            }
            else if (mayClear &&
                     AddressSelection.WardState is AddressLoadState.Loaded or AddressLoadState.Empty
                         or AddressLoadState.Idle)
            {
                Form.WardId = null;
                Form.WardName = null;
                Form.Ward = string.Empty;
                Ward = string.Empty;
            }

            if (AddressSelection.SelectedHamlet is { } hamlet)
            {
                Form.HamletId = hamlet.HamletId;
                Form.HamletName = hamlet.Name;
                Form.HamletKind = hamlet.Kind;
            }
            else if (mayClear &&
                     AddressSelection.HamletState is AddressLoadState.Loaded or AddressLoadState.Empty
                         or AddressLoadState.Idle)
            {
                Form.HamletId = null;
                Form.HamletName = null;
                Form.HamletKind = null;
            }
        }
        finally
        {
            _syncingFields = false;
        }

        if (AddressSelection.SelectedWard is not null)
        {
            _legacyAddressReselect = false;
        }

        ClearFieldError(ListingFormFields.ProvinceId);
        ClearFieldError(ListingFormFields.WardId);
        ClearFieldError(ListingFormFields.HamletId);
        ClearFieldError(ListingFormFields.Ward);
        ClearFieldError(ListingFormFields.District);
        NotifyAddressProperties();
        FormChanged();
    }

    /// <summary>Clears the form selection at <paramref name="level"/> and below without any load dependency (M1).</summary>
    private void ClearFormFrom(AddressLevel level)
    {
        _syncingFields = true;
        try
        {
            if (level == AddressLevel.Province)
            {
                Form.ProvinceId = null;
                Form.ProvinceName = null;
                Form.District = ListingEditorFormState.DefaultDistrict;
                District = ListingEditorFormState.DefaultDistrict;
            }

            if (level is AddressLevel.Province or AddressLevel.Ward)
            {
                Form.WardId = null;
                Form.WardName = null;
                Form.Ward = string.Empty;
                Ward = string.Empty;
            }

            Form.HamletId = null;
            Form.HamletName = null;
            Form.HamletKind = null;
        }
        finally
        {
            _syncingFields = false;
        }
    }

    private void RefreshAddressPickerOptions()
    {
        AddressPickerOptions = AddressSelection.GetOptions(AddressPickerLevel, AddressPickerSearchText);
        AddressPickerState = MapAddressState(AddressPickerLevel switch
        {
            AddressLevel.Ward => AddressSelection.WardState,
            AddressLevel.Hamlet => AddressSelection.HamletState,
            _ => AddressSelection.ProvinceState
        });
        // A loaded list filtered to nothing by the local search must show the sheet's empty state.
        if (AddressPickerState == ViewState.Content && AddressPickerOptions.Count == 0)
        {
            AddressPickerState = ViewState.Empty;
        }

        AddressPickerErrorMessage = AddressPickerState == ViewState.Error
            ? GetString("ListingEditor_Err_AddressLoad")
            : string.Empty;
        CanClearAddressPicker = AddressPickerLevel == AddressLevel.Hamlet &&
                                AddressSelection.SelectedHamlet is not null;
    }

    private static ViewState MapAddressState(AddressLoadState state) => state switch
    {
        AddressLoadState.Loading => ViewState.Loading,
        AddressLoadState.Empty => ViewState.Empty,
        AddressLoadState.Error => ViewState.Error,
        _ => ViewState.Content
    };

    private void NotifyAddressProperties()
    {
        OnPropertyChanged(nameof(ProvinceValueText));
        OnPropertyChanged(nameof(WardValueText));
        OnPropertyChanged(nameof(HamletValueText));
        OnPropertyChanged(nameof(CanOpenWardPicker));
        OnPropertyChanged(nameof(CanOpenHamletPicker));
        OnPropertyChanged(nameof(ShowAreaReselectHint));
        OnPropertyChanged(nameof(ReviewAddressValue));
        RefreshCanSubmit();
    }

    private static bool HasCatalogSelection(ListingEditorFormState form) =>
        !string.IsNullOrEmpty(form.ProvinceId) ||
        !string.IsNullOrEmpty(form.WardId) ||
        !string.IsNullOrEmpty(form.HamletId);

    private static bool HasLegacyAddress(ListingEditorFormState form) =>
        !string.IsNullOrWhiteSpace(form.AddressLine) || !string.IsNullOrWhiteSpace(form.Ward);

    private bool ShouldPreserveLegacyText() =>
        string.IsNullOrEmpty(Form.WardId) &&
        string.IsNullOrEmpty(Form.WardName) &&
        !string.IsNullOrWhiteSpace(Form.Ward);

    // ----- Amenities, costs and safety handlers -----------------------------------------------------

    partial void OnElectricityTextChanged(string value)
    {
        Form.ElectricityText = value ?? string.Empty;
        Form.ElectricityPriceVndPerKwh =
            ListingNumberAndCostHelper.TryParseVnd(value, Culture, out var electricity) ? electricity : null;
        ClearFieldError(ListingFormFields.ElectricityPriceVndPerKwh);
        OnPropertyChanged(nameof(ElectricityDisplay));
        EstimateChanged();
        FormChanged();
    }

    partial void OnWaterTextChanged(string value)
    {
        Form.WaterText = value ?? string.Empty;
        Form.WaterPriceVnd = ListingNumberAndCostHelper.TryParseVnd(value, Culture, out var water) ? water : null;
        // BR-LST-03: a water price needs a real unit; the default "included" stands only for 0/empty.
        if (Form.WaterPriceVnd is > 0 && SelectedWaterUnit == WaterPriceUnit.Included)
        {
            SelectedWaterUnit = WaterPriceUnit.PerCubicMeter;
        }

        ClearFieldError(ListingFormFields.WaterPriceVnd);
        OnPropertyChanged(nameof(WaterDisplay));
        EstimateChanged();
        FormChanged();
    }

    partial void OnInternetTextChanged(string value)
    {
        Form.InternetText = value ?? string.Empty;
        Form.InternetFeeVnd = ListingNumberAndCostHelper.TryParseVnd(value, Culture, out var internet) ? internet : null;
        ClearFieldError(ListingFormFields.InternetFeeVnd);
        OnPropertyChanged(nameof(InternetDisplay));
        EstimateChanged();
        FormChanged();
    }

    partial void OnParkingTextChanged(string value)
    {
        Form.ParkingText = value ?? string.Empty;
        Form.ParkingFeeVnd = ListingNumberAndCostHelper.TryParseVnd(value, Culture, out var parking) ? parking : null;
        ClearFieldError(ListingFormFields.ParkingFeeVnd);
        OnPropertyChanged(nameof(ParkingDisplay));
        EstimateChanged();
        FormChanged();
    }

    partial void OnOtherFeesNoteChanged(string value)
    {
        Form.OtherFeesNote = value ?? string.Empty;
        ClearFieldError(ListingFormFields.OtherFeesNote);
        FormChanged();
    }

    partial void OnSelectedWaterUnitChanged(WaterPriceUnit value)
    {
        Form.WaterPriceUnit = value;
        foreach (var option in WaterUnits)
        {
            option.IsSelected = value == option.Value;
        }

        ClearFieldError(ListingFormFields.WaterPriceUnit);
        EstimateChanged();
        FormChanged();
    }

    // The chips select through these commands only; IsSelected drives the chip visuals (single mechanism).
    [RelayCommand]
    private void SelectRoomType(RoomTypeOption? option)
    {
        if (option is not null)
        {
            SelectedRoomType = option.Value;
        }
    }

    [RelayCommand]
    private void SelectFurnishing(FurnishingOption? option)
    {
        if (option is not null)
        {
            SelectedFurnishing = option.Value;
        }
    }

    [RelayCommand]
    private void SelectWaterUnit(WaterUnitOption? option)
    {
        if (option is not null)
        {
            SelectedWaterUnit = option.Value;
        }
    }

    [RelayCommand]
    private void ToggleAmenity(SelectableAmenityItem? item)
    {
        if (item is null)
        {
            return;
        }

        item.IsSelected = !item.IsSelected;
        Form.Amenities = Amenities.Where(entry => entry.IsSelected).Select(entry => entry.Value).ToList();
        OnPropertyChanged(nameof(ReviewAmenitiesValue));
        FormChanged();
    }

    [RelayCommand]
    private void ToggleSafety(SelectableSafetyItem? item)
    {
        if (item is null)
        {
            return;
        }

        item.IsSelected = !item.IsSelected;
        Form.SafetyFeatures = SafetyFeatures.Where(entry => entry.IsSelected).Select(entry => entry.Value).ToList();
        OnPropertyChanged(nameof(ReviewSafetyValue));
        FormChanged();
    }

    // ----- Photos -----------------------------------------------------------------------------------

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task PickPhotosAsync()
    {
        if (!CanUpload || _userId is null)
        {
            return;
        }

        SetPhotosError(null);
        var picked = await _photoPicker.PickPhotosAsync();
        foreach (var file in picked)
        {
            var validation = PhotoClientInspector.Validate(
                file.SizeBytes, file.Width, file.Height, file.ContentType, asPanorama: false);
            if (!validation.IsValid)
            {
                SetPhotosError(validation.ErrorKey);
                continue;
            }

            if (Photos.Any(item =>
                    string.Equals(item.FileName, file.FileName, StringComparison.OrdinalIgnoreCase) &&
                    item.SizeBytes == file.SizeBytes))
            {
                SetPhotosError("ListingEditor_Err_PhotoDuplicate");
                continue;
            }

            if (StandardPhotoCount >= PhotoFileRules.MaxStandardPhotos ||
                Photos.Count >= PhotoFileRules.MaxStandardPhotos + PhotoFileRules.MaxPanoramaPhotos)
            {
                SetPhotosError("ListingEditor_Err_PhotosMax");
                break;
            }

            var storedPath = await ImportIntoDraftAsync(file.LocalFilePath);
            if (storedPath is null)
            {
                SetPhotosError("ListingEditor_Err_UploadFailed");
                continue;
            }

            var item = new ListingPhotoItem
            {
                LocalFilePath = storedPath,
                FileName = file.FileName,
                ContentType = file.ContentType,
                SizeBytes = file.SizeBytes,
                Width = file.Width,
                Height = file.Height,
                Kind = PhotoKind.Standard,
                UploadStatus = PhotoUploadStatus.Queued
            };

            WatchPhoto(item);
            Photos.Add(item);
            EnsureCover();
            QueueUpload(item);
            DismissDraftPrompt();
        }
        NotifyPhotosChanged();
        ScheduleDraftSave();
    }

    [RelayCommand]
    private void RetryPhoto(ListingPhotoItem? photo)
    {
        if (photo is null || !CanUpload)
        {
            return;
        }

        QueueUpload(photo);
    }

    private async Task<string?> ImportIntoDraftAsync(string sourcePath)
    {
        try
        {
            return _userId is null ? null : await _draftStore.ImportPhotoAsync(_userId, sourcePath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    [RelayCommand]
    private async Task DeletePhotoAsync(ListingPhotoItem? photo)
    {
        if (photo is null || IsSubmitting)
        {
            return;
        }

        var removed = Photos.Remove(photo);
        if (!removed)
        {
            return;
        }

        UnwatchPhoto(photo);
        if (photo.IsCover)
        {
            EnsureCover();
        }

        await _draftStore.DeletePhotoFileAsync(photo.LocalFilePath);

        if (photo.UploadedPhotoId is { } uploadedId)
        {
            await TryDeleteRemotePhotoAsync(uploadedId);
        }

        DismissDraftPrompt();
        NotifyPhotosChanged();
        ScheduleDraftSave();
    }

    [RelayCommand]
    private void SetCover(ListingPhotoItem? photo)
    {
        if (photo is null || photo.Kind != PhotoKind.Standard || IsSubmitting)
        {
            return;
        }

        foreach (var item in Photos)
        {
            item.IsCover = ReferenceEquals(item, photo);
        }

        var index = Photos.IndexOf(photo);
        if (index > 0)
        {
            Photos.Move(index, 0);
        }

        DismissDraftPrompt();
        RefreshCanSubmit();
        ScheduleDraftSave();
    }

    [RelayCommand]
    private void MovePhotoLeft(ListingPhotoItem? photo) => MovePhoto(photo, -1);

    [RelayCommand]
    private void MovePhotoRight(ListingPhotoItem? photo) => MovePhoto(photo, 1);

    private void MovePhoto(ListingPhotoItem? photo, int offset)
    {
        if (photo is null || IsSubmitting)
        {
            return;
        }

        var index = Photos.IndexOf(photo);
        var target = index + offset;
        if (index < 0 || target < 0 || target >= Photos.Count)
        {
            return;
        }

        Photos.Move(index, target);
        DismissDraftPrompt();
        ScheduleDraftSave();
    }

    [RelayCommand]
    private async Task TogglePanoramaAsync(ListingPhotoItem? photo)
    {
        if (photo is null || IsSubmitting)
        {
            return;
        }

        SetPhotosError(null);
        if (photo.Kind == PhotoKind.Standard)
        {
            if (!PhotoFileRules.IsPanoramaRatio(photo.Width, photo.Height))
            {
                SetPhotosError("ListingEditor_Err_PanoramaRatio");
                return;
            }

            if (PanoramaPhotoCount >= PhotoFileRules.MaxPanoramaPhotos)
            {
                SetPhotosError("ListingEditor_Err_PhotosMax");
                return;
            }

            if (photo.IsCover)
            {
                photo.IsCover = false;
            }

            photo.Kind = PhotoKind.Panorama;
            EnsureCover();
        }
        else
        {
            if (StandardPhotoCount >= PhotoFileRules.MaxStandardPhotos)
            {
                SetPhotosError("ListingEditor_Err_PhotosMax");
                return;
            }

            photo.Kind = PhotoKind.Standard;
        }

        // The kind is server metadata: an uploaded copy is thrown away and uploaded again.
        if (photo.UploadedPhotoId is { } previousId)
        {
            photo.UploadedPhotoId = null;
            photo.UploadedAtUtc = null;
            photo.UploadStatus = PhotoUploadStatus.Queued;
            await TryDeleteRemotePhotoAsync(previousId);
        }

        if (CanUpload)
        {
            QueueUpload(photo);
        }

        DismissDraftPrompt();
        NotifyPhotosChanged();
        ScheduleDraftSave();
    }

    private void QueueUpload(ListingPhotoItem photo)
    {
        var upload = UploadAsync(photo);
        lock (_uploadGate)
        {
            _uploads.RemoveAll(task => task.IsCompleted);
            _uploads.Add(upload);
        }
    }

    private async Task UploadAsync(ListingPhotoItem photo)
    {
        if (!CanUpload)
        {
            return;
        }

        photo.ErrorKey = null;
        photo.UploadStatus = PhotoUploadStatus.Uploading;
        try
        {
            await using var stream = File.OpenRead(photo.LocalFilePath);
            var uploaded = await _listingGateway.UploadPhotoAsync(
                stream, photo.FileName, photo.ContentType, photo.Kind);
            photo.UploadedPhotoId = uploaded.Id;
            photo.UploadedAtUtc = UtcNow;
            photo.UploadStatus = PhotoUploadStatus.Uploaded;
        }
        catch (ApiException exception) when (
            exception.ErrorCode == ProblemCodes.FileTooLarge ||
            exception.ErrorCode == ProblemCodes.UnsupportedMediaType)
        {
            photo.UploadStatus = PhotoUploadStatus.Failed;
            photo.ErrorKey = exception.ErrorCode == ProblemCodes.FileTooLarge
                ? "Error_FILE_TOO_LARGE"
                : "Error_UNSUPPORTED_MEDIA_TYPE";
            SetPhotosError("ListingEditor_Err_UploadFailed");
        }
        catch (ApiException exception) when (exception.ErrorCode == ProblemCodes.LandlordNotApproved)
        {
            // L4: the server no longer accepts uploads from this account; keep the draft local.
            photo.UploadStatus = PhotoUploadStatus.Failed;
            AccessState = ListingEditorAccessState.UnverifiedLandlord;
            SetPhotosError("Error_LANDLORD_NOT_APPROVED");
        }
        catch (Exception exception)
        {
            photo.UploadStatus = PhotoUploadStatus.Failed;
            SetPhotosError(exception is ApiException { IsNetworkError: true }
                ? "ListingEditor_Err_Network"
                : "ListingEditor_Err_UploadFailed");
        }
    }

    /// <summary>Completes when the uploads started so far have finished (used by tests and step guards).</summary>
    public async Task WaitForUploadsAsync()
    {
        Task[] pending;
        lock (_uploadGate)
        {
            pending = _uploads.ToArray();
        }

        await Task.WhenAll(pending);
    }

    private async Task TryDeleteRemotePhotoAsync(string photoId)
    {
        try
        {
            await _listingGateway.DeletePhotoAsync(photoId);
        }
        catch (Exception)
        {
            // Best effort: an unattached upload expires on its own (BR-MED-03).
        }
    }

    private void WatchPhoto(ListingPhotoItem photo) => photo.PropertyChanged += OnPhotoPropertyChanged;

    private void UnwatchPhoto(ListingPhotoItem photo) => photo.PropertyChanged -= OnPhotoPropertyChanged;

    private void OnPhotoPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ListingPhotoItem.UploadStatus) or nameof(ListingPhotoItem.UploadedPhotoId)
            or nameof(ListingPhotoItem.IsCover) or nameof(ListingPhotoItem.Kind))
        {
            NotifyPhotosChanged();
            ScheduleDraftSave();
        }
    }

    private void EnsureCover()
    {
        var cover = Photos.FirstOrDefault(photo => photo.IsCover && photo.Kind == PhotoKind.Standard) ??
                    Photos.FirstOrDefault(photo => photo.Kind == PhotoKind.Standard);
        foreach (var photo in Photos)
        {
            photo.IsCover = ReferenceEquals(photo, cover);
        }
    }

    private void NotifyPhotosChanged()
    {
        OnPropertyChanged(nameof(StandardPhotoCount));
        OnPropertyChanged(nameof(PanoramaPhotoCount));
        OnPropertyChanged(nameof(PhotoCounterText));
        OnPropertyChanged(nameof(CanAddMorePhotos));
        OnPropertyChanged(nameof(ReviewPhotoSummaryValue));
        OnPropertyChanged(nameof(ReviewCoverPhotoPath));
        OnPropertyChanged(nameof(HasReviewCoverPhoto));
        RefreshCanSubmit();
    }

    private void SetPhotosError(string? errorKey)
    {
        _photosErrorKey = errorKey;
        PhotosErrorMessage = errorKey is null ? string.Empty : GetString(errorKey);
    }

    /// <summary>M4c: keeps the reason banner re-resolvable after a live language switch.</summary>
    private void SetSubmitError(string? errorKey)
    {
        _submitErrorKey = errorKey;
        SubmitErrorMessage = errorKey is null ? string.Empty : GetString(errorKey);
    }

    // ----- Submit -----------------------------------------------------------------------------------

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task SubmitAsync()
    {
        if (IsSubmitting || IsSubmitted || !IsReviewStep)
        {
            return;
        }

        if (!CanUpload)
        {
            return;
        }

        var validation = ValidateAll();
        ApplyErrors(validation);
        if (!validation.IsValid)
        {
            SetSubmitError("Error_VALIDATION_FAILED");
            return;
        }

        IsSubmitting = true;
        SetSubmitError(null);
        _lastSubmitException = null;
        var attemptStartedAtUtc = UtcNow;

        try
        {
            // UC-30 / plan §1.5: a previous attempt died without an answer; never create the same listing twice.
            if (_ambiguousSubmitStartedAtUtc is { } previousAttempt)
            {
                var existing = await FindCheckedInListingAsync(previousAttempt);
                if (existing is not null)
                {
                    await CompleteSubmitAsync(existing.Id, existing.Title);
                    return;
                }

                _ambiguousSubmitStartedAtUtc = null;
            }

            var request = ListingRequestMapper.Map(Form, BuildPhotoSelections());
            var created = await _listingGateway.CreateListingAsync(request);
            await CompleteSubmitAsync(created.Id, request.Title);
        }
        catch (ApiException exception) when (exception.IsNetworkError)
        {
            // Keep the draft: the request may have reached the server.
            _ambiguousSubmitStartedAtUtc ??= attemptStartedAtUtc;
            _lastSubmitException = exception;
            SubmitErrorMessage = GetString("ListingEditor_Err_Network");
        }
        catch (ApiException exception) when (exception.StatusCode == HttpStatusCode.Unauthorized)
        {
            // M3 / BR-AUTH-07: the session died mid-submit; save first, then ask for sign-in once.
            _lastSubmitException = null;
            IsSubmitting = false; // SaveDraftAsync skips while a submit is running.
            await SaveDraftAsync();
            SetSubmitError("ListingEditor_Err_SessionExpired");
            await _navigation.RequireSignInAsync(AppRoutes.ListingEditor);
        }
        catch (ApiException exception) when (exception.ErrorCode == ProblemCodes.InvalidAddressSelection)
        {
            // BR-ADDR-03: the catalog rejected the ward; keep the province/address/pin and ask again.
            AddressSelection.ClearCache();
            AddressSelection.ClearFrom(AddressLevel.Ward);
            Form.WardId = null;
            Form.WardName = null;
            Form.Ward = string.Empty;
            Form.HamletId = null;
            Form.HamletName = null;
            Form.HamletKind = null;
            Ward = string.Empty;
            NotifyAddressProperties();
            GoToStep(ListingEditorStep.Location);
            _errors[ListingFormFields.WardId] = "ListingEditor_Err_InvalidAddressSelection";
            NotifyErrorsChanged();
            SetSubmitError(null);
            _lastSubmitException = null;
            _editingFromReview = true;
        }
        catch (ApiException exception) when (exception.ErrorCode == ProblemCodes.UnsupportedListingProvince)
        {
            // BR-ADDR-02: only a supported province may be listed; reset the whole address selection.
            AddressSelection.ClearCache();
            AddressSelection.ClearFrom(AddressLevel.Province);
            // M1: revalidate the province list so the rejected option disappears from the picker.
            await AddressSelection.RetryAsync(AddressLevel.Province);
            Form.ProvinceId = null;
            Form.ProvinceName = null;
            Form.WardId = null;
            Form.WardName = null;
            Form.HamletId = null;
            Form.HamletName = null;
            Form.HamletKind = null;
            Form.Ward = string.Empty;
            Form.District = ListingEditorFormState.DefaultDistrict;
            District = ListingEditorFormState.DefaultDistrict;
            Ward = string.Empty;
            NotifyAddressProperties();
            GoToStep(ListingEditorStep.Location);
            _errors[ListingFormFields.ProvinceId] = "ListingEditor_Err_UnsupportedProvince";
            NotifyErrorsChanged();
            SetSubmitError(null);
            _lastSubmitException = null;
            _editingFromReview = true;
        }
        catch (ApiException exception) when (
            exception.StatusCode == HttpStatusCode.BadRequest && exception.ValidationErrors is not null)
        {
            // M2: server field details land on our fields; the raw server text is never shown.
            _lastSubmitException = null;
            SetSubmitError("Error_VALIDATION_FAILED");
            ShowServerValidationErrors(exception.ValidationErrors);
        }
        catch (ApiException exception) when (
            exception.StatusCode == HttpStatusCode.Forbidden &&
            exception.ErrorCode == ProblemCodes.LandlordNotApproved)
        {
            // L4 / BR-AUTH-03: the account lost its verification; keep the draft, explain why.
            _lastSubmitException = null;
            AccessState = ListingEditorAccessState.UnverifiedLandlord;
            SetSubmitError("Error_LANDLORD_NOT_APPROVED");
        }
        catch (Exception exception)
        {
            _lastSubmitException = exception;
            SubmitErrorMessage = ErrorMessageMapper.Map(exception, AppResources.Culture);
        }
        finally
        {
            IsSubmitting = false;
        }
    }

    private async Task<MyListingSummaryDto?> FindCheckedInListingAsync(DateTime attemptStartedAtUtc)
    {
        try
        {
            var page = await _listingGateway.ListMyListingsAsync(ListingStatus.Available, 1, 20);
            return page.Items.FirstOrDefault(item =>
                string.Equals(item.Title, Form.TitleText.Trim(), StringComparison.Ordinal) &&
                item.CreatedAtUtc >= attemptStartedAtUtc);
        }
        catch (Exception)
        {
            // Without a list answer the retry goes through the normal create path.
            return null;
        }
    }

    private async Task CompleteSubmitAsync(string listingId, string listingTitle)
    {
        SubmittedListingId = listingId;
        SubmittedListingTitle = listingTitle;
        IsSubmitted = true;
        _suppressDraftSave = true;
        _ambiguousSubmitStartedAtUtc = null;

        if (_userId is not null)
        {
            try
            {
                await _draftStore.DeleteAsync(_userId);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // The confirmation screen must not fail on a locked draft file.
            }
        }

        CurrentStep = ListingEditorStep.Submitted;
    }

    private IReadOnlyList<PhotoSelection> BuildPhotoSelections() => Photos
        .Where(photo => photo.IsUploaded && !string.IsNullOrWhiteSpace(photo.UploadedPhotoId))
        .Select(photo => new PhotoSelection(photo.UploadedPhotoId!, photo.Kind, photo.IsCover))
        .ToList();

    private ListingValidationResult ValidateStep(ListingEditorStep step) => step switch
    {
        ListingEditorStep.Photos => ListingFormValidator.ValidatePhotosStep(Photos),
        ListingEditorStep.Details => ListingFormValidator.ValidateDetailsStep(Form),
        ListingEditorStep.Location => ListingFormValidator.ValidateLocationStep(Form),
        ListingEditorStep.Amenities => ListingFormValidator.ValidateAmenitiesStep(Form),
        _ => ValidateAll()
    };

    private ListingValidationResult ValidateAll() =>
        ListingFormValidator.ValidateForSubmit(Form, Photos, UtcNow);

    private DateTime UtcNow => _timeProvider.GetUtcNow().UtcDateTime;

    // ----- Errors -----------------------------------------------------------------------------------

    private void ApplyErrors(ListingValidationResult result)
    {
        _errors.Clear();
        string? photosErrorKey = null;
        foreach (var (field, errorKey) in result.Errors)
        {
            if (field == ListingFormFields.PhotoIds)
            {
                // M1: photoIds errors have a single UI source, the photos banner of step 1.
                photosErrorKey ??= errorKey;
                continue;
            }

            _errors[field] = errorKey;
        }

        SetPhotosError(photosErrorKey);
        NotifyErrorsChanged();
    }

    /// <summary>
    /// M2: stores a localized field error for every server 400 key we recognise and jumps to the
    /// step of the first affected field; an unmapped message becomes <c>Error_VALIDATION_FAILED</c>.
    /// </summary>
    private void ShowServerValidationErrors(IReadOnlyDictionary<string, string[]> validationErrors)
    {
        var mapped = new List<(string Field, string ErrorKey)>();
        foreach (var serverKey in validationErrors.Keys)
        {
            if (ResolveClientField(serverKey) is not { } field ||
                mapped.Exists(entry => entry.Field == field))
            {
                continue;
            }

            mapped.Add((field, "Error_VALIDATION_FAILED"));
        }

        if (mapped.Count == 0)
        {
            return;
        }

        _editingFromReview = true;
        GoToStep(StepOf(mapped[0].Field));

        _errors.Clear();
        foreach (var (field, errorKey) in mapped)
        {
            if (field == ListingFormFields.PhotoIds)
            {
                SetPhotosError(errorKey);
                continue;
            }

            _errors[field] = errorKey;
        }

        NotifyErrorsChanged();
    }

    private static string? ResolveClientField(string serverKey) =>
        ServerFieldNames.FirstOrDefault(field =>
            string.Equals(field, serverKey, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(field, serverKey[(serverKey.LastIndexOf('.') + 1)..], StringComparison.OrdinalIgnoreCase));

    private static ListingEditorStep StepOf(string field) => field switch
    {
        ListingFormFields.PhotoIds => ListingEditorStep.Photos,
        ListingFormFields.AddressLine or ListingFormFields.ProvinceId or ListingFormFields.WardId
            or ListingFormFields.HamletId or ListingFormFields.Ward or ListingFormFields.District
            or ListingFormFields.Location => ListingEditorStep.Location,
        ListingFormFields.ElectricityPriceVndPerKwh or ListingFormFields.WaterPriceVnd
            or ListingFormFields.WaterPriceUnit or ListingFormFields.InternetFeeVnd
            or ListingFormFields.ParkingFeeVnd or ListingFormFields.OtherFeesNote => ListingEditorStep.Amenities,
        _ => ListingEditorStep.Details
    };

    private void ClearErrors()
    {
        if (_errors.Count == 0)
        {
            return;
        }

        _errors.Clear();
        NotifyErrorsChanged();
    }

    private void ClearFieldError(string field)
    {
        if (!_errors.Remove(field))
        {
            return;
        }

        var property = ErrorProperties.FirstOrDefault(entry => entry.Field == field).Property;
        if (property is not null)
        {
            OnPropertyChanged(property);
        }

        OnPropertyChanged(nameof(HasErrors));
        NotifyErrorFlags();
    }

    private string GetErrorText(string field) =>
        _errors.TryGetValue(field, out var errorKey) ? GetString(errorKey) : string.Empty;

    private void NotifyErrorsChanged()
    {
        foreach (var (_, property) in ErrorProperties)
        {
            OnPropertyChanged(property);
        }

        OnPropertyChanged(nameof(HasErrors));
        NotifyErrorFlags();
    }

    private void NotifyErrorFlags()
    {
        OnPropertyChanged(nameof(HasRoomTypeError));
        OnPropertyChanged(nameof(HasOccupantsError));
        OnPropertyChanged(nameof(HasPinError));
        OnPropertyChanged(nameof(HasWaterUnitError));
        OnPropertyChanged(nameof(ProvinceError));
    }

    // ----- Shared plumbing --------------------------------------------------------------------------

    private void FormChanged()
    {
        if (_syncingFields)
        {
            return;
        }

        DismissDraftPrompt();
        RefreshCanSubmit();
        ScheduleDraftSave();
    }

    private void EstimateChanged()
    {
        OnPropertyChanged(nameof(EstimatedMonthlyTotalText));
        OnPropertyChanged(nameof(ReviewCostsValue));
        OnPropertyChanged(nameof(ReviewEstimatedTotalValue));
        OnPropertyChanged(nameof(ReviewRentValue));
        OnPropertyChanged(nameof(ReviewDepositValue));
        OnPropertyChanged(nameof(ReviewAreaValue));
    }

    private void RefreshCanSubmit() => OnPropertyChanged(nameof(CanSubmit));

    partial void OnAddressPickerLevelChanged(AddressLevel value)
    {
        OnPropertyChanged(nameof(AddressPickerTitle));
        RefreshAddressPickerOptions();
    }

    partial void OnAddressPickerSearchTextChanged(string value) => RefreshAddressPickerOptions();

    partial void OnCurrentStepChanged(ListingEditorStep value)
    {
        OnPropertyChanged(nameof(IsPhotosStep));
        OnPropertyChanged(nameof(IsDetailsStep));
        OnPropertyChanged(nameof(IsLocationStep));
        OnPropertyChanged(nameof(IsAmenitiesStep));
        OnPropertyChanged(nameof(IsReviewStep));
        OnPropertyChanged(nameof(IsSubmittedStep));
        OnPropertyChanged(nameof(IsInputStep));
        OnPropertyChanged(nameof(IsContinueVisible));
        OnPropertyChanged(nameof(IsSubmitVisible));
        OnPropertyChanged(nameof(IsBackVisible));
        OnPropertyChanged(nameof(HeaderTitleText));
        OnPropertyChanged(nameof(StepLabelText));
        OnPropertyChanged(nameof(StepProgress));
        RefreshCanSubmit();
    }

    partial void OnAccessStateChanged(ListingEditorAccessState value)
    {
        OnPropertyChanged(nameof(IsChecking));
        OnPropertyChanged(nameof(IsGuest));
        OnPropertyChanged(nameof(IsForbiddenRole));
        OnPropertyChanged(nameof(IsUnverifiedLandlord));
        OnPropertyChanged(nameof(IsReady));
        OnPropertyChanged(nameof(IsWizardVisible));
        OnPropertyChanged(nameof(CanUpload));
        OnPropertyChanged(nameof(CanAddMorePhotos));
        RefreshCanSubmit();
    }

    partial void OnIsSubmittingChanged(bool value)
    {
        OnPropertyChanged(nameof(SubmitButtonText));
        RefreshCanSubmit();
    }

    partial void OnSubmitErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasSubmitError));

    partial void OnPhotosErrorMessageChanged(string value)
    {
        OnPropertyChanged(nameof(HasPhotosError));
        OnPropertyChanged(nameof(HasErrors));
    }

    private void PopulateSelections()
    {
        foreach (var roomType in RoomTypeOption.All)
        {
            RoomTypes.Add(new RoomTypeOption(roomType.Value, roomType.LabelKey));
        }

        foreach (var furnishing in FurnishingOption.All)
        {
            Furnishings.Add(new FurnishingOption(furnishing.Value, furnishing.LabelKey));
        }

        foreach (var waterUnit in WaterUnitOption.All)
        {
            WaterUnits.Add(new WaterUnitOption(waterUnit.Value, waterUnit.LabelKey));
        }

        foreach (var option in RoomTypes)
        {
            option.IsSelected = option.Value == SelectedRoomType;
        }

        foreach (var option in Furnishings)
        {
            option.IsSelected = option.Value == SelectedFurnishing;
        }

        foreach (var option in WaterUnits)
        {
            option.IsSelected = option.Value == SelectedWaterUnit;
        }

        foreach (var amenity in SelectableAmenityItem.CreateAll())
        {
            Amenities.Add(amenity);
        }

        foreach (var safety in SelectableSafetyItem.CreateAll())
        {
            SafetyFeatures.Add(safety);
        }
    }

    private static CultureInfo Culture => AppResources.Culture ?? CultureInfo.CurrentCulture;

    private static string GetString(string key) => AppResources.GetString(key);

    /// <summary>Subscribes to live language changes while the page is visible.</summary>
    public void ResumeCultureUpdates()
    {
        if (_disposed || _cultureSubscribed)
        {
            return;
        }

        LocalizedStrings.Instance.PropertyChanged += _cultureChangedHandler;
        _cultureSubscribed = true;
    }

    /// <summary>Detaches from language change notifications while the page is hidden.</summary>
    public void PauseCultureUpdates()
    {
        if (!_cultureSubscribed)
        {
            return;
        }

        LocalizedStrings.Instance.PropertyChanged -= _cultureChangedHandler;
        _cultureSubscribed = false;
    }

    private void OnCultureChanged()
    {
        SetPhotosError(_photosErrorKey);
        RefreshOptionLabels();
        RefreshAddressPickerOptions();
        UpdateLocationScene();

        // M4b: photo tiles re-resolve their status and error labels.
        foreach (var photo in Photos)
        {
            photo.NotifyLocalizedTextChanged();
        }

        // M4c: a locally chosen submit message is re-resolved from its key.
        if (_submitErrorKey is not null)
        {
            SubmitErrorMessage = GetString(_submitErrorKey);
        }
        else if (_lastSubmitException is not null)
        {
            SubmitErrorMessage = _lastSubmitException is ApiException { IsNetworkError: true }
                ? GetString("ListingEditor_Err_Network")
                : ErrorMessageMapper.Map(_lastSubmitException, AppResources.Culture);
        }

        OnPropertyChanged(string.Empty);
    }

    /// <summary>M4: refreshes every option collection actually bound by the step views (chips and safety rows).</summary>
    private void RefreshOptionLabels()
    {
        foreach (var option in RoomTypes)
        {
            option.Label = AppResources.GetString(option.LabelKey);
        }

        foreach (var option in Furnishings)
        {
            option.Label = AppResources.GetString(option.LabelKey);
        }

        foreach (var option in WaterUnits)
        {
            option.Label = AppResources.GetString(option.LabelKey);
        }

        foreach (var item in Amenities)
        {
            item.Label = AppResources.GetString(item.LabelKey);
        }

        foreach (var item in SafetyFeatures)
        {
            item.Label = AppResources.GetString(item.LabelKey);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        PauseCultureUpdates();
        _draftDebounce?.Cancel();
        _draftDebounce?.Dispose();
        _draftDebounce = null;
        AddressSelection.Dispose();
        foreach (var photo in Photos)
        {
            UnwatchPhoto(photo);
        }

        _disposed = true;
    }
}
