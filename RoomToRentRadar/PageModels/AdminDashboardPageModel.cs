using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.PageModels.Base;
using RoomToRentRadar.Ports.Contracts.Responses.Admin;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Navigation.Core;
using ViewState = RoomToRentRadar.PageModels.Base.ViewState;

namespace RoomToRentRadar.PageModels;

/// <summary>
/// US21 / T21.2 (AC1): Admin Operational Dashboard displaying real-time platform KPI counters
/// and quick navigation to Campus Master-Data Editor &amp; Audit Logs Viewer.
/// </summary>
public sealed partial class AdminDashboardPageModel : BasePageModel
{
    private readonly IAdminGateway _adminGateway;
    private readonly INavigationService _navigation;
    private readonly IAppSession? _appSession;
    private AdminDashboardSummaryDto? _summary;

    public bool IsOffline => State == ViewState.Offline;

    [ObservableProperty]
    public partial int TotalUsers { get; set; }

    [ObservableProperty]
    public partial int TotalStudents { get; set; }

    [ObservableProperty]
    public partial int TotalLandlords { get; set; }

    [ObservableProperty]
    public partial int TotalAdmins { get; set; }

    [ObservableProperty]
    public partial int PendingLandlordsCount { get; set; }

    [ObservableProperty]
    public partial int ActiveListingsCount { get; set; }

    [ObservableProperty]
    public partial int SuspendedListingsCount { get; set; }

    [ObservableProperty]
    public partial int LowRatedFlaggedCount { get; set; }

    [ObservableProperty]
    public partial int OpenReportsCount { get; set; }

    [ObservableProperty]
    public partial string UpdatedAtText { get; set; } = string.Empty;

    public AdminDashboardPageModel(
        IAdminGateway adminGateway,
        INavigationService navigation,
        IAppSession? appSession = null)
    {
        ArgumentNullException.ThrowIfNull(adminGateway);
        ArgumentNullException.ThrowIfNull(navigation);

        _adminGateway = adminGateway;
        _navigation = navigation;
        _appSession = appSession;

        if (_appSession is not null)
        {
            _ = new WeakAdminSessionSubscription<AdminDashboardPageModel>(
                this,
                _appSession,
                static (target, sessionEnded) => target.OnSessionChanged(sessionEnded));
        }

        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(State))
            {
                OnPropertyChanged(nameof(IsOffline));
            }
        };
    }

    public Task InitializeAsync() => LoadAsync(isRefresh: false);

    [RelayCommand]
    private Task RefreshAsync() => LoadAsync(isRefresh: true);

    [RelayCommand]
    private Task BackAsync() => _navigation.GoBackAsync();

    [RelayCommand]
    private Task OpenCampusesAsync() => _navigation.GoToAsync(AppRoutes.AdminCampuses);

    [RelayCommand]
    private Task OpenAuditLogsAsync() => _navigation.GoToAsync(AppRoutes.AdminAuditLogs);

    protected override void OnLanguageChanged()
    {
        if (_summary is not null)
        {
            ApplySummary(_summary);
        }
    }

    private Task LoadAsync(bool isRefresh) =>
        RunAsync(async () =>
        {
            var summary = await _adminGateway.GetAdminDashboardSummaryAsync();
            ApplySummary(summary);
            return true;
        }, isRefresh: isRefresh);

    private void ApplySummary(AdminDashboardSummaryDto summary)
    {
        _summary = summary;
        TotalUsers = summary.UsersByRole.TotalUsers;
        TotalStudents = summary.UsersByRole.TotalStudents;
        TotalLandlords = summary.UsersByRole.TotalLandlords;
        TotalAdmins = summary.UsersByRole.TotalAdmins;
        PendingLandlordsCount = summary.PendingLandlordsCount;
        ActiveListingsCount = summary.Listings.ActiveCount;
        SuspendedListingsCount = summary.Listings.SuspendedCount;
        LowRatedFlaggedCount = summary.Listings.LowRatedFlaggedCount;
        OpenReportsCount = summary.OpenReportsCount;

        var culture = AppResources.Culture ?? CultureInfo.CurrentUICulture;
        var localTime = summary.GeneratedAtUtc.ToLocalTime();
        var formatted = localTime.ToString("g", culture);
        UpdatedAtText = string.Format(
            culture,
            AppResources.GetString("AdminDash_UpdatedAtFormat"),
            formatted);
    }

    private void OnSessionChanged(bool sessionEnded)
    {
        if (!sessionEnded)
        {
            return;
        }

        _summary = null;
        HasContent = false;
        State = ViewState.Empty;
    }
}
