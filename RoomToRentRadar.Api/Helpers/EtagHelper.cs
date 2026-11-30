using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Api.Helpers;

/// <summary>
/// Shared helper for both ETag modes defined in ADR-012 §5–6:
/// 1) Strong concurrency ETags (<c>"&lt;version&gt;"</c> + <c>If-Match</c>) for mutable resources.
/// 2) Weak cache ETags (<c>W/"&lt;hash&gt;"</c> + <c>If-None-Match</c>) for caller-specific public reads.
/// </summary>
public static class EtagHelper
{
    private const string IfMatchHeaderName = "If-Match";
    private const string IfNoneMatchHeaderName = "If-None-Match";
    private const string WeakPrefix = "W/";

    // Matches Program.cs MVC JSON options (camelCase + string enums) per ADR-012.
    private static readonly JsonSerializerOptions DefaultJsonOptions = CreateDefaultJsonOptions();

    public static string FormatStrongEtag(long version)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(version, 1);
        return $"\"{version}\"";
    }

    public static void SetConcurrencyEtag(HttpResponse response, long version)
    {
        ArgumentNullException.ThrowIfNull(response);
        response.Headers.ETag = FormatStrongEtag(version);
    }

    public static string GetRequiredIfMatch(HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!request.Headers.TryGetValue(IfMatchHeaderName, out var values) || values.Count == 0)
        {
            throw new IfMatchRequiredException();
        }

        var raw = values.ToString();
        if (string.IsNullOrWhiteSpace(raw))
        {
            throw new IfMatchRequiredException();
        }

        return raw;
    }

    public static long ParseIfMatchVersion(string? ifMatch)
    {
        if (string.IsNullOrWhiteSpace(ifMatch))
        {
            throw new IfMatchRequiredException();
        }

        var value = ifMatch.Trim();
        if (value.StartsWith(WeakPrefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new EtagMismatchException("Weak ETags cannot be used with If-Match concurrency checks.");
        }

        if (value.Length >= 2 && value[0] == '"' && value[^1] == '"')
        {
            value = value[1..^1];
        }

        if (!long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var version) || version < 1)
        {
            throw new EtagMismatchException();
        }

        return version;
    }

    public static long EnsureIfMatchMatches(HttpRequest request, long currentVersion)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(currentVersion, 1);

        var rawIfMatch = GetRequiredIfMatch(request);
        var expectedVersion = ParseIfMatchVersion(rawIfMatch);

        if (expectedVersion != currentVersion)
        {
            throw new EtagMismatchException(
                $"If-Match '\"{expectedVersion}\"' does not match the current version {currentVersion}.");
        }

        return expectedVersion;
    }

    public static string ComputeWeakEtag<T>(T payload, JsonSerializerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(payload);

        var jsonBytes = JsonSerializer.SerializeToUtf8Bytes(payload, options ?? DefaultJsonOptions);
        var hash = Convert.ToHexString(SHA256.HashData(jsonBytes)).ToLowerInvariant();
        return $"{WeakPrefix}\"{hash}\"";
    }

    public static bool MatchesIfNoneMatch(HttpRequest request, string currentEtag)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(currentEtag);

        if (!TryUnquoteTag(currentEtag, out var currentToken))
        {
            throw new ArgumentException("ETag must be a non-empty quoted entity-tag.", nameof(currentEtag));
        }

        if (!request.Headers.TryGetValue(IfNoneMatchHeaderName, out var headerValues))
        {
            return false;
        }

        var rawHeader = headerValues.ToString();
        if (string.IsNullOrWhiteSpace(rawHeader))
        {
            return false;
        }

        var trimmed = rawHeader.Trim();
        if (trimmed == "*")
        {
            return true;
        }

        var tags = trimmed.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        foreach (var tag in tags)
        {
            if (TryUnquoteTag(tag, out var candidateToken) &&
                string.Equals(candidateToken, currentToken, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public static bool TryRespondWithCacheEtag<T>(
        HttpContext httpContext,
        T payload,
        bool varyByAuthorization = true,
        JsonSerializerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(httpContext);

        var etag = ComputeWeakEtag(payload, options);
        httpContext.Response.Headers.CacheControl = "private, no-cache";
        if (varyByAuthorization)
        {
            AppendVaryHeader(httpContext.Response.Headers, "Authorization");
        }

        httpContext.Response.Headers.ETag = etag;

        if (MatchesIfNoneMatch(httpContext.Request, etag))
        {
            httpContext.Response.StatusCode = StatusCodes.Status304NotModified;
            return true;
        }

        return false;
    }

    private static JsonSerializerOptions CreateDefaultJsonOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }

    private static void AppendVaryHeader(IHeaderDictionary headers, string value)
    {
        var existing = headers.Vary
            .SelectMany(v => (v ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Any(token => string.Equals(token, value, StringComparison.OrdinalIgnoreCase));

        if (!existing)
        {
            headers.Append("Vary", value);
        }
    }

    private static bool TryUnquoteTag(string tag, out string unquoted)
    {
        unquoted = string.Empty;
        if (string.IsNullOrWhiteSpace(tag))
        {
            return false;
        }

        var value = tag.Trim();
        if (value.StartsWith(WeakPrefix, StringComparison.OrdinalIgnoreCase))
        {
            value = value[WeakPrefix.Length..];
        }

        if (value.Length < 3 || value[0] != '"' || value[^1] != '"')
        {
            return false;
        }

        var inner = value[1..^1];
        if (string.IsNullOrWhiteSpace(inner))
        {
            return false;
        }

        unquoted = inner;
        return true;
    }
}
