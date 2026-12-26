using Moq;
using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Models.Notifications;
using RoomToRentRadar.Services.Notifications;
using RoomToRentRadar.ViewModels.Notifications;

namespace RoomToRentRadarUnitTests.Features.Notifications;

[TestFixture]
public sealed class AlertSettingsViewModelTests
{
    private Mock<ISavedSearchAlertsClient> _savedSearchClient = null!;
    private Mock<INotificationPreferencesClient> _preferencesClient = null!;
    private Mock<IPushNotificationService> _pushService = null!;
    private ISavedSearchCriteriaSummaryFormatter _formatter = null!;
    private Mock<INavigationService> _navigationService = null!;
    private Mock<IErrorHandler> _errorHandler = null!;
    private AlertSettingsViewModel _viewModel = null!;

    [SetUp]
    public void SetUp()
    {
        _savedSearchClient = new Mock<ISavedSearchAlertsClient>();
        _preferencesClient = new Mock<INotificationPreferencesClient>();
        _pushService = new Mock<IPushNotificationService>();
        _formatter = new SavedSearchCriteriaSummaryFormatter();
        _navigationService = new Mock<INavigationService>();
        _errorHandler = new Mock<IErrorHandler>();

        _viewModel = new AlertSettingsViewModel(
            _savedSearchClient.Object,
            _preferencesClient.Object,
            _pushService.Object,
            _formatter,
            _navigationService.Object,
            _errorHandler.Object);
    }

    [Test]
    public async Task LoadAsync_PopulatesSettingsSavedSearchesAndRecentAlerts()
    {
        var search = CreateSavedSearch(Guid.NewGuid(), "Near ICTU", SavedSearchAlertStatusModel.Active, dailyLimit: 3, sentToday: 1);
        var alert = new AlertHistoryItemModel(
            "rec-1", search.Id, search.Name, "room-1", "Sunny Room", 1_700_000m, "Z115 St",
            DateTimeOffset.UtcNow, AlertDispatchStatusModel.Sent, DateTimeOffset.UtcNow);

        _pushService.Setup(x => x.GetPermissionStatusAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(NotificationPermissionStatus.Granted);
        _preferencesClient.Setup(x => x.GetSettingsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new UserNotificationSettingsModel(true, 1, DateTimeOffset.UtcNow));
        _savedSearchClient.Setup(x => x.GetMySavedSearchesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([search]);
        _preferencesClient.Setup(x => x.GetAlertHistoryAsync(20, It.IsAny<CancellationToken>()))
            .ReturnsAsync([alert]);

        await _viewModel.LoadAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.GlobalPushEnabled, Is.True);
            Assert.That(_viewModel.ActiveDeviceCount, Is.EqualTo(1));
            Assert.That(_viewModel.SavedSearches, Has.Count.EqualTo(1));
            Assert.That(_viewModel.SavedSearches[0].QuotaSummary, Is.EqualTo("1/3 alerts sent today"));
            Assert.That(_viewModel.SavedSearches[0].CriteriaSummary, Does.Contain("M VND"));
            Assert.That(_viewModel.RecentAlerts, Has.Count.EqualTo(1));
            Assert.That(_viewModel.HasNoSavedSearches, Is.False);
        });
    }

    [Test]
    public async Task PauseDisableAndCycleDailyLimit_UpdatesItemAlertRule()
    {
        var id = Guid.NewGuid();
        var initial = CreateSavedSearch(id, "Budget Room", SavedSearchAlertStatusModel.Active, dailyLimit: 3, sentToday: 0);
        var paused = CreateSavedSearch(id, "Budget Room", SavedSearchAlertStatusModel.Paused, dailyLimit: 3, sentToday: 0);
        var disabled = CreateSavedSearch(id, "Budget Room", SavedSearchAlertStatusModel.Disabled, dailyLimit: 3, sentToday: 0);
        var limited = CreateSavedSearch(id, "Budget Room", SavedSearchAlertStatusModel.Disabled, dailyLimit: 1, sentToday: 0);

        _savedSearchClient.Setup(x => x.UpdateAlertRuleAsync(id, SavedSearchAlertStatusModel.Paused, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(paused);
        _savedSearchClient.Setup(x => x.UpdateAlertRuleAsync(id, SavedSearchAlertStatusModel.Disabled, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(disabled);
        _savedSearchClient.Setup(x => x.UpdateAlertRuleAsync(id, null, 1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(limited);

        var item = new SavedSearchAlertItemViewModel(initial, "≤ 2M VND");
        _viewModel.SavedSearches.Add(item);

        await _viewModel.PauseAlertCommand.ExecuteAsync(item);
        Assert.Multiple(() =>
        {
            Assert.That(item.IsPaused, Is.True);
            Assert.That(item.CanDisable, Is.True);
        });

        await _viewModel.DisableAlertCommand.ExecuteAsync(item);
        Assert.Multiple(() =>
        {
            Assert.That(item.IsDisabled, Is.True);
            Assert.That(item.CanDisable, Is.False);
            Assert.That(item.StatusLabel, Is.EqualTo("Off"));
            Assert.That(_viewModel.SavedSearches, Has.Count.EqualTo(1));
        });

        await _viewModel.CycleDailyLimitCommand.ExecuteAsync(item);
        Assert.Multiple(() =>
        {
            Assert.That(item.DailyLimit, Is.EqualTo(1));
            Assert.That(item.DailyLimitLabel, Is.EqualTo("Max 1/day"));
        });
    }

    [Test]
    public async Task UpdateGlobalPushAsync_RapidTogglesAndConcurrentLoad_PreservesLatestUserChoice()
    {
        var firstRequestStarted = new TaskCompletionSource();
        var releaseFirstRequest = new TaskCompletionSource<UserNotificationSettingsModel>();
        var staleLoadSettings = new TaskCompletionSource<UserNotificationSettingsModel>();

        _pushService.Setup(x => x.GetPermissionStatusAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(NotificationPermissionStatus.Granted);
        _pushService.Setup(x => x.EnsurePermissionAndRegisterAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(NotificationPermissionStatus.Granted);
        _savedSearchClient.Setup(x => x.GetMySavedSearchesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        _preferencesClient.Setup(x => x.GetAlertHistoryAsync(20, It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        _preferencesClient.Setup(x => x.GetSettingsAsync(It.IsAny<CancellationToken>()))
            .Returns(() => staleLoadSettings.Task);

        _preferencesClient.Setup(x => x.UpdateSettingsAsync(false, It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                firstRequestStarted.TrySetResult();
                return releaseFirstRequest.Task;
            });
        _preferencesClient.Setup(x => x.UpdateSettingsAsync(true, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new UserNotificationSettingsModel(true, 1, DateTimeOffset.UtcNow));

        // Start a slow refresh/load that will eventually return PushEnabled = false (stale)
        var loadTask = _viewModel.LoadAsync();

        // User toggles OFF (in-flight), then rapidly toggles ON again before first request finishes.
        var toggleOffTask = _viewModel.UpdateGlobalPushAsync(false);
        await firstRequestStarted.Task;
        var toggleOnTask = _viewModel.UpdateGlobalPushAsync(true);

        // Complete the first (stale) toggle and stale load
        releaseFirstRequest.SetResult(new UserNotificationSettingsModel(false, 1, DateTimeOffset.UtcNow));
        staleLoadSettings.SetResult(new UserNotificationSettingsModel(false, 0, DateTimeOffset.UtcNow));

        await Task.WhenAll(loadTask, toggleOffTask, toggleOnTask);

        // Final state MUST reflect the user's latest choice (true), not the stale load or earlier toggle.
        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.GlobalPushEnabled, Is.True);
            Assert.That(_viewModel.IsUpdatingGlobalPush, Is.False);
            Assert.That(_viewModel.IsGlobalPushToggleEnabled, Is.True);
        });
    }

    [Test]
    public async Task UpdateGlobalPushAsync_WhenRequestASucceedsAndRequestBFails_ShouldRollbackToRequestAState()
    {
        var requestAStarted = new TaskCompletionSource();
        var releaseRequestA = new TaskCompletionSource<UserNotificationSettingsModel>();

        _pushService.Setup(x => x.EnsurePermissionAndRegisterAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(NotificationPermissionStatus.Granted);

        // Request A (false) succeeds on server; Request B (true) fails with network error.
        _preferencesClient.Setup(x => x.UpdateSettingsAsync(false, It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                requestAStarted.TrySetResult();
                return releaseRequestA.Task;
            });
        _preferencesClient.Setup(x => x.UpdateSettingsAsync(true, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("Server error on request B"));

        // Initial state is true; user toggles OFF (Request A), then immediately toggles ON (Request B)
        var taskA = _viewModel.UpdateGlobalPushAsync(false);
        await requestAStarted.Task;
        var taskB = _viewModel.UpdateGlobalPushAsync(true);

        releaseRequestA.SetResult(new UserNotificationSettingsModel(false, 1, DateTimeOffset.UtcNow));
        await Task.WhenAll(taskA, taskB);

        // Request A was confirmed as false on the server, so Request B's rollback MUST restore false (not initial true).
        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.GlobalPushEnabled, Is.False);
            Assert.That(_viewModel.HasErrorMessage, Is.True);
        });
    }

    [Test]
    public async Task DeleteSavedSearchCommand_WhenConfirmed_RemovesItem()
    {
        var id = Guid.NewGuid();
        var item = new SavedSearchAlertItemViewModel(
            CreateSavedSearch(id, "Old Search", SavedSearchAlertStatusModel.Active, 3, 0),
            "All matching listings");
        _viewModel.SavedSearches.Add(item);
        _viewModel.ConfirmDeleteHandler = _ => Task.FromResult(true);

        await _viewModel.DeleteSavedSearchCommand.ExecuteAsync(item);

        _savedSearchClient.Verify(x => x.DeleteSavedSearchAsync(id, It.IsAny<CancellationToken>()), Times.Once);
        Assert.That(_viewModel.SavedSearches, Is.Empty);
    }

    [Test]
    public async Task DeleteSavedSearchCommand_WhenCancelled_DoesNotCallApi()
    {
        var id = Guid.NewGuid();
        var item = new SavedSearchAlertItemViewModel(
            CreateSavedSearch(id, "Keep Search", SavedSearchAlertStatusModel.Active, 3, 0),
            "All matching listings");
        _viewModel.SavedSearches.Add(item);
        _viewModel.ConfirmDeleteHandler = _ => Task.FromResult(false);

        await _viewModel.DeleteSavedSearchCommand.ExecuteAsync(item);

        _savedSearchClient.Verify(x => x.DeleteSavedSearchAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.That(_viewModel.SavedSearches, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task OpenAlertRoomCommand_NavigatesDirectlyViaNavigationService()
    {
        var alert = new AlertHistoryItemModel(
            "rec-9", Guid.NewGuid(), "ICTU", "room-42", "Nice Room", 1_500_000m, "Main St",
            DateTimeOffset.UtcNow, AlertDispatchStatusModel.Sent, DateTimeOffset.UtcNow);

        await _viewModel.OpenAlertRoomCommand.ExecuteAsync(alert);

        _navigationService.Verify(
            x => x.GoToAsync(
                AppRoutes.RoomDetail,
                It.Is<IDictionary<string, object>>(d => d.ContainsKey("roomId") && (string)d["roomId"] == "room-42")),
            Times.Once);
    }

    private static SavedSearchModel CreateSavedSearch(
        Guid id,
        string name,
        SavedSearchAlertStatusModel status,
        int dailyLimit,
        int sentToday) =>
        new(
            Id: id,
            UserId: Guid.NewGuid(),
            Name: name,
            Criteria: new SavedSearchCriteriaModel(MaxPrice: 2_000_000m, MinArea: 18),
            AlertRule: new AlertRuleModel(status, dailyLimit, sentToday, Math.Max(0, dailyLimit - sentToday), null, null),
            CreatedAtUtc: DateTimeOffset.UtcNow,
            UpdatedAtUtc: DateTimeOffset.UtcNow);
}
