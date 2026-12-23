using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using RoomToRentRadar.Converters;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Responses.Listings;
using RoomToRentRadar.Resources.Strings;

namespace RoomToRentRadar.Services.Listings.Core;

public enum MyListingTransitionAction
{
    MarkRented,
    MarkAvailable,
    Unpublish,
    Republish
}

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

public static class MyListingStateRules
{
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

    public static bool RequiresVerifiedLandlord(MyListingTransitionAction action) =>
        action is MyListingTransitionAction.Republish or MyListingTransitionAction.MarkAvailable;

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

    public static string StatusLabelKey(ListingStatus? status) =>
        status is null ? "MyListings_Filter_All" : "MyListings_Status_" + status.Value;
}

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

    public bool HasAnyAction => CanMarkRented || CanMarkAvailable || CanUnpublish || CanRepublish;

    public bool IsLandlordVerified => _isLandlordVerified;

    public bool IsMarkRentedEnabled => CanMarkRented && !IsActionBusy;

    public bool IsMarkAvailableEnabled => CanMarkAvailable && !IsActionBusy && IsLandlordVerified;

    public bool IsUnpublishEnabled => CanUnpublish && !IsActionBusy;

    public bool IsRepublishEnabled => CanRepublish && !IsActionBusy && IsLandlordVerified;

    public bool IsEditHouseRulesEnabled => CanEditHouseRules && !IsActionBusy;

    public bool ShowRequiresVerifiedHint =>
        !IsLandlordVerified && (CanRepublish || CanMarkAvailable);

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
        var effective = AppCulture.Resolve(culture);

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
