using System.Net;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Mocks;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Rooms;
using RoomToRentRadar.Ports.Contracts.Requests.SavedSearches;

namespace RoomToRentRadarUnitTests.ClientAdapters.Mocks;

[TestFixture]
public class MockSavedSearchGatewayTests
{
    private static SearchCriteriaDto ValidCriteria(string campusId = "ICTU") =>
        new(campusId, 1_000_000, 2_500_000, 15, 30, [RoomType.BoardingRoom], 2.0, "distance", null);

    [Test]
    public async Task CrudAndAlertLifecycle_RoundTripsInMemory()
    {
        var gateway = new MockSavedSearchGateway();

        var created = await gateway.CreateSavedSearchAsync(
            new CreateSavedSearchRequest("Near ICTU", ValidCriteria(), AlertState.Active));
        var list = await gateway.ListMySavedSearchesAsync();
        var updated = await gateway.UpdateSavedSearchAsync(
            created.Id,
            new UpdateSavedSearchRequest("Near TUAF", ValidCriteria("TUAF")));
        var paused = await gateway.SetSavedSearchAlertAsync(
            created.Id,
            new SetAlertStateRequest(AlertState.Paused));
        await gateway.DeleteSavedSearchAsync(created.Id);
        var afterDelete = await gateway.ListMySavedSearchesAsync();

        Assert.Multiple(() =>
        {
            Assert.That(list, Has.Count.EqualTo(1));
            Assert.That(updated.Name, Is.EqualTo("Near TUAF"));
            Assert.That(updated.Criteria.CampusId, Is.EqualTo("TUAF"));
            Assert.That(paused.AlertState, Is.EqualTo(AlertState.Paused));
            Assert.That(afterDelete, Is.Empty);
        });
    }

    [Test]
    public async Task Create_MoreThanTenOrDuplicateNameOrUnknownCampus_ThrowsExpectedApiException()
    {
        var gateway = new MockSavedSearchGateway();

        var badCampus = Assert.ThrowsAsync<ApiException>(async () =>
            await gateway.CreateSavedSearchAsync(new CreateSavedSearchRequest("Bad", ValidCriteria("UNKNOWN"), AlertState.Off)));
        Assert.That(badCampus!.ErrorCode, Is.EqualTo(ProblemCodes.CampusNotFound));

        for (var i = 1; i <= SavedSearch.MaxPerUser; i++)
        {
            await gateway.CreateSavedSearchAsync(new CreateSavedSearchRequest($"Search {i}", ValidCriteria(), AlertState.Off));
        }

        var limit = Assert.ThrowsAsync<ApiException>(async () =>
            await gateway.CreateSavedSearchAsync(new CreateSavedSearchRequest("11th", ValidCriteria(), AlertState.Off)));
        Assert.That(limit!.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        Assert.That(limit.ErrorCode, Is.EqualTo(ProblemCodes.LimitExceeded));

        await gateway.DeleteSavedSearchAsync((await gateway.ListMySavedSearchesAsync())[0].Id);
        var dup = Assert.ThrowsAsync<ApiException>(async () =>
            await gateway.CreateSavedSearchAsync(new CreateSavedSearchRequest("Search 1", ValidCriteria(), AlertState.Off)));
        Assert.That(dup!.ErrorCode, Is.EqualTo(ProblemCodes.ConcurrencyConflict));
    }

    [Test]
    public async Task MissingId_ThrowsNotFoundApiException()
    {
        var gateway = new MockSavedSearchGateway();

        var ex = Assert.ThrowsAsync<ApiException>(async () =>
            await gateway.DeleteSavedSearchAsync("missing-id"));

        Assert.That(ex!.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That(ex.ErrorCode, Is.EqualTo(ProblemCodes.NotFound));
        await Task.CompletedTask;
    }
}
