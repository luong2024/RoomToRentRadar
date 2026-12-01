using System.Text.Json;

namespace RoomToRentRadar.Infrastructure.Adapters;

internal sealed record AuthErrorDetails(
    string Message,
    bool HasRoleValidationError,
    string? ErrorCode,
    bool IsTokenExpiredOrRevoked);

/// <summary>
/// Parses RFC 7807 ProblemDetails and OAuth-style JSON error payloads returned by authentication endpoints.
/// </summary>
internal static class AuthErrorResponseParser
{
    private static readonly string[] TokenErrorKeywords =
    [
        "invalid_grant",
        "invalid_token",
        "invalid refresh token",
        "refresh token expired",
        "refresh token has expired",
        "refresh token revoked",
        "refresh token has been revoked",
        "the refresh token is invalid",
        "the refresh token has already been rotated or revoked",
        "token has expired",
        "token expired",
        "token has been revoked",
        "token revoked"
    ];

    public static async Task<AuthErrorDetails> ParseAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        var fallbackMessage = $"Authentication request failed with status code {(int)response.StatusCode}.";

        try
        {
            var content = await response.Content.ReadAsStringAsync(cancellationToken);
            if (string.IsNullOrWhiteSpace(content))
            {
                return new AuthErrorDetails(fallbackMessage, false, null, false);
            }

            using var doc = JsonDocument.Parse(content);
            var root = doc.RootElement;

            var hasRoleError = root.TryGetProperty("errors", out var errorsProp) &&
                               errorsProp.ValueKind == JsonValueKind.Object &&
                               errorsProp.EnumerateObject().Any(p =>
                                   string.Equals(p.Name, "role", StringComparison.OrdinalIgnoreCase));

            var errorCode = ReadOptionalString(root, "error")
                ?? ReadOptionalString(root, "code")
                ?? ReadOptionalString(root, "errorCode");

            var detail = ReadOptionalString(root, "detail");
            var title = ReadOptionalString(root, "title");
            var message = ReadOptionalString(root, "message");
            var errorDescription = ReadOptionalString(root, "error_description");

            var chosenMessage = detail ?? title ?? message ?? errorDescription ?? content;
            var isTokenExpiredOrRevoked = DetermineIfTokenExpiredOrRevoked(
                errorCode,
                title,
                detail,
                message,
                errorDescription,
                content);

            return new AuthErrorDetails(chosenMessage, hasRoleError, errorCode, isTokenExpiredOrRevoked);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return new AuthErrorDetails(fallbackMessage, false, null, false);
        }
    }

    private static string? ReadOptionalString(JsonElement root, string propertyName)
    {
        if (root.TryGetProperty(propertyName, out var prop) &&
            prop.ValueKind == JsonValueKind.String &&
            !string.IsNullOrWhiteSpace(prop.GetString()))
        {
            return prop.GetString();
        }

        return null;
    }

    private static bool DetermineIfTokenExpiredOrRevoked(params string?[] candidates)
    {
        foreach (var text in candidates)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                continue;
            }

            foreach (var keyword in TokenErrorKeywords)
            {
                if (text.Contains(keyword, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return false;
    }
}
