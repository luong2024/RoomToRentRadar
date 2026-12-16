using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Abstractions.Rooms;
using RoomToRentRadar.PageModels.Base;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Compare.Core;
using RoomToRentRadar.Services.Device.Core;
using RoomToRentRadar.Services.Maps.Core;
using RoomToRentRadar.Services.Navigation.Core;
using RoomToRentRadar.Services.Search.Core;
using ViewState = RoomToRentRadar.PageModels.Base.ViewState;

namespace RoomToRentRadar.PageModels;

/// <summary>
/// SCR-CMP-01 side-by-side room comparison screen (US10 AC1–AC3, UC-13, UC-14, BR-CPR-01..04).
/// </summary>
public partial class ComparePageModel : BasePageModel
{
    private readonly IRoomComparisonGateway _comparisonGateway;
    private readonly ICompareTrayService _trayService;
    private readonly INavigationService _navigation;
    private readonly ICampusSelectionService _campusSelection;
    private readonly IComparisonImageRenderer _imageRenderer;
    private readonly IComparisonExportFileService _exportFileService;
    private readonly IShareService _shareService;
    private readonly IDeviceActions? _deviceActions;
    private readonly ISearchCriteriaStore? _searchCriteriaStore;
    private readonly Func<DateTime> _localNow;

    private ComparisonDto? _lastComparison;

    public ObservableCollection<ComparisonColumnModel> Columns { get; } = [];

    /// <summary>Full unfiltered rows built from the latest comparison response.</summary>
    public ObservableCollection<ComparisonRowModel> Rows { get; } = [];

    /// <summary>Rows currently visible on screen after applying Differences-only and Breakdown expansion state.</summary>
    public ObservableCollection<ComparisonRowModel> VisibleRows { get; } = [];

    public ObservableCollection<CompareTrayItem> TrayItems { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShareButtonText))]
    [NotifyPropertyChangedFor(nameof(CanShare))]
    public partial bool IsSharing { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotFoundStateVisible))]
    [NotifyPropertyChangedFor(nameof(IsGenericErrorStateVisible))]
    public partial bool IsNotFoundError { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PageSubtitleText))]
    public partial string CampusName { get; set; } = "ICTU";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanShare))]
    [NotifyPropertyChangedFor(nameof(IsTableVisible))]
    [NotifyPropertyChangedFor(nameof(HasCostBreakdown))]
    [NotifyPropertyChangedFor(nameof(HasIncompleteUtilities))]
    public partial ComparisonTableModel? CurrentTable { get; set; }

    [ObservableProperty]
    public partial bool ShowDifferencesOnly { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BreakdownToggleText))]
    public partial bool IsCostBreakdownExpanded { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasInsightsBanner))]
    public partial ComparisonInsightsSummaryModel Insights { get; set; } = ComparisonInsightsSummaryModel.Empty;

    [ObservableProperty]
    public partial bool HasFilteredRowsEmpty { get; set; }

    public bool HasSingleTrayItem => TrayItems.Count == 1;

    public bool IsLoadingStateVisible => State == ViewState.Loading;

    public bool IsEmptyStateVisible => State == ViewState.Empty;

    public bool IsNotFoundStateVisible => State == ViewState.Error && IsNotFoundError;

    public bool IsGenericErrorStateVisible => State == ViewState.Error && !IsNotFoundError;

    public bool IsOfflineBannerVisible => State == ViewState.Offline;

    public bool IsTableVisible => State is ViewState.Content or ViewState.Offline && CurrentTable is not null;

    public bool CanShare => IsTableVisible && !IsSharing;

    public bool HasInsightsBanner => Insights.HasAnyContent;

    public bool HasCostBreakdown => CurrentTable?.HasCostBreakdown == true;

    public bool HasIncompleteUtilities => CurrentTable?.HasIncompleteUtilities == true;

    public string PageTitleText => AppResources.GetString("Compare_Title");

    public string PageSubtitleText => string.Format(
        Culture,
        AppResources.GetString("Compare_SubtitleCampus"),
        CampusName);

    public string EmptyTitleText => AppResources.GetString("Compare_Empty_Title");

    public string EmptyMessageText => AppResources.GetString("Compare_Empty_Message");

    public string EmptyActionText => AppResources.GetString("Compare_Empty_Action");

    public string SelectedSectionTitleText => string.Format(
        Culture,
        AppResources.GetString("Compare_SelectedSectionTitle"),
        TrayItems.Count);

    public string RemoveText => AppResources.GetString("Compare_RemoveRoom");

    public string ShareButtonText => AppResources.GetString(IsSharing ? "Compare_Sharing" : "Compare_ShareAsImage");

    public string NotFoundTitleText => AppResources.GetString("Compare_NotFound_Title");

    public string NotFoundMessageText => AppResources.GetString("Compare_NotFound_Message");

    public string NotFoundActionText => AppResources.GetString("Compare_NotFound_Action");

    public string RetryText => AppResources.GetString("State_Retry");

    public string InsightsTitleText => AppResources.GetString("Compare_Insights_Title");

    public string DifferencesOnlyText => AppResources.GetString("Compare_Filter_DifferencesOnly");

    public string AllIdenticalTitleText => AppResources.GetString("Compare_Filter_AllIdenticalTitle");

    public string ShowAllRowsText => AppResources.GetString("Compare_Filter_ShowAll");

    public string BreakdownToggleText => AppResources.GetString(
        IsCostBreakdownExpanded ? "Compare_Breakdown_ToggleHide" : "Compare_Breakdown_ToggleShow");

    public string IncompleteBadgeText => AppResources.GetString("Compare_Breakdown_IncompleteBadge");

    public string CriteriaHeaderText => AppResources.GetString("Compare_Header_LabelColumn");

    public IReadOnlyDictionary<ComparisonSectionKind, string> SectionTitles =>
        ComparisonTableBuilder.BuildSectionTitles(Culture);

    private static CultureInfo Culture => AppResources.Culture ?? CultureInfo.CurrentCulture;

    public ComparePageModel(
        IRoomComparisonGateway comparisonGateway,
        ICompareTrayService trayService,
        INavigationService navigation,
        ICampusSelectionService campusSelection,
        IComparisonImageRenderer imageRenderer,
        IComparisonExportFileService exportFileService,
        IShareService shareService,
        IDeviceActions? deviceActions = null,
        ISearchCriteriaStore? searchCriteriaStore = null,
        Func<DateTime>? localNow = null)
    {
        _comparisonGateway = comparisonGateway ?? throw new ArgumentNullException(nameof(comparisonGateway));
        _trayService = trayService ?? throw new ArgumentNullException(nameof(trayService));
        _navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));
        _campusSelection = campusSelection ?? throw new ArgumentNullException(nameof(campusSelection));
        _imageRenderer = imageRenderer ?? throw new ArgumentNullException(nameof(imageRenderer));
        _exportFileService = exportFileService ?? throw new ArgumentNullException(nameof(exportFileService));
        _shareService = shareService ?? throw new ArgumentNullException(nameof(shareService));
        _deviceActions = deviceActions;
        _searchCriteriaStore = searchCriteriaStore;
        _localNow = localNow ?? (() => DateTime.Now);

        _ = new WeakCompareTraySubscription<ComparePageModel>(
            this,
            _trayService,
            static target => target.SyncTraySnapshot());
    }

    public async Task InitializeAsync()
    {
        await _trayService.EnsureLoadedAsync();
        SyncTraySnapshot();
        CampusName = ResolveCampusDisplayName();
        await RunAsync(LoadComparisonAsync);
    }

    [RelayCommand]
    private void ToggleDifferencesOnly()
    {
        var next = !ShowDifferencesOnly;
        RefreshVisibleRows(CurrentTable, next, IsCostBreakdownExpanded);
        ShowDifferencesOnly = next;
    }

    [RelayCommand]
    private void ShowAllRows()
    {
        if (!ShowDifferencesOnly)
        {
            return;
        }

        RefreshVisibleRows(CurrentTable, showDifferencesOnly: false, IsCostBreakdownExpanded);
        ShowDifferencesOnly = false;
    }

    [RelayCommand]
    private void ToggleCostBreakdown()
    {
        var next = !IsCostBreakdownExpanded;
        RefreshVisibleRows(CurrentTable, ShowDifferencesOnly, next);
        IsCostBreakdownExpanded = next;
    }

    [RelayCommand]
    private Task GoBackAsync() => _navigation.GoBackAsync();

    [RelayCommand]
    private async Task RemoveRoomAsync(string? roomId)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            return;
        }

        await _trayService.RemoveAsync(roomId);
        SyncTraySnapshot();
        await RunAsync(LoadComparisonAsync);
    }

    [RelayCommand]
    private async Task ShareAsImageAsync()
    {
        if (CurrentTable is null || IsSharing)
        {
            return;
        }

        IsSharing = true;
        try
        {
            // Always export the complete comparison table + real-value insights regardless of UI filter state (T10.4).
            var document = ComparisonTableBuilder.BuildExportDocument(CurrentTable, _localNow(), Culture);
            var pngBytes = await _imageRenderer.RenderPngAsync(document);
            var filePath = await _exportFileService.SavePngAsync(pngBytes);
            var shareTitle = AppResources.GetString("Compare_ShareSheetTitle", Culture);
            await _shareService.ShareFileAsync(shareTitle, filePath, "image/png");
        }
        catch (OperationCanceledException)
        {
            // User or navigation cancelled the export.
        }
        catch (Exception)
        {
            if (_deviceActions is not null)
            {
                await _deviceActions.DisplayToastAsync(AppResources.GetString("Compare_ShareFailed", Culture));
            }
        }
        finally
        {
            IsSharing = false;
        }
    }

    [RelayCommand]
    private Task OpenRoomDetailAsync(string? roomId)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            return Task.CompletedTask;
        }

        var campusId = ResolveCampusId();
        var route = string.IsNullOrWhiteSpace(campusId)
            ? $"{AppRoutes.RoomDetail}?roomId={Uri.EscapeDataString(roomId)}"
            : $"{AppRoutes.RoomDetail}?roomId={Uri.EscapeDataString(roomId)}&campusId={Uri.EscapeDataString(campusId)}";

        return _navigation.GoToAsync(route);
    }

    [RelayCommand]
    private Task BrowseRoomsAsync() => _navigation.GoToTabAsync(AppRoutes.Explore);

    [RelayCommand]
    private async Task ClearTrayAndBrowseAsync()
    {
        await _trayService.ClearAsync();
        SyncTraySnapshot();
        ClearTable();
        await _navigation.GoToTabAsync(AppRoutes.Explore);
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is nameof(State) or nameof(HasContent))
        {
            OnPropertyChanged(nameof(IsLoadingStateVisible));
            OnPropertyChanged(nameof(IsEmptyStateVisible));
            OnPropertyChanged(nameof(IsNotFoundStateVisible));
            OnPropertyChanged(nameof(IsGenericErrorStateVisible));
            OnPropertyChanged(nameof(IsOfflineBannerVisible));
            OnPropertyChanged(nameof(IsTableVisible));
            OnPropertyChanged(nameof(CanShare));
        }
    }

    protected override void OnLanguageChanged()
    {
        OnPropertyChanged(nameof(PageTitleText));
        OnPropertyChanged(nameof(PageSubtitleText));
        OnPropertyChanged(nameof(EmptyTitleText));
        OnPropertyChanged(nameof(EmptyMessageText));
        OnPropertyChanged(nameof(EmptyActionText));
        OnPropertyChanged(nameof(SelectedSectionTitleText));
        OnPropertyChanged(nameof(RemoveText));
        OnPropertyChanged(nameof(ShareButtonText));
        OnPropertyChanged(nameof(NotFoundTitleText));
        OnPropertyChanged(nameof(NotFoundMessageText));
        OnPropertyChanged(nameof(NotFoundActionText));
        OnPropertyChanged(nameof(RetryText));
        OnPropertyChanged(nameof(InsightsTitleText));
        OnPropertyChanged(nameof(DifferencesOnlyText));
        OnPropertyChanged(nameof(AllIdenticalTitleText));
        OnPropertyChanged(nameof(ShowAllRowsText));
        OnPropertyChanged(nameof(BreakdownToggleText));
        OnPropertyChanged(nameof(IncompleteBadgeText));
        OnPropertyChanged(nameof(CriteriaHeaderText));
        OnPropertyChanged(nameof(SectionTitles));

        if (_lastComparison is not null)
        {
            ApplyComparison(_lastComparison);
        }
    }

    private async Task<bool> LoadComparisonAsync()
    {
        IsNotFoundError = false;
        SyncTraySnapshot();

        if (TrayItems.Count < ICompareTrayService.MinCompareItems)
        {
            ClearTable();
            return false;
        }

        var campusId = ResolveCampusId();
        CampusName = ResolveCampusDisplayName();
        var ids = TrayItems.Select(item => item.RoomId).ToList();

        try
        {
            var comparison = await _comparisonGateway.CompareRoomsAsync(ids, campusId);
            _lastComparison = comparison;
            ApplyComparison(comparison);
            return Columns.Count >= ICompareTrayService.MinCompareItems;
        }
        catch (ApiException ex) when (ex.StatusCode == HttpStatusCode.NotFound
            || string.Equals(ex.ErrorCode, ProblemCodes.RoomNotFound, StringComparison.Ordinal))
        {
            IsNotFoundError = true;
            ClearTable();
            throw;
        }
    }

    private void ApplyComparison(ComparisonDto comparison)
    {
        var table = ComparisonTableBuilder.Build(comparison, CampusName, Culture);
        Columns.Clear();
        foreach (var col in table.Columns)
        {
            Columns.Add(col);
        }

        Rows.Clear();
        foreach (var row in table.Rows)
        {
            Rows.Add(row);
        }

        Insights = table.EffectiveInsights;
        RefreshVisibleRows(table, ShowDifferencesOnly, IsCostBreakdownExpanded);
        CurrentTable = table;
    }

    private void RefreshVisibleRows(ComparisonTableModel? table, bool showDifferencesOnly, bool isBreakdownExpanded)
    {
        VisibleRows.Clear();
        if (table is null)
        {
            HasFilteredRowsEmpty = false;
            return;
        }

        var filtered = ComparisonTableBuilder.FilterRows(table, showDifferencesOnly, isBreakdownExpanded);
        foreach (var row in filtered)
        {
            VisibleRows.Add(row);
        }

        HasFilteredRowsEmpty = showDifferencesOnly && VisibleRows.Count == 0;
    }

    private void ClearTable()
    {
        _lastComparison = null;
        Columns.Clear();
        Rows.Clear();
        VisibleRows.Clear();
        Insights = ComparisonInsightsSummaryModel.Empty;
        HasFilteredRowsEmpty = false;
        CurrentTable = null;
    }

    private void SyncTraySnapshot()
    {
        TrayItems.Clear();
        foreach (var item in _trayService.Items)
        {
            TrayItems.Add(item);
        }

        OnPropertyChanged(nameof(HasSingleTrayItem));
        OnPropertyChanged(nameof(SelectedSectionTitleText));
    }

    private string ResolveCampusId()
    {
        var criteriaCampus = _searchCriteriaStore?.Current.CampusId;
        if (!string.IsNullOrWhiteSpace(criteriaCampus))
        {
            return criteriaCampus.Trim();
        }

        var selected = _campusSelection.SelectedCampusId;
        return string.IsNullOrWhiteSpace(selected) ? ICampusSelectionService.DefaultCampusId : selected.Trim();
    }

    private string ResolveCampusDisplayName()
    {
        var criteriaName = _searchCriteriaStore?.Current.CampusDisplayName;
        if (!string.IsNullOrWhiteSpace(criteriaName))
        {
            return criteriaName.Trim();
        }

        var selectedShortName = _campusSelection.SelectedCampus?.ShortName;
        if (!string.IsNullOrWhiteSpace(selectedShortName))
        {
            return selectedShortName.Trim();
        }

        return ResolveCampusId();
    }
}
