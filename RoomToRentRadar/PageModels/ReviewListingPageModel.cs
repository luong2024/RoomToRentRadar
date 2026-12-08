using System.Collections.ObjectModel;
using System.Globalization;
using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Converters;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Services;
using RoomToRentRadar.PageModels.Base;
using RoomToRentRadar.Ports.Contracts.Requests.Admin;
using RoomToRentRadar.Ports.Contracts.Requests.Listings;
using RoomToRentRadar.Ports.Contracts.Responses.Admin;
using RoomToRentRadar.Ports.Contracts.Responses.Photos;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Device.Core;
using RoomToRentRadar.Services.Moderation.Core;
using RoomToRentRadar.Services.Navigation.Core;
using ViewState = RoomToRentRadar.PageModels.Base.ViewState;

namespace RoomToRentRadar.PageModels;

/// <summary>
/// Presentation PageModel for SCR-ADM-02 (Admin review listing — US08 / T08.5, UC-41, BR-LST-04..08, US15).
/// Loads one moderation room, maps every field, and drives approve/reject/acknowledge/suspend.
/// </summary>
#if !UNIT_TESTS
[QueryProperty(nameof(RoomId), "roomId")]
#endif
public sealed partial class ReviewListingPageModel : BasePageModel
{
    public const int MinReasonLength = 5;
    public const int MaxReasonLength = 500;

    private const int MaxPhotoTiles = 4;
    private const double FallbackCampusLatitude = 21.5851;
    private const double FallbackCampusLongitude = 105.8066;

    private readonly IAdminGateway _adminGateway;
    private readonly ICampusSelectionService _campusSelection;
    private readonly INavigationService _navigation;
    private readonly IModerationRefreshSignal _refreshSignal;
    private readonly Func<DateTime> _utcNow;
    private readonly IDeviceActions? _deviceActions;

    private ModerationRoomDto? _detail;
    private string? _reasonErrorKey;
    private string? _errorResourceKey;
    private string? _submitErrorKey;
    private Exception? _lastSubmitException;
    private bool _landlordContactHidden;

    public ReviewListingPageModel(
        IAdminGateway adminGateway,
        ICampusSelectionService campusSelection,
        INavigationService navigation,
        IModerationRefreshSignal refreshSignal,
        Func<DateTime>? utcNow = null,
        IDeviceActions? deviceActions = null)
    {
        ArgumentNullException.ThrowIfNull(adminGateway);
        ArgumentNullException.ThrowIfNull(campusSelection);
        ArgumentNullException.ThrowIfNull(navigation);
        ArgumentNullException.ThrowIfNull(refreshSignal);

        _adminGateway = adminGateway;
        _campusSelection = campusSelection;
        _navigation = navigation;
        _refreshSignal = refreshSignal;
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
        _deviceActions = deviceActions;
    }

    [ObservableProperty]
    public partial string RoomId { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string TitleText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SubtitleText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string StatusText { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatusReason))]
    public partial string StatusReasonText { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPendingApproval))]
    [NotifyPropertyChangedFor(nameof(IsReReviewChanges))]
    [NotifyPropertyChangedFor(nameof(IsReadOnlyMode))]
    [NotifyPropertyChangedFor(nameof(SafetyTitleText))]
    [NotifyPropertyChangedFor(nameof(SafetyHelpText))]
    public partial ReviewModerationMode Mode { get; set; }

    /// <summary>ETag value used as <c>expectedVersion</c>; never incremented locally (BR-LST-07).</summary>
    public long Version { get; private set; }

    [ObservableProperty]
    public partial string PriceDepositText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string MetaText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string AddressText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DistanceText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string CoordinatesText { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUtilities))]
    public partial string UtilitiesText { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAmenities))]
    public partial string AmenitiesText { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasHouseRules))]
    public partial string HouseRulesText { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDescription))]
    public partial string DescriptionText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string LandlordName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string LandlordInitials { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLandlordPhone))]
    public partial string LandlordPhone { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string LandlordVerifiedText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsLandlordVerified { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ReasonLengthText))]
    public partial string ReasonText { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReasonError))]
    public partial string ReasonErrorMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsSubmitting { get; set; }

    [ObservableProperty]
    public partial bool IsOffline { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSubmitError))]
    public partial string SubmitErrorMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsVersionConflict { get; set; }

    [ObservableProperty]
    public partial string VersionConflictMessage { get; set; } = string.Empty;

    public ObservableCollection<SafetyChecklistItemModel> SafetyChecklist { get; } = [];

    public ObservableCollection<ReviewPhotoPreviewItem> Photos { get; } = [];

    public bool IsPendingApproval => Mode == ReviewModerationMode.PendingApproval;

    public bool IsReReviewChanges => Mode == ReviewModerationMode.ReReviewChanges;

    public bool IsReadOnlyMode => Mode == ReviewModerationMode.ReadOnly;

    public bool HasStatusReason => !string.IsNullOrWhiteSpace(StatusReasonText);

    public bool HasDescription => !string.IsNullOrWhiteSpace(DescriptionText);

    public bool HasUtilities => !string.IsNullOrWhiteSpace(UtilitiesText);

    public bool HasAmenities => !string.IsNullOrWhiteSpace(AmenitiesText);

    public bool HasHouseRules => !string.IsNullOrWhiteSpace(HouseRulesText);

    public bool HasPhotos => Photos.Count > 0;

    public bool HasLandlordPhone => !string.IsNullOrWhiteSpace(LandlordPhone);

    public bool HasReasonError => !string.IsNullOrWhiteSpace(ReasonErrorMessage);

    public bool HasSubmitError => !string.IsNullOrWhiteSpace(SubmitErrorMessage);

    public string ReasonLengthText => string.Format(Culture, L("AdminReview_Reason_LengthFormat"), (ReasonText ?? string.Empty).Length);

    public string ConfirmedSafetyScoreText =>
        string.Format(Culture, L("AdminReview_SafetyScoreFormat"), SafetyChecklist.Count(item => item.IsConfirmed && item.IsDeclared));

    // Plan D5: the 5-item checklist and X/5 score are a PendingReview-only confirmation step.
    // A re-review DTO carries only IsSafetyVerified (no confirmed feature list), so the card
    // must not ask the Admin to confirm again nor show a misleading 0/5 score.
    public string SafetyTitleText =>
        IsPendingApproval ? L("AdminReview_Safety_Title") : L("AdminReview_Safety_TitleReadOnly");

    public string SafetyHelpText =>
        IsPendingApproval ? L("AdminReview_Safety_Help") : L("AdminReview_Safety_HelpReadOnly");

    public new IAsyncRelayCommand RetryCommand => RefreshCommand;

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        await RunAsync(() => LoadCoreAsync(ct));
        ApplyLoadErrorOverride();
    }

    [RelayCommand]
    private Task RefreshAsync(CancellationToken ct = default) => InitializeAsync(ct);

    [RelayCommand]
    private void ToggleSafetyFeature(SafetyChecklistItemModel? item)
    {
        if (item is null || IsSubmitting)
        {
            return;
        }

        item.Toggle();
        OnPropertyChanged(nameof(ConfirmedSafetyScoreText));
    }

    [RelayCommand]
    private async Task ApproveAsync(CancellationToken ct = default)
    {
        if (Mode != ReviewModerationMode.PendingApproval || IsSubmitting)
        {
            return;
        }

        ClearSubmitErrors();
        var scoreText = ConfirmedSafetyScoreText;
        IsSubmitting = true;

        try
        {
            if (!await ConfirmAsync("AdminReview_Confirm_ApproveTitle", "AdminReview_Confirm_ApproveMessage", scoreText, TitleText))
            {
                return;
            }

            var confirmedFeatures = SafetyChecklist
                .Where(item => item.IsConfirmed && item.IsDeclared)
                .Select(item => item.Feature)
                .ToList();

            await _adminGateway.ApproveListingAsync(RoomId, new ApproveListingRequest(confirmedFeatures), Version, ct);
            await CompleteMutationAsync("AdminReview_Toast_Approved");
        }
        catch (OperationCanceledException)
        {
            // Ignore cancellation on back navigation.
        }
        catch (ApiException ex)
        {
            await HandleMutationFailureAsync(ex, ct);
        }
        catch (Exception ex)
        {
            _lastSubmitException = ex;
            SubmitErrorMessage = ErrorMessageMapper.Map(ex, AppResources.Culture);
        }
        finally
        {
            IsSubmitting = false;
        }
    }

    [RelayCommand]
    private async Task RejectAsync(CancellationToken ct = default)
    {
        if (Mode != ReviewModerationMode.PendingApproval || IsSubmitting)
        {
            return;
        }

        ClearSubmitErrors();
        if (!ValidateReason())
        {
            return;
        }

        IsSubmitting = true;

        try
        {
            if (!await ConfirmAsync("AdminReview_Confirm_RejectTitle", "AdminReview_Confirm_RejectMessage", TitleText))
            {
                return;
            }

            await _adminGateway.RejectListingAsync(RoomId, new ReasonRequest(TrimmedReason()), Version, ct);
            await CompleteMutationAsync("AdminReview_Toast_Rejected");
        }
        catch (OperationCanceledException)
        {
            // Ignore cancellation on back navigation.
        }
        catch (ApiException ex)
        {
            await HandleMutationFailureAsync(ex, ct);
        }
        catch (Exception ex)
        {
            _lastSubmitException = ex;
            SubmitErrorMessage = ErrorMessageMapper.Map(ex, AppResources.Culture);
        }
        finally
        {
            IsSubmitting = false;
        }
    }

    [RelayCommand]
    private async Task AcknowledgeChangesAsync(CancellationToken ct = default)
    {
        if (Mode != ReviewModerationMode.ReReviewChanges || IsSubmitting)
        {
            return;
        }

        ClearSubmitErrors();
        IsSubmitting = true;

        try
        {
            if (!await ConfirmAsync("AdminReview_Confirm_AcknowledgeTitle", "AdminReview_Confirm_AcknowledgeMessage", TitleText))
            {
                return;
            }

            await _adminGateway.AcknowledgeListingChangesAsync(RoomId, Version, ct);
            await CompleteMutationAsync("AdminReview_Toast_Acknowledged");
        }
        catch (OperationCanceledException)
        {
            // Ignore cancellation on back navigation.
        }
        catch (ApiException ex)
        {
            await HandleMutationFailureAsync(ex, ct);
        }
        catch (Exception ex)
        {
            _lastSubmitException = ex;
            SubmitErrorMessage = ErrorMessageMapper.Map(ex, AppResources.Culture);
        }
        finally
        {
            IsSubmitting = false;
        }
    }

    [RelayCommand]
    private async Task SuspendAsync(CancellationToken ct = default)
    {
        if (Mode != ReviewModerationMode.ReReviewChanges || IsSubmitting)
        {
            return;
        }

        ClearSubmitErrors();
        if (!ValidateReason())
        {
            return;
        }

        IsSubmitting = true;

        try
        {
            if (!await ConfirmAsync("AdminReview_Confirm_SuspendTitle", "AdminReview_Confirm_SuspendMessage", TitleText))
            {
                return;
            }

            await _adminGateway.SuspendListingAsync(RoomId, new ReasonRequest(TrimmedReason()), Version, ct);
            await CompleteMutationAsync("AdminReview_Toast_Suspended");
        }
        catch (OperationCanceledException)
        {
            // Ignore cancellation on back navigation.
        }
        catch (ApiException ex)
        {
            await HandleMutationFailureAsync(ex, ct);
        }
        catch (Exception ex)
        {
            _lastSubmitException = ex;
            SubmitErrorMessage = ErrorMessageMapper.Map(ex, AppResources.Culture);
        }
        finally
        {
            IsSubmitting = false;
        }
    }

    [RelayCommand]
    private Task OpenGallery(ReviewPhotoPreviewItem? item) =>
        item is null
            ? Task.CompletedTask
            : _navigation.GoToAsync(
                AppRoutes.RoomGallery,
                new Dictionary<string, object>
                {
                    ["roomId"] = RoomId,
                    ["index"] = item.Index1Based
                });

    [RelayCommand]
    private Task OpenExternalMap()
    {
        var location = _detail?.Listing.Location;
        if (location is null || _deviceActions is null)
        {
            return Task.CompletedTask;
        }

        var uri = string.Create(
            CultureInfo.InvariantCulture,
            $"geo:{location.Latitude},{location.Longitude}?q={location.Latitude},{location.Longitude}");
        return _deviceActions.OpenUriAsync(uri);
    }

    [RelayCommand]
    private Task CallLandlord()
    {
        if (!HasLandlordPhone || _deviceActions is null)
        {
            return Task.CompletedTask;
        }

        return _deviceActions.DialPhoneAsync(LandlordPhone);
    }

    [RelayCommand]
    private Task Back() => _navigation.GoBackAsync();

    partial void OnReasonTextChanged(string value)
    {
        OnPropertyChanged(nameof(ReasonLengthText));

        if (_reasonErrorKey is not null && IsReasonWithinBounds(value))
        {
            ClearReasonError();
        }
    }

    protected override void OnLanguageChanged()
    {
        base.OnLanguageChanged();

        if (_detail is not null)
        {
            ApplyContent(_detail, rebuildCollections: false);
        }

        OnPropertyChanged(nameof(IsPendingApproval));
        OnPropertyChanged(nameof(IsReReviewChanges));
        OnPropertyChanged(nameof(IsReadOnlyMode));
        OnPropertyChanged(nameof(SafetyTitleText));
        OnPropertyChanged(nameof(SafetyHelpText));
        OnPropertyChanged(nameof(ReasonLengthText));

        ApplyLoadErrorOverride();

        if (_reasonErrorKey is not null)
        {
            ReasonErrorMessage = L(_reasonErrorKey);
        }

        if (_submitErrorKey is not null)
        {
            SubmitErrorMessage = L(_submitErrorKey);
        }
        else if (_lastSubmitException is not null)
        {
            SubmitErrorMessage = ErrorMessageMapper.Map(_lastSubmitException, AppResources.Culture);
        }

        if (IsVersionConflict)
        {
            VersionConflictMessage = L("AdminReview_Error_EtagMismatch");
        }
    }

    private async Task<bool> LoadCoreAsync(CancellationToken ct)
    {
        _detail = null;
        _errorResourceKey = null;
        _submitErrorKey = null;
        _lastSubmitException = null;
        IsOffline = false;

        if (string.IsNullOrWhiteSpace(RoomId))
        {
            _errorResourceKey = "AdminReview_InvalidParams";
            throw new InvalidOperationException("Missing roomId.");
        }

        try
        {
            var detail = await _adminGateway.GetModerationRoomAsync(RoomId, ct);
            ApplyDetail(detail);
            return true;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (ApiException ex) when (ex.IsNetworkError)
        {
            IsOffline = true;
            throw;
        }
        catch (ApiException)
        {
            throw;
        }
        catch (Exception)
        {
            _errorResourceKey = "AdminReview_Load_Failed";
            throw;
        }
    }

    private void ApplyLoadErrorOverride()
    {
        if (_errorResourceKey is not null && State == ViewState.Error)
        {
            ErrorMessage = L(_errorResourceKey);
        }
    }

    private void ApplyDetail(ModerationRoomDto detail)
    {
        ArgumentNullException.ThrowIfNull(detail);

        _detail = detail;
        _landlordContactHidden = false;
        SetVersion(detail.Version);
        Mode = ReviewModerationModeMapper.Resolve(detail.Status, detail.NeedsReReview);
        ApplyContent(detail, rebuildCollections: true);
    }

    private void ApplyContent(ModerationRoomDto detail, bool rebuildCollections)
    {
        var culture = Culture;
        var listing = detail.Listing;

        TitleText = listing.Title?.Trim() ?? string.Empty;
        StatusText = GetStatusLabel(detail.Status);
        SubtitleText = BuildSubtitle(detail);
        StatusReasonText = detail.StatusReason?.Trim() ?? string.Empty;
        PriceDepositText = string.Format(
            culture,
            L("AdminReview_PriceDepositFormat"),
            CultureFormatting.FormatCurrency(listing.MonthlyRentVnd, culture),
            CultureFormatting.FormatCurrency(listing.DepositVnd, culture));
        MetaText = BuildMetaText(listing, culture);
        AddressText = BuildAddressText(listing.Address, culture);
        DistanceText = BuildDistanceText(listing.Location, culture);
        CoordinatesText = BuildCoordinatesText(listing.Location, culture);
        UtilitiesText = BuildUtilitiesText(listing.Utilities, culture);
        AmenitiesText = BuildAmenitiesText(listing.Amenities, culture);
        HouseRulesText = BuildHouseRulesText(detail.HouseRules, culture);
        DescriptionText = listing.Description?.Trim() ?? string.Empty;

        if (!_landlordContactHidden)
        {
            LandlordName = detail.Landlord.FullName?.Trim() ?? string.Empty;
            LandlordInitials = BuildInitials(LandlordName);
            LandlordPhone = detail.Landlord.PhoneNumber?.Trim() ?? string.Empty;
            IsLandlordVerified = detail.Landlord.IsVerified;
            LandlordVerifiedText = L(detail.Landlord.IsVerified
                ? "AdminReview_Landlord_Verified"
                : "AdminReview_Landlord_Unverified");
        }

        if (rebuildCollections)
        {
            BuildSafetyChecklist(detail);
            BuildPhotoPreviews(detail.Photos);
        }
        else
        {
            foreach (var item in SafetyChecklist)
            {
                item.RefreshLocalizedText();
            }
        }

        OnPropertyChanged(nameof(HasPhotos));
        OnPropertyChanged(nameof(ConfirmedSafetyScoreText));
    }

    private void BuildSafetyChecklist(ModerationRoomDto detail)
    {
        SafetyChecklist.Clear();

        var declared = detail.Listing.SafetyFeatures?.ToHashSet() ?? new HashSet<SafetyFeature>();
        var isReadOnly = Mode != ReviewModerationMode.PendingApproval;

        foreach (var feature in Enum.GetValues<SafetyFeature>())
        {
            SafetyChecklist.Add(new SafetyChecklistItemModel(feature, declared.Contains(feature), isReadOnly));
        }
    }

    private void BuildPhotoPreviews(IReadOnlyList<PhotoDto> photos)
    {
        Photos.Clear();

        var ordered = photos.OrderBy(photo => photo.SortOrder).ToList();
        var overflow = Math.Max(0, ordered.Count - MaxPhotoTiles);
        var visible = ordered.Take(MaxPhotoTiles).ToList();

        for (var index = 0; index < visible.Count; index++)
        {
            var overflowCount = index == MaxPhotoTiles - 1 ? overflow : 0;
            Photos.Add(new ReviewPhotoPreviewItem(visible[index], index + 1, overflowCount));
        }
    }

    private string BuildSubtitle(ModerationRoomDto detail) => Mode switch
    {
        ReviewModerationMode.PendingApproval => string.Format(
            Culture,
            L("AdminReview_Status_PendingFormat"),
            FormatRelativeTime(detail.CreatedAtUtc)),
        ReviewModerationMode.ReReviewChanges => L("AdminReview_Status_Changes"),
        _ => string.Format(Culture, L("AdminReview_StatusFormat"), GetStatusLabel(detail.Status))
    };

    private string FormatRelativeTime(DateTime createdAtUtc)
    {
        var elapsed = _utcNow() - createdAtUtc;
        if (elapsed < TimeSpan.Zero)
        {
            elapsed = TimeSpan.Zero;
        }

        if (elapsed.TotalDays > 7)
        {
            // ui-ux-spec §6 "relative ≤ 7 days, else absolute" (same absolute pattern as AdminReportDetailPageModel).
            // CultureFormatting.FormatDate keeps its own 7-day relative window, so it would answer "7 days ago"
            // for a 7.1-day gap and break the documented rule; the absolute date is formatted directly instead.
            var localCreatedAt = createdAtUtc.Kind == DateTimeKind.Utc ? createdAtUtc.ToLocalTime() : createdAtUtc;
            return CultureFormatting.FormatAbsoluteDate(localCreatedAt, Culture);
        }

        if (elapsed.TotalHours < 1)
        {
            return L("AdminReview_Time_JustNow");
        }

        if (elapsed.TotalDays < 1)
        {
            return string.Format(Culture, L("AdminReview_Time_Hours"), (int)elapsed.TotalHours);
        }

        if (elapsed.TotalDays < 2)
        {
            return L("AdminReview_Time_Yesterday");
        }

        return string.Format(Culture, L("AdminReview_Time_Days"), (int)elapsed.TotalDays);
    }

    private static string BuildMetaText(UpsertListingRequest listing, CultureInfo culture)
    {
        var parts = new List<string>(5)
        {
            CultureFormatting.FormatArea(listing.AreaM2, culture),
            GetRoomTypeLabel(listing.RoomType)
        };

        if (listing.MaxOccupants is > 0)
        {
            parts.Add(string.Format(culture, L("AdminReview_PeopleFormat"), listing.MaxOccupants.Value));
        }

        parts.Add(GetFurnishingLabel(listing.Furnishing));

        if (listing.AvailableFrom.HasValue)
        {
            parts.Add(string.Format(
                culture,
                L("AdminReview_AvailableFrom"),
                CultureFormatting.FormatDate(listing.AvailableFrom.Value, culture)));
        }

        return string.Join(" · ", parts);
    }

    private static string BuildAddressText(AddressDto? address, CultureInfo culture)
    {
        if (address is null)
        {
            return string.Empty;
        }

        var parts = new List<string>(3);
        foreach (var candidate in new[] { address.AddressLine, address.Ward, address.District })
        {
            var trimmed = candidate?.Trim();
            if (!string.IsNullOrEmpty(trimmed))
            {
                parts.Add(trimmed);
            }
        }

        if (parts.Count == 0)
        {
            return string.Empty;
        }

        // UC-41 shows every address field; a missing part is skipped instead of leaving a dangling separator.
        return parts.Count == 3
            ? string.Format(culture, L("AdminReview_AddressFormat"), parts[0], parts[1], parts[2])
            : string.Join(", ", parts);
    }

    private static string BuildCoordinatesText(GeoPointDto? location, CultureInfo culture)
    {
        if (location is null)
        {
            return string.Empty;
        }

        var latitude = location.Latitude.ToString("0.######", CultureInfo.InvariantCulture);
        var longitude = location.Longitude.ToString("0.######", CultureInfo.InvariantCulture);
        return string.Format(culture, L("AdminReview_CoordinatesFormat"), latitude, longitude);
    }

    private string BuildDistanceText(GeoPointDto? location, CultureInfo culture)
    {
        if (location is null)
        {
            return string.Empty;
        }

        var campus = _campusSelection.SelectedCampus;
        var campusName = string.IsNullOrWhiteSpace(campus?.ShortName) ? "ICTU" : campus!.ShortName.Trim();
        var km = HaversineDistanceCalculator.CalculateDistanceKm(
            location.Latitude,
            location.Longitude,
            campus?.Latitude ?? FallbackCampusLatitude,
            campus?.Longitude ?? FallbackCampusLongitude);

        var distance = km < 0.05
            ? string.Format(culture, L("AdminReview_DistanceUnder"), 0.1.ToString("0.0", culture))
            : km.ToString("0.0", culture);

        return string.Format(culture, L("AdminReview_DistanceFormat"), distance, campusName);
    }

    private static string BuildUtilitiesText(UtilitiesDto? utilities, CultureInfo culture)
    {
        if (utilities is null)
        {
            return string.Empty;
        }

        var parts = new List<string>(6);

        if (utilities.ElectricityPriceVndPerKwh is > 0)
        {
            parts.Add(string.Format(
                culture,
                L("AdminReview_Utilities_Electricity"),
                CultureFormatting.FormatCurrency(utilities.ElectricityPriceVndPerKwh.Value, culture)));
        }

        if (utilities.WaterPriceVnd is > 0 && utilities.WaterPriceUnit == WaterPriceUnit.PerPerson)
        {
            parts.Add(string.Format(
                culture,
                L("AdminReview_Utilities_WaterPerPerson"),
                CultureFormatting.FormatCurrency(utilities.WaterPriceVnd.Value, culture)));
        }
        else if (utilities.WaterPriceVnd is > 0 && utilities.WaterPriceUnit == WaterPriceUnit.PerCubicMeter)
        {
            parts.Add(string.Format(
                culture,
                L("AdminReview_Utilities_WaterPerCubicMeter"),
                CultureFormatting.FormatCurrency(utilities.WaterPriceVnd.Value, culture)));
        }
        else if (utilities.WaterPriceUnit == WaterPriceUnit.Included)
        {
            parts.Add(L("AdminReview_Utilities_WaterIncluded"));
        }

        if (utilities.InternetFeeVnd is > 0)
        {
            parts.Add(string.Format(
                culture,
                L("AdminReview_Utilities_Internet"),
                CultureFormatting.FormatCurrency(utilities.InternetFeeVnd.Value, culture)));
        }

        if (utilities.ParkingFeeVnd is > 0)
        {
            parts.Add(string.Format(
                culture,
                L("AdminReview_Utilities_Parking"),
                CultureFormatting.FormatCurrency(utilities.ParkingFeeVnd.Value, culture)));
        }

        if (!string.IsNullOrWhiteSpace(utilities.OtherFeesNote))
        {
            parts.Add(string.Format(
                culture,
                L("AdminReview_Utilities_Other"),
                utilities.OtherFeesNote.Trim()));
        }

        return string.Join(" · ", parts);
    }

    private static string BuildAmenitiesText(IReadOnlyList<Amenity>? amenities, CultureInfo culture)
    {
        if (amenities is null || amenities.Count == 0)
        {
            return string.Empty;
        }

        var labels = amenities
            .Distinct()
            .OrderBy(amenity => amenity)
            .Select(amenity => L($"Amenity_{amenity}"));

        return string.Format(culture, L("AdminReview_AmenitiesFormat"), string.Join(" · ", labels));
    }

    private static string BuildHouseRulesText(HouseRulesDto? rules, CultureInfo culture)
    {
        if (rules is null)
        {
            return string.Empty;
        }

        var clauses = new List<string>(8);

        if (!string.IsNullOrWhiteSpace(rules.QuietHoursStart) && !string.IsNullOrWhiteSpace(rules.QuietHoursEnd))
        {
            clauses.Add(string.Format(
                culture,
                L("AdminReview_HouseRules_QuietHours"),
                rules.QuietHoursStart.Trim(),
                rules.QuietHoursEnd.Trim()));
        }

        if (!string.IsNullOrWhiteSpace(rules.CurfewTime))
        {
            clauses.Add(string.Format(culture, L("AdminReview_HouseRules_Curfew"), rules.CurfewTime.Trim()));
        }

        clauses.Add(string.Format(
            culture,
            L("AdminReview_HouseRules_Guest"),
            GetGuestPolicyLabel(rules.GuestPolicy)));
        clauses.Add(string.Format(
            culture,
            L("AdminReview_HouseRules_Cooking"),
            GetCookingPolicyLabel(rules.CookingPolicy)));
        clauses.Add(string.Format(
            culture,
            L("AdminReview_HouseRules_Parking"),
            L(rules.ParkingAvailable ? "AdminReview_Yes" : "AdminReview_No")));
        clauses.Add(string.Format(
            culture,
            L("AdminReview_HouseRules_Pets"),
            L(rules.PetsAllowed ? "AdminReview_Yes" : "AdminReview_No")));
        clauses.Add(string.Format(
            culture,
            L("AdminReview_HouseRules_Smoking"),
            L(rules.SmokingAllowed ? "AdminReview_Yes" : "AdminReview_No")));

        if (!string.IsNullOrWhiteSpace(rules.OtherRules))
        {
            clauses.Add(string.Format(culture, L("AdminReview_HouseRules_Other"), rules.OtherRules.Trim()));
        }

        return string.Format(culture, L("AdminReview_HouseRules_Summary"), string.Join(" · ", clauses));
    }

    private static string GetStatusLabel(ListingStatus status) => status switch
    {
        ListingStatus.Available => L("AdminReport_ListingStatus_Available"),
        ListingStatus.PendingReview => L("AdminReport_ListingStatus_PendingReview"),
        ListingStatus.Rented => L("AdminReport_ListingStatus_Rented"),
        ListingStatus.Rejected => L("AdminReport_ListingStatus_Rejected"),
        ListingStatus.Suspended => L("AdminReport_ListingStatus_Suspended"),
        ListingStatus.Unpublished => L("AdminReport_ListingStatus_Unpublished"),
        _ => status.ToString()
    };

    private static string GetRoomTypeLabel(RoomType roomType) => roomType switch
    {
        RoomType.BoardingRoom => L("RoomType_BoardingRoom"),
        RoomType.MiniApartment => L("RoomType_MiniApartment"),
        RoomType.WholeHouse => L("RoomType_WholeHouse"),
        RoomType.Dormitory => L("RoomType_Dormitory"),
        _ => roomType.ToString()
    };

    private static string GetFurnishingLabel(Furnishing furnishing) => furnishing switch
    {
        Furnishing.Full => L("Furnishing_Full"),
        Furnishing.Basic => L("Furnishing_Partial"),
        _ => L("Furnishing_None")
    };

    private static string GetGuestPolicyLabel(GuestPolicy policy) => policy switch
    {
        GuestPolicy.DaytimeOnly => L("AdminReview_Guest_DaytimeOnly"),
        GuestPolicy.NotAllowed => L("AdminReview_Guest_NotAllowed"),
        _ => L("AdminReview_Guest_Allowed")
    };

    private static string GetCookingPolicyLabel(CookingPolicy policy) => policy switch
    {
        CookingPolicy.SharedKitchenOnly => L("AdminReview_Cooking_SharedKitchenOnly"),
        CookingPolicy.NotAllowed => L("AdminReview_Cooking_NotAllowed"),
        _ => L("AdminReview_Cooking_Allowed")
    };

    private static string BuildInitials(string fullName)
    {
        var parts = (fullName ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            return "?";
        }

        var first = char.ToUpperInvariant(parts[0][0]);
        return parts.Length == 1
            ? first.ToString()
            : $"{first}{char.ToUpperInvariant(parts[^1][0])}";
    }

    private bool ValidateReason()
    {
        var trimmed = TrimmedReason();
        if (trimmed.Length < MinReasonLength)
        {
            SetReasonError("AdminReview_Reason_RequiredError");
            return false;
        }

        if (trimmed.Length > MaxReasonLength)
        {
            SetReasonError("AdminReview_Reason_LengthError");
            return false;
        }

        ClearReasonError();
        return true;
    }

    private static bool IsReasonWithinBounds(string? value)
    {
        var length = (value ?? string.Empty).Trim().Length;
        return length is >= MinReasonLength and <= MaxReasonLength;
    }

    private string TrimmedReason() => (ReasonText ?? string.Empty).Trim();

    private void SetReasonError(string key)
    {
        _reasonErrorKey = key;
        ReasonErrorMessage = L(key);
    }

    private void ClearReasonError()
    {
        _reasonErrorKey = null;
        ReasonErrorMessage = string.Empty;
    }

    private void ClearSubmitErrors()
    {
        _submitErrorKey = null;
        _lastSubmitException = null;
        SubmitErrorMessage = string.Empty;
        IsVersionConflict = false;
        VersionConflictMessage = string.Empty;
    }

    private async Task CompleteMutationAsync(string toastKey)
    {
        _refreshSignal.MarkDirty();
        await ShowToastAsync(toastKey);
        await _navigation.GoBackAsync();
    }

    private async Task HandleMutationFailureAsync(ApiException ex, CancellationToken ct)
    {
        switch (ex.StatusCode)
        {
            case HttpStatusCode.PreconditionFailed:
                IsVersionConflict = true;
                VersionConflictMessage = L("AdminReview_Error_EtagMismatch");
                await ReloadDetailAsync(ct);
                break;

            case HttpStatusCode.Conflict:
                _submitErrorKey = "AdminReview_Error_StateChanged";
                SubmitErrorMessage = L(_submitErrorKey);
                await ReloadDetailAsync(ct);
                break;

            case HttpStatusCode.NotFound:
                await ShowToastAsync("AdminReview_Toast_Gone");
                _refreshSignal.MarkDirty();
                await _navigation.GoBackAsync();
                break;

            case HttpStatusCode.Unauthorized:
            case HttpStatusCode.Forbidden:
                _lastSubmitException = ex;
                SubmitErrorMessage = ErrorMessageMapper.Map(ex, AppResources.Culture);
                ClearLandlordContact();
                break;

            default:
                _lastSubmitException = ex;
                SubmitErrorMessage = ErrorMessageMapper.Map(ex, AppResources.Culture);
                break;
        }
    }

    private async Task ReloadDetailAsync(CancellationToken ct)
    {
        try
        {
            var detail = await _adminGateway.GetModerationRoomAsync(RoomId, ct);
            ApplyDetail(detail);
        }
        catch (Exception)
        {
            // Keep the current content; the conflict message already tells the Admin to retry.
        }
    }

    private void ClearLandlordContact()
    {
        _landlordContactHidden = true;
        LandlordName = string.Empty;
        LandlordInitials = string.Empty;
        LandlordPhone = string.Empty;
        LandlordVerifiedText = string.Empty;
        IsLandlordVerified = false;
        OnPropertyChanged(nameof(HasLandlordPhone));
    }

    private async Task<bool> ConfirmAsync(string titleKey, string messageKey, params object[] args)
    {
        if (_deviceActions is null)
        {
            return true;
        }

        return await _deviceActions.DisplayAlertAsync(
            L(titleKey),
            string.Format(Culture, L(messageKey), args),
            L(GetAcceptKey(titleKey)),
            L("AdminMod_Cancel"));
    }

    private static string GetAcceptKey(string titleKey) => titleKey switch
    {
        "AdminReview_Confirm_RejectTitle" => "AdminReview_Reject",
        "AdminReview_Confirm_SuspendTitle" => "AdminReview_Suspend",
        "AdminReview_Confirm_AcknowledgeTitle" => "AdminReview_AcknowledgeChanges",
        _ => "AdminReview_Approve"
    };

    private Task ShowToastAsync(string key)
    {
        if (_deviceActions is null)
        {
            return Task.CompletedTask;
        }

        return _deviceActions.DisplayToastAsync(L(key));
    }

    private void SetVersion(long version)
    {
        if (Version == version)
        {
            return;
        }

        Version = version;
        OnPropertyChanged(nameof(Version));
    }

    private static CultureInfo Culture => AppResources.Culture ?? CultureInfo.CurrentCulture;

    private static string L(string key) => AppResources.GetString(key);
}
