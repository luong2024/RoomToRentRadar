using System.Net;
using System.Net.Http.Headers;
using RoomToRentRadar.Services.Maps.Core;

namespace RoomToRentRadarUnitTests.Services.Maps;

[TestFixture]
public class TileRetryHandlerTests
{
    private readonly List<TimeSpan> _pauses = [];

    [SetUp]
    public void SetUp() => _pauses.Clear();

    private async Task<(HttpStatusCode Status, int Calls)> SendAsync(params HttpResponseMessage[] responses)
    {
        var server = new ScriptedHandler(responses);
        using var client = new HttpClient(new TileRetryHandler(server, maxRetries: 2, (pause, _) =>
        {
            _pauses.Add(pause);
            return Task.CompletedTask;
        }));

        using var response = await client.GetAsync("https://tile.openstreetmap.org/1/1/1.png");
        return (response.StatusCode, server.Calls);
    }

    private static HttpResponseMessage Answer(HttpStatusCode status, TimeSpan? retryAfter = null)
    {
        var response = new HttpResponseMessage(status);
        if (retryAfter is { } pause)
        {
            response.Headers.RetryAfter = new RetryConditionHeaderValue(pause);
        }

        return response;
    }

    [TestCase(HttpStatusCode.TooManyRequests)]
    [TestCase(HttpStatusCode.ServiceUnavailable)]
    public async Task SendAsync_TransientFailureThenSuccess_RetriesAfterAPause(HttpStatusCode failure)
    {
        var (status, calls) = await SendAsync(Answer(failure), Answer(HttpStatusCode.OK));

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(calls, Is.EqualTo(2));
            Assert.That(_pauses, Has.Count.EqualTo(1));
            Assert.That(_pauses[0], Is.GreaterThan(TimeSpan.Zero));
        });
    }

    [Test]
    public async Task SendAsync_KeepsFailing_StopsAfterTwoRetriesWithAGrowingPause()
    {
        var (status, calls) = await SendAsync(
            Answer(HttpStatusCode.BadGateway), Answer(HttpStatusCode.BadGateway), Answer(HttpStatusCode.BadGateway));

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(HttpStatusCode.BadGateway));
            Assert.That(calls, Is.EqualTo(3));
            Assert.That(_pauses, Has.Count.EqualTo(2));
            Assert.That(_pauses[1], Is.GreaterThan(_pauses[0]));
        });
    }

    [TestCase(HttpStatusCode.NotFound)]
    [TestCase(HttpStatusCode.Forbidden)]
    public async Task SendAsync_RefusedByTheServer_DoesNotRetry(HttpStatusCode refusal)
    {
        var (status, calls) = await SendAsync(Answer(refusal));

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(refusal));
            Assert.That(calls, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task SendAsync_ServerAsksForAShortPause_WaitsThatLong()
    {
        await SendAsync(
            Answer(HttpStatusCode.TooManyRequests, TimeSpan.FromSeconds(3)), Answer(HttpStatusCode.OK));

        Assert.That(_pauses, Is.EqualTo(new[] { TimeSpan.FromSeconds(3) }));
    }

    [Test]
    public async Task SendAsync_ServerAsksForALongPause_GivesUpInsteadOfAskingEarly()
    {
        var (status, calls) = await SendAsync(Answer(HttpStatusCode.TooManyRequests, TimeSpan.FromMinutes(5)));

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(HttpStatusCode.TooManyRequests));
            Assert.That(calls, Is.EqualTo(1));
            Assert.That(_pauses, Is.Empty);
        });
    }

    private sealed class ScriptedHandler(HttpResponseMessage[] responses) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(responses[Calls++]);
    }
}
