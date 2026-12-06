using Moq;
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
    private Mock<IErrorHandler> _errorHandler = null!;
    private AlertSettingsViewModel _viewModel = null!;

    [SetUp]
    public void SetUp()
    {
        _savedSearchClient = new Mock<ISavedSearchAlertsClient>();
        _preferencesClient = new Mock<INotificationPreferencesClient>();
        _pushService = new Mock<IPushNotificationService>();
        _formatter = new SavedSearchCriteriaSummaryFormatter();
        _errorHandler = new Mock<IErrorHandler>();

        _viewModel = new AlertSettingsViewModel(
            _savedSearchClient.Object,
            _preferencesClient.Object,
            _pushService.Object,
            _formatter,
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
    public async Task PauseResumeAndCycleDailyLimit_UpdatesItemAlertRule()
    {
        var id = Guid.NewGuid();
        var initial = CreateSavedSearch(id, "Budget Room", SavedSearchAlertStatusModel.Active, dailyLimit: 3, sentToday: 0);
        var paused = CreateSavedSearch(id, "Budget Room", SavedSearchAlertStatusModel.Paused, dailyLimit: 3, sentToday: 0);
        var limited = CreateSavedSearch(id, "Budget Room", SavedSearchAlertStatusModel.Paused, dailyLimit: 1, sentToday: 0);

        _savedSearchClient.Setup(x => x.UpdateAlertRuleAsync(id, SavedSearchAlertStatusModel.Paused, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(paused);
        _savedSearchClient.Setup(x => x.UpdateAlertRuleAsync(id, null, 1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(limited);

        var item = new SavedSearchAlertItemViewModel(initial, "≤ 2M VND");
        _viewModel.SavedSearches.Add(item);

        await _viewModel.PauseAlertCommand.ExecuteAsync(item);
        Assert.Multiple(() =>
        {
            Assert.That(item.IsPaused, Is.True);
            Assert.That(item.StatusLabel, Is.EqualTo("Paused"));
        });

        await _viewModel.CycleDailyLimitCommand.ExecuteAsync(item);
        Assert.Multiple(() =>
        {
            Assert.That(item.DailyLimit, Is.EqualTo(1));
            Assert.That(item.DailyLimitLabel, Is.EqualTo("Max 1/day"));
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
    public async Task OpenAlertRoomCommand_NavigatesViaPushNotificationService()
    {
        var alert = new AlertHistoryItemModel(
            "rec-9", Guid.NewGuid(), "ICTU", "room-42", "Nice Room", 1_500_000m, "Main St",
            DateTimeOffset.UtcNow, AlertDispatchStatusModel.Sent, DateTimeOffset.UtcNow);

        await _viewModel.OpenAlertRoomCommand.ExecuteAsync(alert);

        _pushService.Verify(x => x.OpenRoomFromAlertAsync("room-42", It.IsAny<CancellationToken>()), Times.Once);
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
