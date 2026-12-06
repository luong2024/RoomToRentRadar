using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Models.Notifications;
using RoomToRentRadar.Services.Notifications;

namespace RoomToRentRadar.ViewModels.Notifications;

/// <summary>
/// Manages global push-notification settings, saved-search alert rules (AC1, AC3, AC4),
/// and recent matched room alerts (US07 / T07.2).
/// </summary>
public partial class AlertSettingsViewModel : ObservableObject
{
    private const int MinDailyLimit = 1;
    private const int MaxDailyLimit = 3;

    private readonly ISavedSearchAlertsClient _savedSearchAlertsClient;
    private readonly INotificationPreferencesClient _preferencesClient;
    private readonly IPushNotificationService _pushNotificationService;
    private readonly ISavedSearchCriteriaSummaryFormatter _criteriaFormatter;
    private readonly IErrorHandler _errorHandler;
    private bool _suppressGlobalPushToggle;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private bool _isRefreshing;

    [ObservableProperty]
    private bool _globalPushEnabled = true;

    [ObservableProperty]
    private int _activeDeviceCount;

    [ObservableProperty]
    private NotificationPermissionStatus _permissionStatus = NotificationPermissionStatus.Unknown;

    [ObservableProperty]
    private string? _statusMessage;

    [ObservableProperty]
    private string? _errorMessage;

    public ObservableCollection<SavedSearchAlertItemViewModel> SavedSearches { get; } = [];

    public ObservableCollection<AlertHistoryItemModel> RecentAlerts { get; } = [];

    public Func<string, Task<bool>>? ConfirmDeleteHandler { get; set; }

    public AlertSettingsViewModel(
        ISavedSearchAlertsClient savedSearchAlertsClient,
        INotificationPreferencesClient preferencesClient,
        IPushNotificationService pushNotificationService,
        ISavedSearchCriteriaSummaryFormatter criteriaFormatter,
        IErrorHandler errorHandler)
    {
        _savedSearchAlertsClient = savedSearchAlertsClient ?? throw new ArgumentNullException(nameof(savedSearchAlertsClient));
        _preferencesClient = preferencesClient ?? throw new ArgumentNullException(nameof(preferencesClient));
        _pushNotificationService = pushNotificationService ?? throw new ArgumentNullException(nameof(pushNotificationService));
        _criteriaFormatter = criteriaFormatter ?? throw new ArgumentNullException(nameof(criteriaFormatter));
        _errorHandler = errorHandler ?? throw new ArgumentNullException(nameof(errorHandler));
    }

    public bool HasStatusMessage => !string.IsNullOrWhiteSpace(StatusMessage);
    public bool HasErrorMessage => !string.IsNullOrWhiteSpace(ErrorMessage);
    public bool HasNoSavedSearches => !IsBusy && SavedSearches.Count == 0;
    public bool HasNoRecentAlerts => !IsBusy && RecentAlerts.Count == 0;
    public bool ShowPermissionBanner => PermissionStatus == NotificationPermissionStatus.Denied;

    public string PermissionSummary => PermissionStatus switch
    {
        NotificationPermissionStatus.Granted => ActiveDeviceCount > 0
            ? $"Push notifications active ({ActiveDeviceCount} device(s) registered)"
            : "Permission granted — device ready to register",
        NotificationPermissionStatus.Denied => "System notification permission is denied",
        NotificationPermissionStatus.Unsupported => "In-app alerts active on this platform",
        _ => "Checking notification permission..."
    };

    partial void OnIsBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(HasNoSavedSearches));
        OnPropertyChanged(nameof(HasNoRecentAlerts));
    }

    partial void OnStatusMessageChanged(string? value) => OnPropertyChanged(nameof(HasStatusMessage));
    partial void OnErrorMessageChanged(string? value) => OnPropertyChanged(nameof(HasErrorMessage));

    partial void OnPermissionStatusChanged(NotificationPermissionStatus value)
    {
        OnPropertyChanged(nameof(ShowPermissionBanner));
        OnPropertyChanged(nameof(PermissionSummary));
    }

    partial void OnActiveDeviceCountChanged(int value) => OnPropertyChanged(nameof(PermissionSummary));

    partial void OnGlobalPushEnabledChanged(bool value)
    {
        if (!_suppressGlobalPushToggle)
        {
            _ = UpdateGlobalPushAsync(value);
        }
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        ErrorMessage = null;
        try
        {
            var permissionTask = _pushNotificationService.GetPermissionStatusAsync();
            var settingsTask = _preferencesClient.GetSettingsAsync();
            var searchesTask = _savedSearchAlertsClient.GetMySavedSearchesAsync();
            var historyTask = _preferencesClient.GetAlertHistoryAsync(20);

            await Task.WhenAll(permissionTask, settingsTask, searchesTask, historyTask);

            PermissionStatus = await permissionTask;
            var settings = await settingsTask;
            SetGlobalPushSilently(settings.PushEnabled);
            ActiveDeviceCount = settings.ActiveDeviceCount;

            SavedSearches.Clear();
            foreach (var search in await searchesTask)
            {
                var summary = _criteriaFormatter.Format(search.Criteria);
                SavedSearches.Add(new SavedSearchAlertItemViewModel(search, summary));
            }

            RecentAlerts.Clear();
            foreach (var alert in await historyTask)
            {
                RecentAlerts.Add(alert);
            }

            OnPropertyChanged(nameof(HasNoSavedSearches));
            OnPropertyChanged(nameof(HasNoRecentAlerts));
        }
        catch (Exception ex)
        {
            ErrorMessage = "Could not load alert settings. Please try again.";
            _errorHandler.HandleError(ex);
        }
        finally
        {
            IsBusy = false;
            IsRefreshing = false;
        }
    }

    [RelayCommand]
    public async Task RefreshAsync()
    {
        IsRefreshing = true;
        await LoadAsync();
    }

    [RelayCommand]
    public async Task RequestPermissionAsync()
    {
        ErrorMessage = null;
        try
        {
            PermissionStatus = await _pushNotificationService.EnsurePermissionAndRegisterAsync();
            var settings = await _preferencesClient.GetSettingsAsync();
            ActiveDeviceCount = settings.ActiveDeviceCount;
            StatusMessage = PermissionStatus == NotificationPermissionStatus.Granted
                ? "Push notifications enabled on this device."
                : "Notification permission was not granted.";
        }
        catch (Exception ex)
        {
            ErrorMessage = "Failed to register this device for push notifications.";
            _errorHandler.HandleError(ex);
        }
    }

    public async Task UpdateGlobalPushAsync(bool enabled)
    {
        ErrorMessage = null;
        StatusMessage = null;
        try
        {
            if (enabled)
            {
                PermissionStatus = await _pushNotificationService.EnsurePermissionAndRegisterAsync();
            }

            var updated = await _preferencesClient.UpdateSettingsAsync(enabled);
            SetGlobalPushSilently(updated.PushEnabled);
            ActiveDeviceCount = updated.ActiveDeviceCount;
            StatusMessage = updated.PushEnabled
                ? "Push notifications turned on."
                : "All push notifications paused.";
        }
        catch (Exception ex)
        {
            SetGlobalPushSilently(!enabled);
            ErrorMessage = "Could not update notification settings.";
            _errorHandler.HandleError(ex);
        }
    }

    [RelayCommand]
    public Task EnableAlertAsync(SavedSearchAlertItemViewModel? item) =>
        UpdateItemAlertRuleAsync(item, SavedSearchAlertStatusModel.Active, null, "Alerts enabled for \"{0}\".");

    [RelayCommand]
    public Task PauseAlertAsync(SavedSearchAlertItemViewModel? item) =>
        UpdateItemAlertRuleAsync(item, SavedSearchAlertStatusModel.Paused, null, "Alerts paused for \"{0}\".");

    [RelayCommand]
    public Task ResumeAlertAsync(SavedSearchAlertItemViewModel? item) =>
        UpdateItemAlertRuleAsync(item, SavedSearchAlertStatusModel.Active, null, "Alerts resumed for \"{0}\".");

    [RelayCommand]
    public Task DisableAlertAsync(SavedSearchAlertItemViewModel? item) =>
        UpdateItemAlertRuleAsync(item, SavedSearchAlertStatusModel.Disabled, null, "Alerts turned off for \"{0}\".");

    [RelayCommand]
    public Task CycleDailyLimitAsync(SavedSearchAlertItemViewModel? item)
    {
        if (item is null)
        {
            return Task.CompletedTask;
        }

        var nextLimit = item.DailyLimit >= MaxDailyLimit ? MinDailyLimit : item.DailyLimit + 1;
        return UpdateItemAlertRuleAsync(
            item,
            status: null,
            dailyLimit: nextLimit,
            successFormat: $"Daily limit set to {nextLimit}/day for \"{{0}}\".");
    }

    [RelayCommand]
    public async Task DeleteSavedSearchAsync(SavedSearchAlertItemViewModel? item)
    {
        if (item is null || item.IsUpdating)
        {
            return;
        }

        if (ConfirmDeleteHandler is not null)
        {
            var confirmed = await ConfirmDeleteHandler(item.Name);
            if (!confirmed)
            {
                return;
            }
        }

        item.IsUpdating = true;
        ErrorMessage = null;
        StatusMessage = null;
        try
        {
            await _savedSearchAlertsClient.DeleteSavedSearchAsync(item.Id);
            SavedSearches.Remove(item);
            OnPropertyChanged(nameof(HasNoSavedSearches));
            StatusMessage = $"Deleted alert \"{item.Name}\".";
        }
        catch (Exception ex)
        {
            ErrorMessage = "Could not delete this saved search alert.";
            _errorHandler.HandleError(ex);
        }
        finally
        {
            item.IsUpdating = false;
        }
    }

    [RelayCommand]
    public async Task OpenAlertRoomAsync(AlertHistoryItemModel? alert)
    {
        if (alert is null || string.IsNullOrWhiteSpace(alert.RoomId))
        {
            return;
        }

        try
        {
            await _pushNotificationService.OpenRoomFromAlertAsync(alert.RoomId);
        }
        catch (Exception ex)
        {
            ErrorMessage = "Could not open room details.";
            _errorHandler.HandleError(ex);
        }
    }

    private async Task UpdateItemAlertRuleAsync(
        SavedSearchAlertItemViewModel? item,
        SavedSearchAlertStatusModel? status,
        int? dailyLimit,
        string successFormat)
    {
        if (item is null || item.IsUpdating)
        {
            return;
        }

        item.IsUpdating = true;
        ErrorMessage = null;
        StatusMessage = null;
        try
        {
            var updated = await _savedSearchAlertsClient.UpdateAlertRuleAsync(item.Id, status, dailyLimit);
            item.ApplyModel(updated, _criteriaFormatter.Format(updated.Criteria));
            StatusMessage = string.Format(successFormat, item.Name);
        }
        catch (Exception ex)
        {
            ErrorMessage = "Could not update alert rule. Please try again.";
            _errorHandler.HandleError(ex);
        }
        finally
        {
            item.IsUpdating = false;
        }
    }

    private void SetGlobalPushSilently(bool value)
    {
        _suppressGlobalPushToggle = true;
        try
        {
            GlobalPushEnabled = value;
        }
        finally
        {
            _suppressGlobalPushToggle = false;
        }
    }
}
