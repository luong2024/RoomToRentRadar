using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using RoomToRentRadar.Converters;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Responses.Listings;
using RoomToRentRadar.Resources.Strings;

namespace RoomToRentRadar.Services.Listings.Core;

/// <summary>The four self-service transitions a landlord can trigger on SCR-LL-01 (UC-33).</summary>
public enum MyListingTransitionAction
{
    MarkRented,
    MarkAvailable,
    Unpublish,
    Republish
}

/// <summary>Profile load state of SCR-LL-01 (BR-AUTH-03); a network failure is never "unverified".</summary>
public enum LandlordProfileState
{
    Checking,
    LoadedCached,
    Confirmed,
    CachedOffline,
    Error,
    Guest,
    ForbiddenRole
}

/// <summary>
/// Pure mapping of <see cref="ListingStatus"/> to the actions a landlord may run (BR-LST-04 / ADR-011).
/// Kept free of MAUI types so the PageModel and unit tests can share it.
/// </summary>
public static class MyListingStateRules
{
    /// <summary>True only for the transitions the current status allows.</summary>
    public static bool CanApply(ListingStatus status, MyListingTransitionAction action)
    {
        return status switch
        {
            ListingStatus.Available => action is MyListingTransitionAction.MarkRented or MyListingTransitionAction.Unpublish,
            ListingStatus.Rented => action is MyListingTransitionAction.MarkAvailable or MyListingTransitionAction.Unpublish,
            ListingStatus.Unpublished => action == MyListingTransitionAction.Republish,
            _ => false
        };
    }

    /// <summary>Republish and MarkAvailable require <c>VerifiedLandlordPolicy</c> (BR-AUTH-03, BR-LST-06, ADR-011 §1).</summary>
    public static bool RequiresVerifiedLandlord(MyListingTransitionAction action) =>
        action is MyListingTransitionAction.Republish or MyListingTransitionAction.MarkAvailable;

    /// <summary>
    /// "All" chip count. Sums every status count when the server supplied them; otherwise falls back to
    /// <paramref name="totalCount"/> only for the unfiltered view, so a filtered page never reuses its own total.
    /// </summary>
    public static int ComputeAllCount(
        IReadOnlyDictionary<ListingStatus, int>? countsByStatus,
        int totalCount,
        ListingStatus? selectedStatus)
    {
        if (countsByStatus is { Count: > 0 })
        {
            var sum = 0;
            foreach (var value in countsByStatus.Values)
            {
                sum += value;
            }

            return sum;
        }

        return selectedStatus is null ? totalCount : 0;
    }

    /// <summary>Localized status key; the null status is the "All" filter chip.</summary>
    public static string StatusLabelKey(ListingStatus? status) =>
        status is null ? "MyListings_Filter_All" : "MyListings_Status_" + status.Value;
}

/// <summary>One status filter chip of SCR-LL-01; <see cref="Label"/> follows the current UI language.</summary>
public sealed partial class MyListingStatusChipItem : ObservableObject
{
    private int _count;
    private bool _isSelected;

    public MyListingStatusChipItem(ListingStatus? status, int count = 0)
    {
        Status = status;
        Label = AppResources.GetString(MyListingStateRules.StatusLabelKey(status));
        _count = count;
    }

    public ListingStatus? Status { get; }

    public string Label { get; private set; }

    /// <summary>Server count for this status; always shown, including when zero.</summary>
    public int Count
    {
        get => _count;
        set
        {
            if (SetProperty(ref _count, value))
            {
                OnPropertyChanged(nameof(DisplayText));
            }
        }
    }

    /// <summary>Localized chip text such as "Live (3)" or "Đang hiển thị (3)".</summary>
    public string DisplayText =>
        string.Format(CultureInfo.CurrentCulture, AppResources.GetString("MyListings_ChipFormat"), Label, Count);

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    public void RefreshLocalized(CultureInfo? culture = null)
    {
        Label = AppResources.GetString(MyListingStateRules.StatusLabelKey(Status), culture);
        OnPropertyChanged(nameof(Label));
        OnPropertyChanged(nameof(DisplayText));
    }
}

/// <summary>One listing card of SCR-LL-01. Localized text is recomputed by <see cref="RefreshLocalized"/>.</summary>
public sealed partial class MyListingCardItem : ObservableObject
{
    private readonly MyListingSummaryDto _dto;

    private bool _isLandlordVerified;
    private bool _isActionBusy;

    private string _statusLabel = string.Empty;
    private string _priceText = string.Empty;
    private string _updatedText = string.Empty;
    private string _statusReasonText = string.Empty;
    private string _accessibilityText = string.Empty;

    public MyListingCardItem(MyListingSummaryDto dto, bool isLandlordVerified, CultureInfo? culture = null)
    {
        _dto = dto ?? throw new ArgumentNullException(nameof(dto));
        _isLandlordVerified = isLandlordVerified;
        RefreshLocalized(culture);
    }

    public string Id => _dto.Id;

    public ListingStatus Status => _dto.Status;

    public string Title => _dto.Title;

    public string? CoverUrl => _dto.CoverThumbUrl;

    /// <summary>Only absolute http(s) photo addresses are loaded; anything else shows the placeholder (BR-MED-05).</summary>
    public Uri? CoverUri =>
        Uri.TryCreate(CoverUrl, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            ? uri
            : null;

    public bool HasCover => CoverUri is not null;

    public string StatusLabel => _statusLabel;

    public string PriceText => _priceText;

    public string UpdatedText => _updatedText;

    public string? StatusReason => _dto.StatusReason;

    public bool HasStatusReason => !string.IsNullOrWhiteSpace(StatusReason);

    public string StatusReasonText => _statusReasonText;

    public bool CanMarkRented => MyListingStateRules.CanApply(Status, MyListingTransitionAction.MarkRented);

    public bool CanMarkAvailable => MyListingStateRules.CanApply(Status, MyListingTransitionAction.MarkAvailable);

    public bool CanUnpublish => MyListingStateRules.CanApply(Status, MyListingTransitionAction.Unpublish);

    public bool CanRepublish => MyListingStateRules.CanApply(Status, MyListingTransitionAction.Republish);

    public bool CanEditHouseRules => Status != ListingStatus.Suspended;

    /// <summary>True when the status allows at least one self-service transition; hides the empty action row.</summary>
    public bool HasAnyAction => CanMarkRented || CanMarkAvailable || CanUnpublish || CanRepublish;

    /// <summary>Account verification, never the listing's own <c>IsVerified</c> flag.</summary>
    public bool IsLandlordVerified => _isLandlordVerified;

    public bool IsMarkRentedEnabled => CanMarkRented && !IsActionBusy;

    public bool IsMarkAvailableEnabled => CanMarkAvailable && !IsActionBusy && IsLandlordVerified;

    public bool IsUnpublishEnabled => CanUnpublish && !IsActionBusy;

    public bool IsRepublishEnabled => CanRepublish && !IsActionBusy && IsLandlordVerified;

    public bool IsEditHouseRulesEnabled => CanEditHouseRules && !IsActionBusy;

    /// <summary>Shows the verification hint when a visible action is locked (BR-AUTH-03).</summary>
    public bool ShowRequiresVerifiedHint =>
        !IsLandlordVerified && (CanRepublish || CanMarkAvailable);

    /// <summary>True while this card's transition is running; disables every action on the card.</summary>
    public bool IsActionBusy
    {
        get => _isActionBusy;
        set
        {
            if (SetProperty(ref _isActionBusy, value))
            {
                OnPropertyChanged(nameof(IsMarkRentedEnabled));
                OnPropertyChanged(nameof(IsMarkAvailableEnabled));
                OnPropertyChanged(nameof(IsUnpublishEnabled));
                OnPropertyChanged(nameof(IsRepublishEnabled));
                OnPropertyChanged(nameof(IsEditHouseRulesEnabled));
            }
        }
    }

    /// <summary>Screen-reader summary of the card: title, status and price.</summary>
    public string AccessibilityText => _accessibilityText;

    public void SetLandlordVerified(bool value)
    {
        if (_isLandlordVerified == value)
        {
            return;
        }

        _isLandlordVerified = value;
        OnPropertyChanged(nameof(IsLandlordVerified));
        OnPropertyChanged(nameof(IsMarkAvailableEnabled));
        OnPropertyChanged(nameof(IsRepublishEnabled));
        OnPropertyChanged(nameof(ShowRequiresVerifiedHint));
    }

    public void RefreshLocalized(CultureInfo? culture = null)
    {
        var effective = culture ?? AppResources.Culture ?? CultureInfo.CurrentCulture;

        _statusLabel = AppResources.GetString(MyListingStateRules.StatusLabelKey(Status), effective);
        _priceText = CultureFormatting.FormatMonthlyPrice(_dto.MonthlyRentVnd, effective);

        var updatedLocal = DateTime.SpecifyKind(_dto.LastUpdatedAtUtc, DateTimeKind.Utc).ToLocalTime();
        _updatedText = string.Format(
            effective,
            AppResources.GetString("MyListings_UpdatedFormat", effective),
            CultureFormatting.FormatDate(updatedLocal, effective));

        _statusReasonText = HasStatusReason
            ? string.Format(
                effective,
                AppResources.GetString("MyListings_StatusReasonFormat", effective),
                StatusReason)
            : string.Empty;

        _accessibilityText = string.Format(
            effective,
            AppResources.GetString("MyListings_Card_DescriptionFormat", effective),
            Title,
            _statusLabel,
            _priceText);

        OnPropertyChanged(nameof(StatusLabel));
        OnPropertyChanged(nameof(PriceText));
        OnPropertyChanged(nameof(UpdatedText));
        OnPropertyChanged(nameof(StatusReasonText));
        OnPropertyChanged(nameof(HasStatusReason));
        OnPropertyChanged(nameof(StatusReason));
        OnPropertyChanged(nameof(AccessibilityText));
    }
}
