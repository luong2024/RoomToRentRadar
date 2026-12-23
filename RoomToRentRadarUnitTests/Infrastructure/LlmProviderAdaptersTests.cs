using System.Net;
using System.Text;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Infrastructure.Adapters.Ai;
using RoomToRentRadar.Ports.Outbound.ExternalServices;

namespace RoomToRentRadarUnitTests.Infrastructure;

[TestFixture]
public sealed class LlmProviderAdaptersTests
{
    [Test]
    public async Task GeminiAdapter_FunctionCallResponse_ParsesToolCall()
    {
        var json = """
            {
              "candidates": [
                {
                  "content": {
                    "parts": [
                      {
                        "functionCall": {
                          "name": "search_rooms",
                          "args": { "maxRentVnd": 2000000 }
                        }
                      }
                    ]
                  }
                }
              ]
            }
            """;

        using var http = new HttpClient(new StubHttpMessageHandler(HttpStatusCode.OK, json));
        var adapter = new GeminiAiAssistantProviderAdapter(http, new AiAssistantSettings
        {
            Provider = AiAssistantSettings.GeminiProvider,
            ApiKey = "test-key",
            Model = "gemini-2.5-flash"
        });

        var result = await adapter.GenerateTurnAsync(new AiProviderRequest(
            "system",
            [new AiProviderMessage(AiProviderMessageRole.User, "Find rooms")],
            [new AiToolDefinition("search_rooms", "Search rooms", [])]));

        Assert.That(result.HasToolCalls, Is.True);
        Assert.That(result.ToolCalls[0].ToolName, Is.EqualTo("search_rooms"));
        Assert.That(result.ToolCalls[0].ArgumentsJson, Does.Contain("2000000"));
    }

    [Test]
    public async Task GeminiAdapter_Http429_ThrowsAiQuotaExceededException()
    {
        using var http = new HttpClient(new StubHttpMessageHandler(HttpStatusCode.TooManyRequests, "{}"));
        var adapter = new GeminiAiAssistantProviderAdapter(http, new AiAssistantSettings
        {
            Provider = AiAssistantSettings.GeminiProvider,
            ApiKey = "test-key"
        });

        Assert.ThrowsAsync<AiQuotaExceededException>(async () =>
            await adapter.GenerateTurnAsync(new AiProviderRequest("sys", [], [])));
    }

    [Test]
    public async Task GeminiAdapter_MissingApiKey_ThrowsAiProviderUnavailableException()
    {
        using var http = new HttpClient(new StubHttpMessageHandler(HttpStatusCode.OK, "{}"));
        var adapter = new GeminiAiAssistantProviderAdapter(http, new AiAssistantSettings
        {
            Provider = AiAssistantSettings.GeminiProvider,
            ApiKey = ""
        });

        Assert.ThrowsAsync<AiProviderUnavailableException>(async () =>
            await adapter.GenerateTurnAsync(new AiProviderRequest("sys", [], [])));
    }

    [Test]
    public async Task GeminiAdapter_SecondRoundToolResponse_SendsModelFunctionCallAndHeaderApiKey()
    {
        var handler = new StubHttpMessageHandler(HttpStatusCode.OK, """
            { "candidates": [{ "content": { "parts": [{ "text": "Found 1 room." }] } }] }
            """);
        using var http = new HttpClient(handler);
        var adapter = new GeminiAiAssistantProviderAdapter(http, new AiAssistantSettings
        {
            Provider = AiAssistantSettings.GeminiProvider,
            ApiKey = "secret-gemini-key",
            Model = "gemini-2.5-flash"
        });

        var call = new AiToolCallRequest("c1", "search_rooms", "{\"maxRentVnd\":2000000}");
        var result = await adapter.GenerateTurnAsync(new AiProviderRequest(
            "system",
            [
                new AiProviderMessage(AiProviderMessageRole.User, "Find rooms"),
                new AiProviderMessage(AiProviderMessageRole.Assistant, string.Empty, ToolCalls: [call]),
                new AiProviderMessage(AiProviderMessageRole.Tool, "{\"totalCount\":1}", ToolName: "search_rooms", ToolCallId: "c1")
            ],
            []));

        Assert.That(result.Text, Is.EqualTo("Found 1 room."));
        Assert.That(handler.LastRequestUri, Does.Not.Contain("key="));
        Assert.That(handler.LastApiKeyHeader, Is.EqualTo("secret-gemini-key"));
        Assert.That(handler.LastRequestBody, Does.Contain("\"role\":\"model\""));
        Assert.That(handler.LastRequestBody, Does.Contain("\"functionCall\""));
        Assert.That(handler.LastRequestBody, Does.Contain("\"functionResponse\""));
    }

    [Test]
    public async Task GeminiAdapter_Timeout_ThrowsAiProviderUnavailableException()
    {
        using var http = new HttpClient(new TimeoutHttpMessageHandler());
        var adapter = new GeminiAiAssistantProviderAdapter(http, new AiAssistantSettings
        {
            Provider = AiAssistantSettings.GeminiProvider,
            ApiKey = "test-key"
        });

        Assert.ThrowsAsync<AiProviderUnavailableException>(async () =>
            await adapter.GenerateTurnAsync(new AiProviderRequest("sys", [], [])));
    }

    [Test]
    public async Task OpenAiCompatibleAdapter_ToolCallResponse_ParsesQwenToolCall()
    {
        var json = """
            {
              "choices": [
                {
                  "message": {
                    "role": "assistant",
                    "content": null,
                    "tool_calls": [
                      {
                        "id": "call_1",
                        "type": "function",
                        "function": {
                          "name": "list_open_reports",
                          "arguments": "{\"pageSize\":5}"
                        }
                      }
                    ]
                  }
                }
              ]
            }
            """;

        using var http = new HttpClient(new StubHttpMessageHandler(HttpStatusCode.OK, json));
        var adapter = new OpenAiCompatibleAiAssistantProviderAdapter(http, new AiAssistantSettings
        {
            Provider = AiAssistantSettings.OpenAiCompatibleProvider,
            BaseUrl = "http://localhost:11434/v1",
            Model = "qwen2.5:7b"
        });

        var result = await adapter.GenerateTurnAsync(new AiProviderRequest(
            "system",
            [new AiProviderMessage(AiProviderMessageRole.User, "Open reports")],
            [new AiToolDefinition("list_open_reports", "List open reports", [])]));

        Assert.That(result.HasToolCalls, Is.True);
        Assert.That(result.ToolCalls[0].CallId, Is.EqualTo("call_1"));
        Assert.That(result.ToolCalls[0].ToolName, Is.EqualTo("list_open_reports"));
        Assert.That(result.ToolCalls[0].ArgumentsJson, Does.Contain("5"));
    }

    [Test]
    public async Task OpenAiCompatibleAdapter_Http503_ThrowsAiProviderUnavailableException()
    {
        using var http = new HttpClient(new StubHttpMessageHandler(HttpStatusCode.ServiceUnavailable, "{}"));
        var adapter = new OpenAiCompatibleAiAssistantProviderAdapter(http, new AiAssistantSettings
        {
            Provider = AiAssistantSettings.OpenAiCompatibleProvider,
            BaseUrl = "http://localhost:11434/v1"
        });

        Assert.ThrowsAsync<AiProviderUnavailableException>(async () =>
            await adapter.GenerateTurnAsync(new AiProviderRequest("sys", [], [])));
    }

    [Test]
    public async Task OpenAiCompatibleAdapter_SecondRoundToolResponse_SendsAssistantToolCallsBeforeTool()
    {
        var handler = new StubHttpMessageHandler(HttpStatusCode.OK, """
            { "choices": [{ "message": { "role": "assistant", "content": "Done." } }] }
            """);
        using var http = new HttpClient(handler);
        var adapter = new OpenAiCompatibleAiAssistantProviderAdapter(http, new AiAssistantSettings
        {
            Provider = AiAssistantSettings.OpenAiCompatibleProvider,
            BaseUrl = "http://localhost:11434/v1",
            Model = "qwen2.5:7b"
        });

        var call = new AiToolCallRequest("call_1", "list_open_reports", "{\"pageSize\":5}");
        var result = await adapter.GenerateTurnAsync(new AiProviderRequest(
            "system",
            [
                new AiProviderMessage(AiProviderMessageRole.User, "Open reports"),
                new AiProviderMessage(AiProviderMessageRole.Assistant, string.Empty, ToolCalls: [call]),
                new AiProviderMessage(AiProviderMessageRole.Tool, "{\"totalCount\":2}", ToolName: "list_open_reports", ToolCallId: "call_1")
            ],
            []));

        Assert.That(result.Text, Is.EqualTo("Done."));
        Assert.That(handler.LastRequestBody, Does.Contain("\"role\":\"assistant\""));
        Assert.That(handler.LastRequestBody, Does.Contain("\"tool_calls\""));
        Assert.That(handler.LastRequestBody, Does.Contain("\"role\":\"tool\""));
        Assert.That(handler.LastRequestBody!.IndexOf("\"tool_calls\"", StringComparison.Ordinal),
            Is.LessThan(handler.LastRequestBody.IndexOf("\"role\":\"tool\"", StringComparison.Ordinal)));
    }

    [Test]
    public async Task OpenAiCompatibleAdapter_MissingMessageProperty_ReturnsEmptyResponseInsteadOfThrowing()
    {
        using var http = new HttpClient(new StubHttpMessageHandler(HttpStatusCode.OK, """{ "choices": [{}] }"""));
        var adapter = new OpenAiCompatibleAiAssistantProviderAdapter(http, new AiAssistantSettings
        {
            Provider = AiAssistantSettings.OpenAiCompatibleProvider,
            BaseUrl = "http://localhost:11434/v1"
        });

        var result = await adapter.GenerateTurnAsync(new AiProviderRequest("sys", [], []));

        Assert.That(result.Text, Is.Null);
        Assert.That(result.HasToolCalls, Is.False);
    }

    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly HttpStatusCode _statusCode;
        private readonly string _body;

        public string? LastRequestUri { get; private set; }
        public string? LastRequestBody { get; private set; }
        public string? LastApiKeyHeader { get; private set; }

        public StubHttpMessageHandler(HttpStatusCode statusCode, string body)
        {
            _statusCode = statusCode;
            _body = body;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequestUri = request.RequestUri?.ToString();
            LastApiKeyHeader = request.Headers.TryGetValues("x-goog-api-key", out var values)
                ? values.FirstOrDefault()
                : null;
            LastRequestBody = request.Content is null
                ? null
                : await request.Content.ReadAsStringAsync(cancellationToken);

            return new HttpResponseMessage(_statusCode)
            {
                Content = new StringContent(_body, Encoding.UTF8, "application/json")
            };
        }
    }

    private sealed class TimeoutHttpMessageHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new TaskCanceledException("Simulated HTTP client timeout.");
    }
}
