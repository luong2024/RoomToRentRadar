using System.Net;
using System.Net.Http.Json;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Http;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Requests.Rooms;
using RoomToRentRadar.Ports.Contracts.Requests.SavedSearches;
using RoomToRentRadar.Ports.Contracts.Responses.SavedSearches;

namespace RoomToRentRadarUnitTests.ClientAdapters;

[TestFixture]
public class HttpSavedSearchGatewayTests
{
    private static SavedSearchDto SampleDto(AlertState state = AlertState.Active) =>
        new(
            "ss-1",
            "Near ICTU",
            new SearchCriteriaDto("ICTU", 1_000_000, 2_500_000, null, null, new[] { RoomType.BoardingRoom }, 2.0, "distance", null),
            state,
            DateTime.UtcNow,
            DateTime.UtcNow);

    [Test]
    public async Task AllOperations_CallExpectedEndpointsAndDeserializeDtos()
    {
        var handler = new StubHttpMessageHandler(req =>
        {
            if (req.Method == HttpMethod.Get && req.RequestUri!.AbsolutePath == "/api/me/saved-searches")
            {
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new[] { SampleDto() }) };
            }

            if (req.Method == HttpMethod.Post && req.RequestUri!.AbsolutePath == "/api/me/saved-searches")
            {
                return new HttpResponseMessage(HttpStatusCode.Created) { Content = JsonContent.Create(SampleDto()) };
            }

            if (req.Method == HttpMethod.Put && req.RequestUri!.AbsolutePath == "/api/me/saved-searches/ss-1")
            {
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(SampleDto()) };
            }

            if (req.Method == HttpMethod.Put && req.RequestUri!.AbsolutePath == "/api/me/saved-searches/ss-1/alert")
            {
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(SampleDto(AlertState.Paused)) };
            }

            if (req.Method == HttpMethod.Delete && req.RequestUri!.AbsolutePath == "/api/me/saved-searches/ss-1")
            {
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://localhost:5000") };
        var gateway = new HttpSavedSearchGateway(client);

        var criteria = new SearchCriteriaDto("ICTU", null, 2_500_000, null, null, null, null, "distance", null);
        var list = await gateway.ListMySavedSearchesAsync();
        var created = await gateway.CreateSavedSearchAsync(new CreateSavedSearchRequest("Near ICTU", criteria, AlertState.Active));
        var updated = await gateway.UpdateSavedSearchAsync("ss-1", new UpdateSavedSearchRequest("Updated", criteria));
        var paused = await gateway.SetSavedSearchAlertAsync("ss-1", new SetAlertStateRequest(AlertState.Paused));
        await gateway.DeleteSavedSearchAsync("ss-1");

        Assert.Multiple(() =>
        {
            Assert.That(list, Has.Count.EqualTo(1));
            Assert.That(created.Id, Is.EqualTo("ss-1"));
            Assert.That(updated.Id, Is.EqualTo("ss-1"));
            Assert.That(paused.AlertState, Is.EqualTo(AlertState.Paused));
            Assert.That(handler.Requests, Has.Count.EqualTo(5));
        });
    }

    [Test]
    public async Task Create_Conflict_ThrowsApiExceptionWithErrorCode()
    {
        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.Conflict)
        {
            Content = JsonContent.Create(new { title = "Conflict", status = 409, errorCode = "LIMIT_EXCEEDED" })
        });
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://localhost:5000") };
        var gateway = new HttpSavedSearchGateway(client);
        var criteria = new SearchCriteriaDto("ICTU", null, null, null, null, null, null, "distance", null);

        await Assert.ThatAsync(
            async () => await gateway.CreateSavedSearchAsync(new CreateSavedSearchRequest("11th", criteria, AlertState.Off)),
            Throws.TypeOf<ApiException>()
                .With.Property(nameof(ApiException.ErrorCode)).EqualTo("LIMIT_EXCEEDED"));
    }
}
