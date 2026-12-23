using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using RoomToRentRadar.Infrastructure.Api;
using RoomToRentRadar.Models.InspectionChecklists;
using RoomToRentRadar.Services.InspectionChecklists;

namespace RoomToRentRadarUnitTests.Features.InspectionChecklists;

[TestFixture]
public sealed class InspectionChecklistServiceTests
{
    [Test]
    public async Task Get_EscapesRoomIdAndRestoresCompletionAndNote()
    {
        using var client = Client(async request =>
        {
            Assert.That(request.Method, Is.EqualTo(HttpMethod.Get));
            Assert.That(request.RequestUri!.AbsolutePath, Is.EqualTo("/api/v1/rooms/room%20A/inspection-checklist"));
            await Task.CompletedTask;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(Checklist("room A")) };
        });
        var result = await new InspectionChecklistService(new ApiClient(client)).GetAsync(" room A ");
        Assert.That(result.Items.Single(i => i.Code == "locks").Note, Is.EqualTo("Secure lock"));
        Assert.That(result.Items.Single(i => i.Code == "locks").IsCompleted, Is.True);
    }

    [Test]
    public async Task Save_SendsOnlyProvidedItemAndAllowsClearingNote()
    {
        using var client = Client(async request =>
        {
            Assert.That(request.Method, Is.EqualTo(HttpMethod.Put));
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
            Assert.That(body.RootElement.EnumerateObject().Select(p => p.Name), Is.EqualTo(new[] { "items" }));
            var items = body.RootElement.GetProperty("items");
            Assert.That(items.GetArrayLength(), Is.EqualTo(1));
            Assert.That(items[0].GetProperty("code").GetString(), Is.EqualTo("lighting"));
            Assert.That(items[0].GetProperty("isCompleted").GetBoolean(), Is.True);
            Assert.That(items[0].GetProperty("note").ValueKind, Is.EqualTo(JsonValueKind.Null));
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(Checklist()) };
        });
        await new InspectionChecklistService(new ApiClient(client))
            .SaveAsync("room-1", [new("lighting", true, null)]);
    }

    [TestCase(HttpStatusCode.Unauthorized)]
    [TestCase(HttpStatusCode.Forbidden)]
    [TestCase(HttpStatusCode.NotFound)]
    [TestCase(HttpStatusCode.Conflict)]
    public void Save_PropagatesHttpStatusForUiHandling(HttpStatusCode status)
    {
        using var client = Client(_ => Task.FromResult(new HttpResponseMessage(status)));
        var exception = Assert.ThrowsAsync<HttpRequestException>(() =>
            new InspectionChecklistService(new ApiClient(client)).SaveAsync("room-1", [new("locks", false, null)]));
        Assert.That(exception!.StatusCode, Is.EqualTo(status));
    }

    [TestCase("wrong-room", false)]
    [TestCase("room-1", true)]
    public void Get_RejectsWrongRoomOrMissingItems(string roomId, bool missingItems)
    {
        var response = Checklist(roomId);
        if (missingItems) response = response with { Items = response.Items.Take(1).ToArray() };
        using var client = Client(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            { Content = JsonContent.Create(response) }));
        Assert.ThrowsAsync<JsonException>(() => new InspectionChecklistService(new ApiClient(client)).GetAsync("room-1"));
    }

    [TestCase(500, true)]
    [TestCase(501, false)]
    public async Task Save_EnforcesNoteLimit(int length, bool accepted)
    {
        using var client = Client(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            { Content = JsonContent.Create(Checklist()) }));
        var service = new InspectionChecklistService(new ApiClient(client));
        Task Save() => service.SaveAsync("room-1", [new("locks", true, new string('x', length))]);
        if (accepted) await Save();
        else Assert.ThrowsAsync<ArgumentException>(Save);
    }

    internal static InspectionChecklistDto Checklist(string roomId = "room-1") => new(roomId,
    [
        new("locks", "Locks", true, "Secure lock"), new("lighting", "Lighting", false, null),
        new("water_supply", "Water supply", false, null), new("ventilation", "Ventilation", false, null)
    ], DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow);

    private static HttpClient Client(Func<HttpRequestMessage, Task<HttpResponseMessage>> response) =>
        new(new Handler(response)) { BaseAddress = new Uri("https://example.test/") };

    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> response) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => response(request);
    }
}
