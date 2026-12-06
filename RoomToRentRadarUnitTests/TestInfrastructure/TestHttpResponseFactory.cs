using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace RoomToRentRadarUnitTests.TestInfrastructure;

/// <summary>
/// Factory for deterministic <see cref="HttpResponseMessage"/> payloads (JSON and ADR-012 ProblemDetails)
/// for HTTP client/gateway unit tests.
/// </summary>
public static class TestHttpResponseFactory
{
    public const string ProblemJsonMediaType = "application/problem+json";

    public static HttpResponseMessage OkJson<T>(T payload, JsonSerializerOptions? options = null) =>
        Json(HttpStatusCode.OK, payload, options);

    public static HttpResponseMessage Json<T>(
        HttpStatusCode statusCode,
        T payload,
        JsonSerializerOptions? options = null)
    {
        var json = JsonSerializer.Serialize(payload, options ?? TestJsonOptions.Default);
        return new HttpResponseMessage(statusCode)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
    }

    public static HttpResponseMessage ProblemJson(
        HttpStatusCode statusCode,
        string errorCode,
        string title,
        string? detail = null,
        string? type = null,
        IReadOnlyDictionary<string, string[]>? errors = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(errorCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);

        var body = new Dictionary<string, object?>
        {
            ["type"] = string.IsNullOrWhiteSpace(type) ? "about:blank" : type,
            ["title"] = title,
            ["status"] = (int)statusCode,
            ["errorCode"] = errorCode
        };

        if (!string.IsNullOrWhiteSpace(detail))
        {
            body["detail"] = detail;
        }

        if (errors is not null)
        {
            body["errors"] = errors;
        }

        var json = JsonSerializer.Serialize(body, TestJsonOptions.Default);
        var content = new StringContent(json, Encoding.UTF8);
        content.Headers.ContentType = new MediaTypeHeaderValue(ProblemJsonMediaType)
        {
            CharSet = Encoding.UTF8.WebName
        };

        return new HttpResponseMessage(statusCode)
        {
            Content = content
        };
    }

    public static HttpResponseMessage Empty(HttpStatusCode statusCode) =>
        new(statusCode);
}
