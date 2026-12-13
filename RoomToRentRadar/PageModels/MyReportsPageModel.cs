using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Fonts;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Converters;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.PageModels.Base;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Responses.Reports;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Navigation.Core;

namespace RoomToRentRadar.PageModels;

/// <summary>Selectable status filter chip for <c>SCR-ACC-04</c> (US18 AC3, UC-26).</summary>
public sealed partial class MyReportStatusFilterChip : ObservableObject
{
    public ReportStatus? Status { get; }
    public string AutomationId { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibilityText))]
    public partial string Label { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibilityText))]
    public partial bool IsSelected { get; set; }

    public string AccessibilityText => IsSelected
        ? $"{Label}, {AppResources.GetString("Campus_Row_Selected")}"
        : Label;

    public MyReportStatusFilterChip(ReportStatus? status, bool isSelected, string automationId)
    {
        Status = status;
        IsSelected = isSelected;
        AutomationId = automationId;
        RefreshLocalizedText();
    }

    public void RefreshLocalizedText()
    {
        Label = Status switch
        {
            null => AppResources.GetString("MyReports_Filter_All"),
            ReportStatus.Open => AppResources.GetString("MyReports_Status_Open"),
            ReportStatus.ActionTaken => AppResources.GetString("MyReports_Status_ActionTaken"),
            ReportStatus.Dismissed => AppResources.GetString("MyReports_Status_Dismissed"),
            _ => Status.Value.ToString()
        };
        OnPropertyChanged(nameof(AccessibilityText));
    }
}

/// <summary>Selectable target-type filter chip for <c>SCR-ACC-04</c> (US18 AC3, UC-26).</summary>
public sealed partial class MyReportTypeFilterChip : ObservableObject
{
    public ReportTargetType? TargetType { get; }
    public string AutomationId { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibilityText))]
    public partial string Label { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibilityText))]
    public partial bool IsSelected { get; set; }

    public string AccessibilityText => IsSelected
        ? $"{Label}, {AppResources.GetString("Campus_Row_Selected")}"
        : Label;

    public MyReportTypeFilterChip(ReportTargetType? targetType, bool isSelected, string automationId)
    {
        TargetType = targetType;
        IsSelected = isSelected;
        AutomationId = automationId;
        RefreshLocalizedText();
    }

    public void RefreshLocalizedText()
    {
        Label = TargetType switch
        {
            null => AppResources.GetString("MyReports_Filter_AllTypes"),
            ReportTargetType.Listing => AppResources.GetString("MyReports_TargetType_Listing"),
            ReportTargetType.User => AppResources.GetString("MyReports_TargetType_User"),
            _ => TargetType.Value.ToString()
        };
        OnPropertyChanged(nameof(AccessibilityText));
    }
}

/// <summary>Single report history card view-model for <c>SCR-ACC-04</c> (US18 AC3, UC-26, BR-RPT-07).</summary>
public sealed partial class MyReportCardItem : ObservableObject
{
    public MyReportCardItem(MyReportDto dto, bool isHighlighted = false)
    {
        Dto = dto ?? throw new ArgumentNullException(nameof(dto));
        IsHighlighted = isHighlighted;
        RefreshLocalizedText();
    }

    public MyReportDto Dto { get; }
    public string Id => Dto.Id;
    public ReportTargetType TargetType => Dto.TargetType;
    public string TargetId => Dto.TargetId;
    public string TargetSummary => Dto.TargetSummary;
    public ReportReason Reason => Dto.Reason;
    public string? Note => Dto.Note;
    public ReportStatus Status => Dto.Status;
    public DateTime CreatedAtUtc => Dto.CreatedAtUtc;
    public DateTime? ResolvedAtUtc => Dto.ResolvedAtUtc;
    public string? ResolutionNote => Dto.ResolutionNote;

    public bool HasNote => !string.IsNullOrWhiteSpace(Dto.Note);
    public bool IsResolved => Dto.Status != ReportStatus.Open;
    public bool HasResolutionNote => IsResolved && !string.IsNullOrWhiteSpace(Dto.ResolutionNote);
    public bool HasResolvedAt => IsResolved && Dto.ResolvedAtUtc.HasValue;
    public bool ShowAdminResponseBox => HasResolutionNote || HasResolvedAt;
    public bool CanOpenListing => Dto.TargetType == ReportTargetType.Listing && !string.IsNullOrWhiteSpace(Dto.TargetId);

    public bool IsStatusOpen => Dto.Status == ReportStatus.Open;
    public bool IsStatusActionTaken => Dto.Status == ReportStatus.ActionTaken;
    public bool IsStatusDismissed => Dto.Status == ReportStatus.Dismissed;

    public string TargetTypeGlyph => Dto.TargetType == ReportTargetType.Listing
        ? FluentUI.home_24_regular
        : FluentUI.person_24_regular;

    [ObservableProperty]
    public partial bool IsHighlighted { get; set; }

    [ObservableProperty]
    public partial string TargetTypeLabel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string StatusLabel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ReasonLabel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SubmittedAtText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string YourNoteHeadingText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string AdminResponseHeadingText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ResolvedAtText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ViewListingText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string AccessibilityText { get; set; } = string.Empty;

    public void RefreshLocalizedText()
    {
        var culture = AppResources.Culture ?? CultureInfo.CurrentUICulture;

        TargetTypeLabel = Dto.TargetType == ReportTargetType.Listing
            ? AppResources.GetString("MyReports_TargetType_Listing", culture)
            : AppResources.GetString("MyReports_TargetType_User", culture);

        StatusLabel = Dto.Status switch
        {
            ReportStatus.Open => AppResources.GetString("MyReports_Status_Open", culture),
            ReportStatus.ActionTaken => AppResources.GetString("MyReports_Status_ActionTaken", culture),
            ReportStatus.Dismissed => AppResources.GetString("MyReports_Status_Dismissed", culture),
            _ => Dto.Status.ToString()
        };

        ReasonLabel = GetReasonLabel(Dto.Reason, culture);

        var submittedFormatted = FormatTimestamp(Dto.CreatedAtUtc, culture);
        SubmittedAtText = string.Format(
            culture,
            AppResources.GetString("MyReports_SubmittedOnFormat", culture),
            submittedFormatted);

        YourNoteHeadingText = AppResources.GetString("MyReports_YourNote_Heading", culture);
        AdminResponseHeadingText = AppResources.GetString("MyReports_AdminResponse_Heading", culture);
        ViewListingText = AppResources.GetString("MyReports_ViewListing", culture);

        if (HasResolvedAt)
        {
            var resolvedFormatted = FormatTimestamp(Dto.ResolvedAtUtc!.Value, culture);
            ResolvedAtText = string.Format(
                culture,
                AppResources.GetString("MyReports_ResolvedOnFormat", culture),
                resolvedFormatted);
        }
        else
        {
            ResolvedAtText = string.Empty;
        }

        var parts = new List<string>(5)
        {
            TargetTypeLabel,
            TargetSummary,
            StatusLabel,
            ReasonLabel,
            SubmittedAtText
        };
        if (HasResolutionNote)
        {
            parts.Add($"{AdminResponseHeadingText}: {ResolutionNote}");
        }

        AccessibilityText = string.Join(". ", parts);
    }

    public static string GetReasonLabel(ReportReason reason, CultureInfo? culture = null) => reason switch
    {
        ReportReason.Scam => AppResources.GetString("ReportReason_Scam", culture),
        ReportReason.IncorrectInformation => AppResources.GetString("ReportReason_IncorrectInformation", culture),
        ReportReason.AlreadyRented => AppResources.GetString("ReportReason_AlreadyRented", culture),
        ReportReason.Duplicate => AppResources.GetString("ReportReason_Duplicate", culture),
        ReportReason.InappropriateContent => AppResources.GetString("ReportReason_InappropriateContent", culture),
        ReportReason.Harassment => AppResources.GetString("ReportReason_Harassment", culture),
        ReportReason.Spam => AppResources.GetString("ReportReason_Spam", culture),
        ReportReason.FakeProfile => AppResources.GetString("ReportReason_FakeProfile", culture),
        ReportReason.Other => AppResources.GetString("ReportReason_Other", culture),
        _ => reason.ToString()
    };

    private static string FormatTimestamp(DateTime utcDateTime, CultureInfo culture)
    {
        var local = utcDateTime.Kind == DateTimeKind.Utc
            ? utcDateTime.ToLocalTime()
            : utcDateTime;
        var datePart = CultureFormatting.FormatDate(local, culture);
        var timePart = CultureFormatting.FormatTime(local, culture);
        var format = AppResources.GetString("Notifications_TimestampFormat", culture);
        return string.Format(culture, format, datePart, timePart);
    }
}

/// <summary>
/// Presentation PageModel for <c>SCR-ACC-04</c> My Reports history &amp; status tracking
/// (US18 AC3–AC4, UC-26, BR-RPT-07, BR-RPT-08, US15).
/// </summary>
#if !UNIT_TESTS
[QueryProperty(nameof(HighlightedReportId), "reportId")]
#endif
public sealed partial class MyReportsPageModel : BasePageModel
{
    public const int DefaultPageSize = 20;

    private readonly IReportGateway _reportGateway;
    private readonly INavigationService _navigation;
    private readonly ICampusSelectionService? _campusSelection;

    private readonly List<MyReportDto> _loadedDtos = [];
    private int _loadedPage;
    private bool _hasMorePages;
    private int _filterGeneration;
    private bool _isNavigating;

    public MyReportsPageModel(
        IReportGateway reportGateway,
        INavigationService navigation,
        ICampusSelectionService? campusSelection = null)
    {
        _reportGateway = reportGateway ?? throw new ArgumentNullException(nameof(reportGateway));
        _navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));
        _campusSelection = campusSelection;

        StatusFilters =
        [
            new MyReportStatusFilterChip(null, isSelected: true, "MyReportsFilterStatusAll"),
            new MyReportStatusFilterChip(ReportStatus.Open, isSelected: false, "MyReportsFilterStatusOpen"),
            new MyReportStatusFilterChip(ReportStatus.ActionTaken, isSelected: false, "MyReportsFilterStatusActionTaken"),
            new MyReportStatusFilterChip(ReportStatus.Dismissed, isSelected: false, "MyReportsFilterStatusDismissed")
        ];

        TypeFilters =
        [
            new MyReportTypeFilterChip(null, isSelected: true, "MyReportsFilterTypeAll"),
            new MyReportTypeFilterChip(ReportTargetType.Listing, isSelected: false, "MyReportsFilterTypeListing"),
            new MyReportTypeFilterChip(ReportTargetType.User, isSelected: false, "MyReportsFilterTypeUser")
        ];
    }

    public ObservableCollection<MyReportCardItem> Reports { get; } = [];
    public ObservableCollection<MyReportStatusFilterChip> StatusFilters { get; }
    public ObservableCollection<MyReportTypeFilterChip> TypeFilters { get; }

    [ObservableProperty]
    public partial string HighlightedReportId { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActiveFilter))]
    [NotifyPropertyChangedFor(nameof(EmptyTitleText))]
    [NotifyPropertyChangedFor(nameof(EmptyMessageText))]
    [NotifyPropertyChangedFor(nameof(EmptyActionText))]
    public partial ReportStatus? SelectedStatus { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActiveFilter))]
    [NotifyPropertyChangedFor(nameof(EmptyTitleText))]
    [NotifyPropertyChangedFor(nameof(EmptyMessageText))]
    [NotifyPropertyChangedFor(nameof(EmptyActionText))]
    public partial ReportTargetType? SelectedTargetType { get; set; }

    [ObservableProperty]
    public partial bool IsLoadingMore { get; set; }

    [ObservableProperty]
    public partial bool IsLoadMoreFailed { get; set; }

    public bool HasActiveFilter => SelectedStatus.HasValue || SelectedTargetType.HasValue;

    public string TitleText => AppResources.GetString("MyReports_Title");
    public string BackDescription => AppResources.GetString("MyReports_Back_Description");
    public string StatusFilterLabelText => AppResources.GetString("MyReports_FilterLabel_Status");
    public string TypeFilterLabelText => AppResources.GetString("MyReports_FilterLabel_Type");
    public string LoadMoreErrorText => AppResources.GetString("Explore_LoadMoreError");
    public string RetryText => AppResources.GetString("State_Retry");

    public string EmptyTitleText => HasActiveFilter
        ? AppResources.GetString("MyReports_FilteredEmpty_Title")
        : AppResources.GetString("MyReports_Empty_Title");

    public string EmptyMessageText => HasActiveFilter
        ? AppResources.GetString("MyReports_FilteredEmpty_Message")
        : AppResources.GetString("MyReports_Empty_Message");

    public string EmptyActionText => HasActiveFilter
        ? AppResources.GetString("MyReports_ClearFilters")
        : string.Empty;

    partial void OnHighlightedReportIdChanged(string value)
    {
        var normalized = NormalizeId(value);
        foreach (var item in Reports)
        {
            item.IsHighlighted = !string.IsNullOrEmpty(normalized)
                && string.Equals(item.Id, normalized, StringComparison.Ordinal);
        }
    }

    public Task AppearAsync()
    {
        return RunAsync(LoadFirstPageAsync);
    }

    [RelayCommand]
    private Task RefreshAsync()
    {
        return RunAsync(LoadFirstPageAsync, isRefresh: true);
    }

    [RelayCommand]
    private Task SelectStatusFilterAsync(MyReportStatusFilterChip? chip)
    {
        if (chip is null || SelectedStatus == chip.Status)
        {
            return Task.CompletedTask;
        }

        SelectedStatus = chip.Status;
        SyncFilterSelections();
        return ReloadForFilterChangeAsync();
    }

    [RelayCommand]
    private Task SelectTypeFilterAsync(MyReportTypeFilterChip? chip)
    {
        if (chip is null || SelectedTargetType == chip.TargetType)
        {
            return Task.CompletedTask;
        }

        SelectedTargetType = chip.TargetType;
        SyncFilterSelections();
        return ReloadForFilterChangeAsync();
    }

    [RelayCommand]
    private Task ClearFiltersAsync()
    {
        if (!HasActiveFilter)
        {
            return Task.CompletedTask;
        }

        SelectedStatus = null;
        SelectedTargetType = null;
        SyncFilterSelections();
        return ReloadForFilterChangeAsync();
    }

    [RelayCommand]
    private async Task LoadMoreAsync()
    {
        if (!_hasMorePages || IsLoadingMore || IsLoading || IsRefreshing || IsLoadMoreFailed)
        {
            return;
        }

        var nextPage = _loadedPage + 1;
        var generation = _filterGeneration;
        var status = SelectedStatus;
        var targetType = SelectedTargetType;

        IsLoadingMore = true;
        IsLoadMoreFailed = false;

        try
        {
            var page = await _reportGateway.ListMyReportsAsync(status, targetType, nextPage, DefaultPageSize);
            if (generation != _filterGeneration)
            {
                return;
            }

            AppendPage(page, nextPage);
        }
        catch (Exception)
        {
            if (generation == _filterGeneration)
            {
                IsLoadMoreFailed = true;
            }
        }
        finally
        {
            IsLoadingMore = false;
        }
    }

    [RelayCommand]
    private Task RetryLoadMoreAsync()
    {
        IsLoadMoreFailed = false;
        return LoadMoreAsync();
    }

    [RelayCommand]
    private async Task OpenListingAsync(MyReportCardItem? item)
    {
        if (item is null || !item.CanOpenListing || _isNavigating)
        {
            return;
        }

        _isNavigating = true;
        try
        {
            var escapedRoomId = Uri.EscapeDataString(item.TargetId.Trim());
            var campusId = _campusSelection?.SelectedCampusId;
            var route = string.IsNullOrWhiteSpace(campusId)
                ? $"{AppRoutes.RoomDetail}?roomId={escapedRoomId}"
                : $"{AppRoutes.RoomDetail}?roomId={escapedRoomId}&campusId={Uri.EscapeDataString(campusId.Trim())}";

            await _navigation.GoToAsync(route);
        }
        finally
        {
            _isNavigating = false;
        }
    }

    [RelayCommand]
    private Task CloseAsync() => _navigation.GoBackAsync();

    protected override void OnLanguageChanged()
    {
        OnPropertyChanged(nameof(TitleText));
        OnPropertyChanged(nameof(BackDescription));
        OnPropertyChanged(nameof(StatusFilterLabelText));
        OnPropertyChanged(nameof(TypeFilterLabelText));
        OnPropertyChanged(nameof(LoadMoreErrorText));
        OnPropertyChanged(nameof(RetryText));
        OnPropertyChanged(nameof(EmptyTitleText));
        OnPropertyChanged(nameof(EmptyMessageText));
        OnPropertyChanged(nameof(EmptyActionText));

        foreach (var chip in StatusFilters)
        {
            chip.RefreshLocalizedText();
        }

        foreach (var chip in TypeFilters)
        {
            chip.RefreshLocalizedText();
        }

        foreach (var item in Reports)
        {
            item.RefreshLocalizedText();
        }
    }

    private Task ReloadForFilterChangeAsync()
    {
        _filterGeneration++;
        IsLoadMoreFailed = false;
        return RunAsync(LoadFirstPageAsync);
    }

    private async Task<bool> LoadFirstPageAsync()
    {
        var generation = _filterGeneration;
        var status = SelectedStatus;
        var targetType = SelectedTargetType;

        IsLoadMoreFailed = false;
        var page = await _reportGateway.ListMyReportsAsync(status, targetType, pageNumber: 1, pageSize: DefaultPageSize);

        if (generation != _filterGeneration)
        {
            return _loadedDtos.Count > 0;
        }

        _loadedDtos.Clear();
        Reports.Clear();

        AppendPage(page, pageNumber: 1);
        return _loadedDtos.Count > 0;
    }

    private void AppendPage(PagedResult<MyReportDto> page, int pageNumber)
    {
        var normalizedHighlight = NormalizeId(HighlightedReportId);
        foreach (var dto in page.Items)
        {
            if (_loadedDtos.Any(existing => string.Equals(existing.Id, dto.Id, StringComparison.Ordinal)))
            {
                continue;
            }

            _loadedDtos.Add(dto);
            var isHighlighted = !string.IsNullOrEmpty(normalizedHighlight)
                && string.Equals(dto.Id, normalizedHighlight, StringComparison.Ordinal);
            Reports.Add(new MyReportCardItem(dto, isHighlighted));
        }

        _loadedPage = pageNumber;
        _hasMorePages = _loadedDtos.Count < page.TotalCount && page.Items.Count > 0;
    }

    private void SyncFilterSelections()
    {
        foreach (var chip in StatusFilters)
        {
            chip.IsSelected = chip.Status == SelectedStatus;
        }

        foreach (var chip in TypeFilters)
        {
            chip.IsSelected = chip.TargetType == SelectedTargetType;
        }
    }

    private static string NormalizeId(string? value) =>
        string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim();
}
