using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Moq;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Core.Models.Authentication;
using RoomToRentRadar.Infrastructure.Api;
using RoomToRentRadar.Models.InspectionChecklists;
using RoomToRentRadar.Services.InspectionChecklists;

namespace RoomToRentRadarUnitTests.Features.InspectionChecklists;

[TestFixture]
public sealed class InspectionChecklistServiceTests
{
    private static readonly (Guid UserId, long Epoch) Owner = (Guid.NewGuid(), 7);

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
        var result = await Service(client).GetAsync(" room A ", Owner);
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
        await Service(client).SaveAsync("room-1", [new("lighting", true, null)], Owner);
    }

    [TestCase(HttpStatusCode.Unauthorized)]
    [TestCase(HttpStatusCode.Forbidden)]
    [TestCase(HttpStatusCode.NotFound)]
    [TestCase(HttpStatusCode.Conflict)]
    public void Save_PropagatesHttpStatusForUiHandling(HttpStatusCode status)
    {
        using var client = Client(_ => Task.FromResult(new HttpResponseMessage(status)));
        var exception = Assert.ThrowsAsync<HttpRequestException>(() =>
            Service(client).SaveAsync("room-1", [new("locks", false, null)], Owner));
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
        Assert.ThrowsAsync<JsonException>(() => Service(client).GetAsync("room-1", Owner));
    }

    [TestCase(500, true)]
    [TestCase(501, false)]
    public async Task Save_EnforcesNoteLimit(int length, bool accepted)
    {
        using var client = Client(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            { Content = JsonContent.Create(Checklist()) }));
        var service = Service(client);
        Task Save() => service.SaveAsync("room-1", [new("locks", true, new string('x', length))], Owner);
        if (accepted) await Save();
        else Assert.ThrowsAsync<ArgumentException>(Save);
    }

    internal static InspectionChecklistDto Checklist(string roomId = "room-1") => new(roomId,
    [
        new("locks", "Locks", true, "Secure lock"), new("lighting", "Lighting", false, null),
        new("water_supply", "Water supply", false, null), new("ventilation", "Ventilation", false, null)
    ], DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow);

    [TestCase(false, false)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public void Request_RejectsExpiredOwnerBeforeSending(bool saving, bool sameUser)
    {
        var session = Session();
        if (sameUser) session.SetupGet(s => s.SessionEpoch).Returns(Owner.Epoch + 1);
        else session.SetupGet(s => s.CurrentUser).Returns(new AuthUser(Guid.NewGuid(), "other@test.com", "STUDENT", "LOCAL", true));
        var sent = 0;
        using var client = Client(_ =>
        {
            sent++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(Checklist()) });
        });
        var service = Service(client, session.Object);

        Assert.CatchAsync<OperationCanceledException>(() => saving
            ? service.SaveAsync("room-1", [new("locks", false, null)], Owner)
            : service.GetAsync("room-1", Owner));
        Assert.That(sent, Is.Zero);
    }

    [TestCase(false, false)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public void Request_SessionChangesDuringTokenRead_DoesNotSendUnderNewSession(bool saving, bool sameUser)
    {
        var session = Session();
        var token = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        session.Setup(s => s.GetAccessTokenAsync(It.IsAny<CancellationToken>())).Returns(token.Task);
        var sent = 0;
        using var client = new HttpClient(new AuthenticationHeaderHandler(session.Object, new Handler(_ =>
        {
            sent++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(Checklist()) });
        }))) { BaseAddress = new Uri("https://example.test/") };
        var service = Service(client, session.Object);
        var request = saving
            ? service.SaveAsync("room-1", [new("locks", false, null)], Owner)
            : service.GetAsync("room-1", Owner);
        session.Verify(s => s.GetAccessTokenAsync(It.IsAny<CancellationToken>()), Times.Once);
        if (!sameUser) session.SetupGet(s => s.CurrentUser).Returns(new AuthUser(Guid.NewGuid(), "other@test.com", "STUDENT", "LOCAL", true));
        session.SetupGet(s => s.SessionEpoch).Returns(Owner.Epoch + 1);

        token.SetResult("new-session-token");

        Assert.CatchAsync<OperationCanceledException>(async () => await request);
        Assert.That(sent, Is.Zero);
    }

    [Test]
    public async Task AdditionalServerItem_RoundTripsWithoutClientCatalogChanges()
    {
        var stored = Checklist() with
        { Items = [.. Checklist().Items, new("power_outlets", "Power outlets", false, "Near desk")] };
        var requests = new List<HttpMethod>();
        using var client = Client(async request =>
        {
            requests.Add(request.Method);
            if (request.Method == HttpMethod.Put)
            {
                using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
                var items = json.RootElement.GetProperty("items");
                Assert.That(items.GetArrayLength(), Is.EqualTo(1));
                Assert.That(items[0].GetProperty("code").GetString(), Is.EqualTo("power_outlets"));
                Assert.That(items[0].GetProperty("isCompleted").GetBoolean(), Is.True);
                Assert.That(items[0].GetProperty("note").GetString(), Is.EqualTo("Both sockets work"));
                Assert.That(json.RootElement.EnumerateObject().Select(p => p.Name), Is.EqualTo(new[] { "items" }));
                stored = stored with { Items = stored.Items.Select(item => item.Code == "power_outlets"
                    ? item with { IsCompleted = true, Note = "Both sockets work" } : item).ToArray() };
            }
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(stored) };
        });
        var service = Service(client);

        var loaded = await service.GetAsync("room-1", Owner);
        Assert.That(loaded.Items, Has.Count.EqualTo(5));
        Assert.That(loaded.Items[^1], Is.EqualTo(new InspectionChecklistItemDto("power_outlets", "Power outlets", false, "Near desk")));
        var saved = await service.SaveAsync("room-1", [new("power_outlets", true, "Both sockets work")], Owner);

        Assert.That(requests, Is.EqualTo(new[] { HttpMethod.Get, HttpMethod.Put }));
        Assert.That(saved.Items[^1], Is.EqualTo(new InspectionChecklistItemDto("power_outlets", "Power outlets", true, "Both sockets work")));
        Assert.That(saved.Items[0].Note, Is.EqualTo("Secure lock"));
    }

    [TestCase("null-list")]
    [TestCase("null-item")]
    [TestCase("blank-code")]
    [TestCase("blank-label")]
    [TestCase("duplicate-code")]
    [TestCase("long-note")]
    public void Get_RejectsMalformedItemsEvenWhenRequiredItemsArePresent(string malformed)
    {
        var response = Checklist();
        response = malformed switch
        {
            "null-list" => response with { Items = null! },
            "null-item" => response with { Items = [.. response.Items, null!] },
            "blank-code" => response with { Items = [.. response.Items, new(" ", "Extra item", false, null)] },
            "blank-label" => response with { Items = [.. response.Items, new("extra_item", " ", false, null)] },
            "duplicate-code" => response with { Items = [.. response.Items, response.Items[0]] },
            "long-note" => response with { Items = [.. response.Items, new("extra_item", "Extra item", false, new string('x', 501))] },
            _ => throw new ArgumentOutOfRangeException(nameof(malformed))
        };
        using var client = Client(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            { Content = JsonContent.Create(response) }));

        Assert.ThrowsAsync<JsonException>(() => Service(client).GetAsync("room-1", Owner));
    }

    [TestCase("empty")]
    [TestCase("null-item")]
    [TestCase("blank-code")]
    [TestCase("duplicate-code")]
    public void Save_RejectsMalformedUpdatesBeforeSending(string malformed)
    {
        IReadOnlyList<SaveInspectionChecklistItem> updates = malformed switch
        {
            "empty" => [],
            "null-item" => [null!],
            "blank-code" => [new(" ", true, null)],
            "duplicate-code" => [new("extra_item", true, "First"), new("extra_item", false, "Second")],
            _ => throw new ArgumentOutOfRangeException(nameof(malformed))
        };
        var sent = 0;
        using var client = Client(_ =>
        {
            sent++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(Checklist()) });
        });

        Assert.ThrowsAsync<ArgumentException>(() => Service(client).SaveAsync("room-1", updates, Owner));
        Assert.That(sent, Is.Zero);
    }

    private static HttpClient Client(Func<HttpRequestMessage, Task<HttpResponseMessage>> response) =>
        new(new Handler(response)) { BaseAddress = new Uri("https://example.test/") };

    private static InspectionChecklistService Service(HttpClient client, IAuthenticationSessionService? session = null) =>
        new(new ApiClient(client), session ?? Session().Object);

    private static Mock<IAuthenticationSessionService> Session()
    {
        var session = new Mock<IAuthenticationSessionService>();
        session.SetupGet(s => s.IsAuthenticated).Returns(true);
        session.SetupGet(s => s.CurrentUser).Returns(new AuthUser(Owner.UserId, "student@test.com", "STUDENT", "LOCAL", true));
        session.SetupGet(s => s.SessionEpoch).Returns(Owner.Epoch);
        return session;
    }

    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> response) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => response(request);
    }
}
