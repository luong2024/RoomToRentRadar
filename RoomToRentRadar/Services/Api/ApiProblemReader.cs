using System.Net;
using System.Text.Json;

namespace RoomToRentRadar.Services.Api;

internal sealed record ApiProblem(
    HttpStatusCode StatusCode,
    string Message,
    string? Code = null,
    int? AttemptsRemaining = null,
    IReadOnlyDictionary<string, string[]>? Errors = null);

internal static class ApiProblemReader
{
    public static async Task<ApiProblem> ReadAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken,
        string? fallbackMessage = null)
    {
        string? title = null;
        string? detail = null;
        string? code = null;
        int? attemptsRemaining = null;
        Dictionary<string, string[]>? errors = null;

        try
        {
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            var root = document.RootElement;
            if (root.ValueKind == JsonValueKind.Object)
            {
                title = ReadString(root, "title");
                detail = ReadString(root, "detail");
                code = ReadString(root, "code");

                if (root.TryGetProperty("attempts_remaining", out var attempts)
                    && attempts.ValueKind == JsonValueKind.Number
                    && attempts.TryGetInt32(out var value))
                {
                    attemptsRemaining = value;
                }

                if (root.TryGetProperty("errors", out var fields) && fields.ValueKind == JsonValueKind.Object)
                {
                    errors = ReadErrors(fields);
                }
            }
        }
        catch (JsonException)
        {
        }

        return new ApiProblem(
            response.StatusCode,
            detail ?? title ?? fallbackMessage ?? $"The API returned status {(int)response.StatusCode}.",
            code,
            attemptsRemaining,
            errors);
    }

    private static Dictionary<string, string[]> ReadErrors(JsonElement fields)
    {
        var errors = new Dictionary<string, string[]>();
        foreach (var field in fields.EnumerateObject())
        {
            if (field.Value.ValueKind == JsonValueKind.Array)
            {
                errors[field.Name] = field.Value.EnumerateArray()
                    .Where(item => item.ValueKind == JsonValueKind.String)
                    .Select(item => item.GetString()!)
                    .ToArray();
            }
        }

        return errors;
    }

    private static string? ReadString(JsonElement element, string propertyName)
        => element.TryGetProperty(propertyName, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}
