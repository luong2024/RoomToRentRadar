using System.Net;
using System.Text;
using System.Text.Json;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Outbound.ExternalServices;

namespace RoomToRentRadar.Infrastructure.Adapters.Ai;

public sealed class GeminiAiAssistantProviderAdapter : IAiAssistantProviderPort
{
    private readonly HttpClient _httpClient;
    private readonly AiAssistantSettings _settings;

    public GeminiAiAssistantProviderAdapter(HttpClient httpClient, AiAssistantSettings settings)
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

        if (string.IsNullOrWhiteSpace(_settings.ApiKey))
        {
            throw new AiProviderUnavailableException("Gemini API key is not configured.");
        }

        var baseUrl = _settings.BaseUrl.TrimEnd('/');
        var model = string.IsNullOrWhiteSpace(_settings.Model) ? "gemini-2.5-flash" : _settings.Model.Trim();
        var endpoint = $"{baseUrl}/models/{Uri.EscapeDataString(model)}:generateContent";

        var payload = BuildPayload(request);
        var jsonBody = JsonSerializer.Serialize(payload);

        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(jsonBody, Encoding.UTF8, "application/json")
        };
        httpRequest.Headers.Add("x-goog-api-key", _settings.ApiKey.Trim());

        HttpResponseMessage httpResponse;
        try
        {
            httpResponse = await _httpClient.SendAsync(httpRequest, ct);
        }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new AiProviderUnavailableException("Gemini API request timed out.", ex);
        }
        catch (HttpRequestException ex)
        {
            throw new AiProviderUnavailableException("Unable to reach Gemini API.", ex);
        }

        using (httpResponse)
        {
            var responseBody = await httpResponse.Content.ReadAsStringAsync(ct);

            if (httpResponse.StatusCode == HttpStatusCode.TooManyRequests)
            {
                throw new AiQuotaExceededException("Gemini API quota or rate limit exceeded.");
            }

            if (!httpResponse.IsSuccessStatusCode)
            {
                throw new AiProviderUnavailableException(
                    $"Gemini API returned HTTP {(int)httpResponse.StatusCode}.");
            }

            return ParseResponse(responseBody);
        }
    }

    private object BuildPayload(AiProviderRequest request)
    {
        var contents = new List<object>(request.Messages.Count);
        var pendingToolResponseParts = new List<object>();

        void FlushToolResponses()
        {
            if (pendingToolResponseParts.Count == 0)
            {
                return;
            }

            contents.Add(new
            {
                role = "user",
                parts = pendingToolResponseParts.ToArray()
            });
            pendingToolResponseParts.Clear();
        }

        foreach (var msg in request.Messages)
        {
            if (msg.Role == AiProviderMessageRole.Tool)
            {
                pendingToolResponseParts.Add(new
                {
                    functionResponse = new
                    {
                        name = msg.ToolName ?? "tool",
                        response = TryParseJsonObject(msg.Content)
                    }
                });
                continue;
            }

            FlushToolResponses();

            if (msg.Role == AiProviderMessageRole.Assistant && msg.ToolCalls is { Count: > 0 })
            {
                var modelParts = new List<object>();
                if (!string.IsNullOrWhiteSpace(msg.Content))
                {
                    modelParts.Add(new { text = msg.Content });
                }

                foreach (var toolCall in msg.ToolCalls)
                {
                    modelParts.Add(new
                    {
                        functionCall = new
                        {
                            name = toolCall.ToolName,
                            args = TryParseJsonObject(toolCall.ArgumentsJson)
                        }
                    });
                }

                contents.Add(new
                {
                    role = "model",
                    parts = modelParts.ToArray()
                });
                continue;
            }

            contents.Add(new
            {
                role = msg.Role == AiProviderMessageRole.Assistant ? "model" : "user",
                parts = new object[] { new { text = msg.Content } }
            });
        }

        FlushToolResponses();

        var payload = new Dictionary<string, object?>
        {
            ["system_instruction"] = new
            {
                parts = new object[] { new { text = request.SystemPrompt } }
            },
            ["contents"] = contents,
            ["generationConfig"] = new
            {
                temperature = request.Temperature > 0 ? request.Temperature : _settings.Temperature
            }
        };

        if (request.Tools.Count > 0)
        {
            payload["tools"] = new object[]
            {
                new
                {
                    function_declarations = request.Tools.Select(BuildFunctionDeclaration).ToArray()
                }
            };
        }

        return payload;
    }

    private static object BuildFunctionDeclaration(AiToolDefinition tool)
    {
        var properties = new Dictionary<string, object>();
        var required = new List<string>();

        foreach (var param in tool.Parameters)
        {
            var schema = new Dictionary<string, object>
            {
                ["type"] = MapGeminiType(param.Type),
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
                    ["type"] = MapGeminiType(param.ItemType ?? "string")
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

        var parametersSchema = new Dictionary<string, object>
        {
            ["type"] = "OBJECT",
            ["properties"] = properties
        };
        if (required.Count > 0)
        {
            parametersSchema["required"] = required;
        }

        return new
        {
            name = tool.Name,
            description = tool.Description,
            parameters = parametersSchema
        };
    }

    private static string MapGeminiType(string type) => type.ToLowerInvariant() switch
    {
        "integer" => "INTEGER",
        "number" => "NUMBER",
        "boolean" => "BOOLEAN",
        "array" => "ARRAY",
        "object" => "OBJECT",
        _ => "STRING"
    };

    private static object TryParseJsonObject(string content)
    {
        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(content) ? "{}" : content);
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                return doc.RootElement.Clone();
            }

            return new { content };
        }
        catch (JsonException)
        {
            return new { content };
        }
    }

    private static AiProviderResponse ParseResponse(string responseBody)
    {
        try
        {
            using var doc = JsonDocument.Parse(responseBody);
            if (!doc.RootElement.TryGetProperty("candidates", out var candidates) ||
                candidates.ValueKind != JsonValueKind.Array ||
                candidates.GetArrayLength() == 0)
            {
                return new AiProviderResponse(null, Array.Empty<AiToolCallRequest>());
            }

            var candidate = candidates[0];
            if (!candidate.TryGetProperty("content", out var content) ||
                !content.TryGetProperty("parts", out var parts) ||
                parts.ValueKind != JsonValueKind.Array)
            {
                return new AiProviderResponse(null, Array.Empty<AiToolCallRequest>());
            }

            var textParts = new List<string>();
            var toolCalls = new List<AiToolCallRequest>();

            foreach (var part in parts.EnumerateArray())
            {
                if (part.TryGetProperty("text", out var textProp) && textProp.ValueKind == JsonValueKind.String)
                {
                    var t = textProp.GetString();
                    if (!string.IsNullOrWhiteSpace(t))
                    {
                        textParts.Add(t);
                    }
                }

                if (part.TryGetProperty("functionCall", out var fnCall) && fnCall.ValueKind == JsonValueKind.Object)
                {
                    var name = fnCall.TryGetProperty("name", out var nameProp) ? nameProp.GetString() : null;
                    if (string.IsNullOrWhiteSpace(name))
                    {
                        continue;
                    }

                    var argsJson = fnCall.TryGetProperty("args", out var argsProp)
                        ? argsProp.GetRawText()
                        : "{}";

                    toolCalls.Add(new AiToolCallRequest(
                        CallId: $"gemini-{Guid.NewGuid():N}",
                        ToolName: name,
                        ArgumentsJson: argsJson));
                }
            }

            var combinedText = textParts.Count > 0 ? string.Join("\n", textParts) : null;
            return new AiProviderResponse(combinedText, toolCalls);
        }
        catch (JsonException ex)
        {
            throw new AiProviderUnavailableException("Gemini API returned malformed JSON.", ex);
        }
    }
}
