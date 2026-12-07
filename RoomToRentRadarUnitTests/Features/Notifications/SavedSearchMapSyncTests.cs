using Moq;
using RoomToRentRadar.Models.MapSearch;
using RoomToRentRadar.Models.Notifications;
using RoomToRentRadar.Services.MapSearch;
using RoomToRentRadar.Services.Notifications;
using RoomToRentRadar.ViewModels.MapSearch;

namespace RoomToRentRadarUnitTests.Features.Notifications;

[TestFixture]
public sealed class SavedSearchMapSyncTests
{
    private string _tempStorePath = null!;

    [SetUp]
    public void SetUp()
    {
        _tempStorePath = Path.Combine(Path.GetTempPath(), $"saved-areas-sync-{Guid.NewGuid():N}.json");
    }

    [TearDown]
    public void TearDown()
    {
        var dir = Path.GetDirectoryName(_tempStorePath);
        var stem = Path.GetFileNameWithoutExtension(_tempStorePath);
        if (dir is not null && Directory.Exists(dir))
        {
            foreach (var file in Directory.GetFiles(dir, $"{stem}*"))
            {
                File.Delete(file);
            }
        }
    }

    [Test]
    public async Task SaveRenameDeleteArea_WhenAlertsClientPresent_SyncsWithBackendSavedSearchesAndLocalCache()
    {
        var accountId = Guid.NewGuid();
        var serverSavedSearchId = Guid.NewGuid();
        var nowUtc = DateTimeOffset.UtcNow;

        var roomSearch = new Mock<IMapRoomSearchService>();
        roomSearch.Setup(x => x.SearchAsync(It.IsAny<IReadOnlyList<GeoCoordinate>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<MapSearchRoom>());

        var alertsClient = new Mock<ISavedSearchAlertsClient>();
        CreateSavedSearchRequestModel? capturedCreate = null;
        alertsClient
            .Setup(x => x.CreateSavedSearchAsync(It.IsAny<CreateSavedSearchRequestModel>(), It.IsAny<CancellationToken>()))
            .Callback<CreateSavedSearchRequestModel, CancellationToken>((req, _) => capturedCreate = req)
            .ReturnsAsync((CreateSavedSearchRequestModel req, CancellationToken _) => new SavedSearchModel(
                Id: serverSavedSearchId,
                UserId: accountId,
                Name: req.Name,
                Criteria: req.Criteria,
                AlertRule: new AlertRuleModel(SavedSearchAlertStatusModel.Active, 3, 0, 3, null, null),
                CreatedAtUtc: nowUtc,
                UpdatedAtUtc: nowUtc));

        alertsClient
            .Setup(x => x.UpdateSavedSearchAsync(serverSavedSearchId, It.IsAny<UpdateSavedSearchRequestModel>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, UpdateSavedSearchRequestModel req, CancellationToken _) => new SavedSearchModel(
                Id: id,
                UserId: accountId,
                Name: req.Name,
                Criteria: req.Criteria,
                AlertRule: new AlertRuleModel(SavedSearchAlertStatusModel.Active, 3, 0, 3, null, null),
                CreatedAtUtc: nowUtc,
                UpdatedAtUtc: nowUtc.AddMinutes(1)));

        alertsClient
            .Setup(x => x.DeleteSavedSearchAsync(serverSavedSearchId, It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var store = new SavedMapAreaStore(_tempStorePath);
        var vm = new MapSearchViewModel(roomSearch.Object, store, alertsClient.Object);

        vm.StartDrawing();
        vm.CompleteDrawing(
        [
            new GeoCoordinate(21.5800, 105.8000),
            new GeoCoordinate(21.5800, 105.8150),
            new GeoCoordinate(21.5920, 105.8150),
            new GeoCoordinate(21.5920, 105.8000)
        ]);
        await vm.ConfirmAreaAsync();

        // 1. Save area -> creates backend SavedSearch with Active alerts (3/day) and caches with server ID
        var saved = await vm.SaveCurrentAreaAsync(accountId, "Near ICTU");
        Assert.Multiple(() =>
        {
            Assert.That(saved, Is.True);
            Assert.That(capturedCreate, Is.Not.Null);
            Assert.That(capturedCreate!.Name, Is.EqualTo("Near ICTU"));
            Assert.That(capturedCreate.AlertEnabled, Is.True);
            Assert.That(capturedCreate.DailyLimit, Is.EqualTo(3));
            Assert.That(capturedCreate.Criteria.PolygonCoordinates, Has.Count.EqualTo(4));
        });

        var cachedAfterSave = await store.LoadAsync(accountId);
        Assert.That(cachedAfterSave.Single().Id, Is.EqualTo(serverSavedSearchId));

        // 2. Rename area -> calls PUT /api/v1/saved-searches/{id}
        await vm.RenameSavedAreaAsync(accountId, serverSavedSearchId, "ICTU Gate");
        alertsClient.Verify(
            x => x.UpdateSavedSearchAsync(
                serverSavedSearchId,
                It.Is<UpdateSavedSearchRequestModel>(r => r.Name == "ICTU Gate" && r.Criteria.PolygonCoordinates!.Count == 4),
                It.IsAny<CancellationToken>()),
            Times.Once);

        // 3. Delete area -> calls DELETE /api/v1/saved-searches/{id}
        await vm.DeleteSavedAreaAsync(accountId, serverSavedSearchId);
        alertsClient.Verify(x => x.DeleteSavedSearchAsync(serverSavedSearchId, It.IsAny<CancellationToken>()), Times.Once);
        Assert.That(await store.LoadAsync(accountId), Is.Empty);
    }
}
