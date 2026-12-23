using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Outbound.ExternalServices;

namespace RoomToRentRadar.Infrastructure.Adapters.Ai;

public sealed class OpenAiCompatibleAiAssistantProviderAdapter : IAiAssistantProviderPort
{
    private readonly HttpClient _httpClient;
    private readonly AiAssistantSettings _settings;

    public OpenAiCompatibleAiAssistantProviderAdapter(HttpClient httpClient, AiAssistantSettings settings)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(settings);
        _httpClient = httpClient;
        _settings = settings;
    }

    public async Task<AiProviderResponse> GenerateTurnAsync(
        AiProviderRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(_settings.BaseUrl))
        {
            throw new AiProviderUnavailableException("OpenAI-compatible BaseUrl is not configured.");
        }

        var endpoint = $"{_settings.BaseUrl.TrimEnd('/')}/chat/completions";
        var payload = BuildPayload(request);
        var jsonBody = JsonSerializer.Serialize(payload);

        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(jsonBody, Encoding.UTF8, "application/json")
        };

        if (!string.IsNullOrWhiteSpace(_settings.ApiKey))
        {
            httpRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _settings.ApiKey.Trim());
        }

        HttpResponseMessage httpResponse;
        try
        {
            httpResponse = await _httpClient.SendAsync(httpRequest, ct);
        }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new AiProviderUnavailableException("LLM provider request timed out.", ex);
        }
        catch (HttpRequestException ex)
        {
            throw new AiProviderUnavailableException("Unable to reach OpenAI-compatible LLM provider.", ex);
        }

        using (httpResponse)
        {
            var responseBody = await httpResponse.Content.ReadAsStringAsync(ct);

            if (httpResponse.StatusCode == HttpStatusCode.TooManyRequests)
            {
                throw new AiQuotaExceededException("LLM provider quota or rate limit exceeded.");
            }

            if (!httpResponse.IsSuccessStatusCode)
            {
                throw new AiProviderUnavailableException(
                    $"OpenAI-compatible LLM provider returned HTTP {(int)httpResponse.StatusCode}.");
            }

            return ParseResponse(responseBody);
        }
    }

    private object BuildPayload(AiProviderRequest request)
    {
        var messages = new List<object>(request.Messages.Count + 1)
        {
            new { role = "system", content = request.SystemPrompt }
        };

        foreach (var msg in request.Messages)
        {
            if (msg.Role == AiProviderMessageRole.Tool)
            {
                messages.Add(new
                {
                    role = "tool",
                    tool_call_id = msg.ToolCallId ?? "call",
                    name = msg.ToolName ?? "tool",
                    content = msg.Content
                });
                continue;
            }

            if (msg.Role == AiProviderMessageRole.Assistant && msg.ToolCalls is { Count: > 0 })
            {
                messages.Add(new
                {
                    role = "assistant",
                    content = string.IsNullOrWhiteSpace(msg.Content) ? null : msg.Content,
                    tool_calls = msg.ToolCalls.Select(tc => new
                    {
                        id = tc.CallId,
                        type = "function",
                        function = new
                        {
                            name = tc.ToolName,
                            arguments = string.IsNullOrWhiteSpace(tc.ArgumentsJson) ? "{}" : tc.ArgumentsJson
                        }
                    }).ToArray()
                });
                continue;
            }

            messages.Add(new
            {
                role = msg.Role == AiProviderMessageRole.Assistant ? "assistant" : "user",
                content = msg.Content
            });
        }

        var payload = new Dictionary<string, object?>
        {
            ["model"] = string.IsNullOrWhiteSpace(_settings.Model) ? "qwen2.5:7b" : _settings.Model.Trim(),
            ["temperature"] = request.Temperature > 0 ? request.Temperature : _settings.Temperature,
            ["messages"] = messages
        };

        if (request.Tools.Count > 0)
        {
            payload["tools"] = request.Tools.Select(BuildToolDefinition).ToArray();
            payload["tool_choice"] = "auto";
        }

        return payload;
    }

    private static object BuildToolDefinition(AiToolDefinition tool)
    {
        var properties = new Dictionary<string, object>();
        var required = new List<string>();

        foreach (var param in tool.Parameters)
        {
            var schema = new Dictionary<string, object>
            {
                ["type"] = param.Type.ToLowerInvariant(),
                ["description"] = param.Description
            };

            if (param.EnumValues is { Count: > 0 } && !string.Equals(param.Type, "array", StringComparison.OrdinalIgnoreCase))
            {
                schema["enum"] = param.EnumValues;
            }

            if (string.Equals(param.Type, "array", StringComparison.OrdinalIgnoreCase))
            {
                var itemSchema = new Dictionary<string, object>
                {
                    ["type"] = (param.ItemType ?? "string").ToLowerInvariant()
                };
                if (param.EnumValues is { Count: > 0 })
                {
                    itemSchema["enum"] = param.EnumValues;
                }
                schema["items"] = itemSchema;
            }

            properties[param.Name] = schema;
            if (param.Required)
            {
                required.Add(param.Name);
            }
        }

        return new
        {
            type = "function",
            function = new
            {
                name = tool.Name,
                description = tool.Description,
                parameters = new
                {
                    type = "object",
                    properties,
                    required
                }
            }
        };
    }

    private static AiProviderResponse ParseResponse(string responseBody)
    {
        try
        {
            using var doc = JsonDocument.Parse(responseBody);
            if (!doc.RootElement.TryGetProperty("choices", out var choices) ||
                choices.ValueKind != JsonValueKind.Array ||
                choices.GetArrayLength() == 0)
            {
                return new AiProviderResponse(null, Array.Empty<AiToolCallRequest>());
            }

            if (!choices[0].TryGetProperty("message", out var message) ||
                message.ValueKind != JsonValueKind.Object)
            {
                return new AiProviderResponse(null, Array.Empty<AiToolCallRequest>());
            }
            var text = message.TryGetProperty("content", out var contentProp) && contentProp.ValueKind == JsonValueKind.String
                ? contentProp.GetString()
                : null;

            var toolCalls = new List<AiToolCallRequest>();
            if (message.TryGetProperty("tool_calls", out var callsProp) && callsProp.ValueKind == JsonValueKind.Array)
            {
                foreach (var call in callsProp.EnumerateArray())
                {
                    var callId = call.TryGetProperty("id", out var idProp) && idProp.ValueKind == JsonValueKind.String
                        ? idProp.GetString()!
                        : $"oai-{Guid.NewGuid():N}";

                    if (!call.TryGetProperty("function", out var fn) || fn.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    var name = fn.TryGetProperty("name", out var nameProp) ? nameProp.GetString() : null;
                    if (string.IsNullOrWhiteSpace(name))
                    {
                        continue;
                    }

                    string argsJson = "{}";
                    if (fn.TryGetProperty("arguments", out var argsProp))
                    {
                        argsJson = argsProp.ValueKind == JsonValueKind.String
                            ? argsProp.GetString() ?? "{}"
                            : argsProp.GetRawText();
                    }

                    toolCalls.Add(new AiToolCallRequest(callId, name, argsJson));
                }
            }

            return new AiProviderResponse(text, toolCalls);
        }
        catch (JsonException ex)
        {
            throw new AiProviderUnavailableException("OpenAI-compatible LLM provider returned malformed JSON.", ex);
        }
    }
}
