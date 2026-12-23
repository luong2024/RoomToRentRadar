using System.Net;
using System.Text;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RoomToRentRadar.Api.DependencyInjection;
using RoomToRentRadar.Api.Services.Ai;
using Xunit;

namespace RoomToRentRadarUnitTests;

/// <summary>US19 / T19.1 — Gemini qua biến môi trường runtime, key không lộ trên URL, luôn fallback khi lỗi.</summary>
public sealed class GeminiAiTextGeneratorTests
{
    private const string TestKey = "test-gemini-key-not-real";

    private static readonly IReadOnlyList<AiChatTurn> UserTurn = [new(true, "Phòng nào gần ICTU nhất?")];

    private sealed class FakeHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public HttpRequestMessage? LastRequest { get; private set; }
        public string? LastBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            LastBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    private static GeminiAiTextGenerator CreateSut(FakeHandler handler, string? apiKey = TestKey, string model = "gemini-2.5-flash") =>
        new(new HttpClient(handler),
            Options.Create(new AiOptions { Enabled = true, Provider = "Gemini", Model = model, ApiKey = apiKey, TimeoutSeconds = 5 }),
            NullLogger<GeminiAiTextGenerator>.Instance);

    private const string SuccessBody = """
        {"candidates":[{"content":{"parts":[{"text":"Phòng A cách ICTU 600m."},{"text":"Giá 1.8 triệu."}]}}]}
        """;

    [Fact]
    public async Task GenerateAsync_Success_JoinsPartsAndSendsKeyInHeaderNotUrl()
    {
        var handler = new FakeHandler(HttpStatusCode.OK, SuccessBody);

        var result = await CreateSut(handler).GenerateAsync("system", UserTurn);

        result.Should().Be("Phòng A cách ICTU 600m.\nGiá 1.8 triệu.");
        var request = handler.LastRequest!;
        request.Method.Should().Be(HttpMethod.Post);
        request.RequestUri!.AbsolutePath.Should().EndWith("/models/gemini-2.5-flash:generateContent");
        request.RequestUri.Query.Should().NotContain(TestKey);
        request.Headers.GetValues(GeminiAiTextGenerator.ApiKeyHeader).Should().ContainSingle().Which.Should().Be(TestKey);
        handler.LastBody.Should().Contain("system_instruction").And.Contain("\"role\":\"user\"");
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests, "{}")]
    [InlineData(HttpStatusCode.InternalServerError, "{}")]
    [InlineData(HttpStatusCode.OK, """{"candidates":[]}""")]
    [InlineData(HttpStatusCode.OK, "not-json")]
    public async Task GenerateAsync_ErrorOrEmptyResponse_ReturnsNullForFallback(HttpStatusCode status, string body)
    {
        var result = await CreateSut(new FakeHandler(status, body)).GenerateAsync("system", UserTurn);

        result.Should().BeNull();
    }

    [Fact]
    public async Task GenerateAsync_LastTurnNotFromUser_SkipsNetworkCall()
    {
        var handler = new FakeHandler(HttpStatusCode.OK, SuccessBody);

        var result = await CreateSut(handler).GenerateAsync("system", [new(false, "assistant")]);

        result.Should().BeNull();
        handler.LastRequest.Should().BeNull();
    }

    [Fact]
    public async Task GenerateAsync_ClaudeModelName_FallsBackToDefaultGeminiModel()
    {
        var handler = new FakeHandler(HttpStatusCode.OK, SuccessBody);

        await CreateSut(handler, model: "claude-opus-5-5").GenerateAsync("system", UserTurn);

        handler.LastRequest!.RequestUri!.AbsolutePath.Should().EndWith("/models/gemini-2.5-flash:generateContent");
    }

    [Theory]
    [InlineData("false", "Gemini", "gemini-2.5-flash", typeof(DisabledAiTextGenerator))]
    [InlineData("true", "Gemini", "gemini-2.5-flash", typeof(GeminiAiTextGenerator))]
    [InlineData("true", "gemini", "", typeof(GeminiAiTextGenerator))]
    [InlineData("true", "", "gemini-2.5-pro", typeof(GeminiAiTextGenerator))]
    public void AddRadarAi_SelectsProviderFromRuntimeConfig(string enabled, string provider, string model, Type expected)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Ai:Enabled"] = enabled,
                ["Ai:Provider"] = provider,
                ["Ai:Model"] = model,
                ["Ai:ApiKey"] = TestKey
            })
            .Build();

        using var serviceProvider = new ServiceCollection()
            .AddLogging()
            .AddRadarAi(config)
            .BuildServiceProvider();

        serviceProvider.GetRequiredService<IAiTextGenerator>().Should().BeOfType(expected);
    }

    [Theory]
    [InlineData("gemini-2.5-flash", true)]
    [InlineData("gemini-2.5-flash-lite", true)]
    [InlineData("gemini-2.5-pro", false)]
    public async Task GenerateAsync_FlashModels_DisableThinkingBudget(string model, bool expectThinkingOff)
    {
        var handler = new FakeHandler(HttpStatusCode.OK, SuccessBody);

        await CreateSut(handler, model: model).GenerateAsync("system", UserTurn);

        using var body = System.Text.Json.JsonDocument.Parse(handler.LastBody!);
        var config = body.RootElement.GetProperty("generationConfig");
        config.GetProperty("maxOutputTokens").GetInt32().Should().BeInRange(128, 1024);
        if (expectThinkingOff)
        {
            config.GetProperty("thinkingConfig").GetProperty("thinkingBudget").GetInt32().Should().Be(0);
        }
        else
        {
            config.TryGetProperty("thinkingConfig", out _).Should().BeFalse();
        }
    }

    private sealed class SequenceHandler(params HttpStatusCode[] statuses) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var status = statuses[Math.Min(Calls, statuses.Length - 1)];
            Calls++;
            var body = status == HttpStatusCode.OK ? SuccessBody : "{}";
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }

    private static GeminiAiTextGenerator CreateSut(HttpMessageHandler handler) =>
        new(new HttpClient(handler),
            Options.Create(new AiOptions { Enabled = true, Provider = "Gemini", Model = "gemini-2.5-flash", ApiKey = TestKey, TimeoutSeconds = 5 }),
            NullLogger<GeminiAiTextGenerator>.Instance);

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task GenerateAsync_TransientErrorThenSuccess_RetriesOnce(HttpStatusCode transient)
    {
        var handler = new SequenceHandler(transient, HttpStatusCode.OK);

        var result = await CreateSut(handler).GenerateAsync("system", UserTurn);

        result.Should().StartWith("Phòng A");
        handler.Calls.Should().Be(2);
    }

    [Fact]
    public async Task GenerateAsync_TransientErrorTwice_FallsBackAfterSingleRetry()
    {
        var handler = new SequenceHandler(HttpStatusCode.TooManyRequests, HttpStatusCode.TooManyRequests, HttpStatusCode.OK);

        (await CreateSut(handler).GenerateAsync("system", UserTurn)).Should().BeNull();
        handler.Calls.Should().Be(2);
    }

    [Fact]
    public async Task GenerateAsync_NonTransientError_DoesNotRetry()
    {
        var handler = new SequenceHandler(HttpStatusCode.BadRequest, HttpStatusCode.OK);

        (await CreateSut(handler).GenerateAsync("system", UserTurn)).Should().BeNull();
        handler.Calls.Should().Be(1);
    }
}
