using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RoomToRentRadar.Infrastructure.Chat;
using RoomToRentRadar.Ports.Models.Chat;
using RoomToRentRadar.Shared.Chat;
using RoomToRentRadar.Shared.Listings;

namespace RoomToRentRadar.Api.Tests.Unit;

[TestFixture]
public sealed class GeminiListingChatResponderTests
{
    private static readonly ListingChatContext SampleContext = new(
        Guid.Parse("11111111-1111-1111-1111-111111111111"),
        "Phòng trọ Bách Khoa",
        "Phòng thoáng mát, gần trường",
        3_500_000,
        3_500_000,
        22,
        RoomType.SingleRoom,
        1,
        "12 Tạ Quang Bửu, Hà Nội",
        ListingStatus.Published,
        "Anh Chủ Trọ",
        ["Wifi", "AirConditioner"],
        ["Không hút thuốc"],
        new ListingChatHouseRulesContext("22h - 6h", "Không qua đêm", "Được nấu ăn", "Gửi xe tầng 1"),
        []);

    [Test]
    public async Task GenerateReplyAsync_ValidApiKey_SendsKeyInHeaderAndNeverInQueryString()
    {
        const string apiKey = "test-gemini-secret-key-xyz";
        const string geminiResponse =
            """
            {
              "candidates": [
                {
                  "content": {
                    "parts": [
                      {
                        "text": "{\"reply\":\"Giá phòng là 3.500.000 đ/tháng.\",\"suggest_handoff\":false,\"handoff_reason\":null}"
                      }
                    ]
                  }
                }
              ]
            }
            """;

        var handler = new StubHttpMessageHandler((_, _) => Task.FromResult(JsonResponse(geminiResponse)));
        var responder = CreateResponder(handler, apiKey: apiKey, timeoutSeconds: 5);

        var reply = await responder.GenerateReplyAsync(SampleContext, "Giá bao nhiêu?", CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(handler.RequestCount, Is.EqualTo(1));
            Assert.That(handler.LastRequestUri, Is.Not.Null);
            Assert.That(handler.LastRequestUri!.Query, Is.Empty);
            Assert.That(handler.LastRequestUri.AbsoluteUri, Does.Not.Contain("key="));
            Assert.That(handler.LastRequestUri.AbsoluteUri, Does.Not.Contain(apiKey));
            Assert.That(handler.LastApiKeyHeader, Is.EqualTo(apiKey));
            Assert.That(reply.Content, Is.EqualTo("Giá phòng là 3.500.000 đ/tháng."));
            Assert.That(reply.SuggestHandoff, Is.False);
            Assert.That(reply.HandoffReason, Is.Null);
        });
    }

    [Test]
    public async Task GenerateReplyAsync_BlankApiKey_FallsBackWithoutMakingHttpRequest()
    {
        var handler = new StubHttpMessageHandler((_, _) => Task.FromResult(JsonResponse("{}")));
        var responder = CreateResponder(handler, apiKey: "   ", timeoutSeconds: 5);

        var reply = await responder.GenerateReplyAsync(SampleContext, "Giá thuê và tiền cọc bao nhiêu?", CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(handler.RequestCount, Is.Zero);
            Assert.That(reply.Content, Does.Contain("3,500,000").Or.Contain("3.500.000"));
            Assert.That(reply.SuggestHandoff, Is.False);
        });
    }

    [Test]
    public async Task GenerateReplyAsync_ExceedsConfiguredTimeoutSeconds_FallsBackToRuleBasedReply()
    {
        var handler = new StubHttpMessageHandler(async (_, ct) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(10), ct);
            return JsonResponse("{}");
        });
        var responder = CreateResponder(handler, apiKey: "test-key", timeoutSeconds: 1);

        var reply = await responder.GenerateReplyAsync(SampleContext, "Giá phòng bao nhiêu?", CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(handler.RequestCount, Is.EqualTo(1));
            Assert.That(reply.Content, Is.Not.Empty);
            Assert.That(reply.Content, Does.Contain(SampleContext.Title));
        });
    }

    [Test]
    public void GenerateReplyAsync_WhenCallerCancels_PropagatesOperationCanceledException()
    {
        using var cts = new CancellationTokenSource();
        var handler = new StubHttpMessageHandler((_, _) =>
        {
            cts.Cancel();
            throw new OperationCanceledException(cts.Token);
        });
        var responder = CreateResponder(handler, apiKey: "test-key", timeoutSeconds: 5);

        Assert.That(
            async () => await responder.GenerateReplyAsync(SampleContext, "Xin chào", cts.Token),
            Throws.InstanceOf<OperationCanceledException>());
    }

    [Test]
    public async Task GenerateReplyAsync_NonSuccessHttpStatus_FallsBackToRuleBasedReply()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)));
        var responder = CreateResponder(handler, apiKey: "test-key", timeoutSeconds: 5);

        var reply = await responder.GenerateReplyAsync(SampleContext, "Cho mình hẹn lịch xem phòng", CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(handler.RequestCount, Is.EqualTo(1));
            Assert.That(reply.SuggestHandoff, Is.True);
            Assert.That(reply.HandoffReason, Is.Not.Null.And.Not.Empty);
        });
    }

    [Test]
    public async Task GenerateReplyAsync_MarkdownFencedStructuredJson_ParsesFields()
    {
        const string geminiResponse =
            """
            {
              "candidates": [
                {
                  "content": {
                    "parts": [
                      {
                        "text": "```json\n{\"reply\":\"Mình sẽ kết nối chủ nhà giúp bạn.\",\"suggest_handoff\":true,\"handoff_reason\":\"Đặt lịch xem phòng\"}\n```"
                      }
                    ]
                  }
                }
              ]
            }
            """;

        var handler = new StubHttpMessageHandler((_, _) => Task.FromResult(JsonResponse(geminiResponse)));
        var responder = CreateResponder(handler, apiKey: "test-key", timeoutSeconds: 5);

        var reply = await responder.GenerateReplyAsync(SampleContext, "Hẹn xem phòng", CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(reply.Content, Is.EqualTo("Mình sẽ kết nối chủ nhà giúp bạn."));
            Assert.That(reply.SuggestHandoff, Is.True);
            Assert.That(reply.HandoffReason, Is.EqualTo("Đặt lịch xem phòng"));
        });
    }

    private static GeminiListingChatResponder CreateResponder(
        HttpMessageHandler handler,
        string apiKey,
        int timeoutSeconds)
    {
        var options = Options.Create(new ChatAiOptions
        {
            GeminiApiKey = apiKey,
            Model = "gemini-3.5-flash-lite",
            TimeoutSeconds = timeoutSeconds
        });

        var client = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://generativelanguage.googleapis.com/")
        };

        return new GeminiListingChatResponder(client, options, NullLogger<GeminiListingChatResponder>.Instance);
    }

    private static HttpResponseMessage JsonResponse(string json) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };

    private sealed class StubHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        public int RequestCount { get; private set; }
        public Uri? LastRequestUri { get; private set; }
        public string? LastApiKeyHeader { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            RequestCount++;
            LastRequestUri = request.RequestUri;
            LastApiKeyHeader = request.Headers.TryGetValues("x-goog-api-key", out var values)
                ? values.SingleOrDefault()
                : null;
            return respond(request, cancellationToken);
        }
    }
}
