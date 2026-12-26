using CommunityToolkit.Mvvm.ComponentModel;
using RoomToRentRadar.Models.Notifications;

namespace RoomToRentRadar.ViewModels.Notifications;

/// <summary>
/// Presentation item ViewModel for a single saved-search alert rule (SRP).
/// </summary>
public partial class SavedSearchAlertItemViewModel : ObservableObject
{
    public Guid Id { get; }

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private string _criteriaSummary = string.Empty;

    [ObservableProperty]
    private SavedSearchAlertStatusModel _status;

    [ObservableProperty]
    private int _dailyLimit;

    [ObservableProperty]
    private int _alertsSentToday;

    [ObservableProperty]
    private int _remainingAlertsToday;

    [ObservableProperty]
    private bool _isUpdating;

    public SavedSearchAlertItemViewModel(SavedSearchModel model, string criteriaSummary)
    {
        ArgumentNullException.ThrowIfNull(model);
        Id = model.Id;
        ApplyModel(model, criteriaSummary);
    }

    public bool IsActive => Status == SavedSearchAlertStatusModel.Active;
    public bool IsPaused => Status == SavedSearchAlertStatusModel.Paused;
    public bool IsDisabled => Status == SavedSearchAlertStatusModel.Disabled;
    public bool CanDisable => !IsDisabled;
    public bool IsNotUpdating => !IsUpdating;

    public string StatusLabel => Status switch
    {
        SavedSearchAlertStatusModel.Active => "Active",
        SavedSearchAlertStatusModel.Paused => "Paused",
        _ => "Off"
    };

    public string QuotaSummary => $"{AlertsSentToday}/{DailyLimit} alerts sent today";

    public string DailyLimitLabel => $"Max {DailyLimit}/day";

    public void ApplyModel(SavedSearchModel model, string? criteriaSummary = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        Name = model.Name;
        if (criteriaSummary is not null)
        {
            CriteriaSummary = criteriaSummary;
        }

        Status = model.AlertRule.Status;
        DailyLimit = model.AlertRule.DailyLimit;
        AlertsSentToday = model.AlertRule.AlertsSentToday;
        RemainingAlertsToday = model.AlertRule.RemainingAlertsToday;
        NotifyComputedProperties();
    }

    partial void OnStatusChanged(SavedSearchAlertStatusModel value) => NotifyComputedProperties();
    partial void OnDailyLimitChanged(int value) => NotifyComputedProperties();
    partial void OnAlertsSentTodayChanged(int value) => NotifyComputedProperties();
    partial void OnRemainingAlertsTodayChanged(int value) => NotifyComputedProperties();
    partial void OnIsUpdatingChanged(bool value) => OnPropertyChanged(nameof(IsNotUpdating));

    private void NotifyComputedProperties()
    {
        OnPropertyChanged(nameof(IsActive));
        OnPropertyChanged(nameof(IsPaused));
        OnPropertyChanged(nameof(IsDisabled));
        OnPropertyChanged(nameof(CanDisable));
        OnPropertyChanged(nameof(StatusLabel));
        OnPropertyChanged(nameof(QuotaSummary));
        OnPropertyChanged(nameof(DailyLimitLabel));
    }
}
