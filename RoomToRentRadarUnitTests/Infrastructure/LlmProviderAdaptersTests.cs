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
    public void GeminiAdapter_Http429_ThrowsAiQuotaExceededException()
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
    public void GeminiAdapter_MissingApiKey_ThrowsAiProviderUnavailableException()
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
    public void OpenAiCompatibleAdapter_Http503_ThrowsAiProviderUnavailableException()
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

    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly HttpStatusCode _statusCode;
        private readonly string _body;

        public StubHttpMessageHandler(HttpStatusCode statusCode, string body)
        {
            _statusCode = statusCode;
            _body = body;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(_statusCode)
            {
                Content = new StringContent(_body, Encoding.UTF8, "application/json")
            });
    }
}
