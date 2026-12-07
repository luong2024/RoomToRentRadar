using Microsoft.IdentityModel.Tokens;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Infrastructure.Adapters.Security;

/// <summary>
/// Fetches and caches Google's OIDC JWKS signing keys with rate-guarded forced refresh on key rotation.
/// </summary>
public sealed class GoogleJwksKeyProvider : IGoogleJwksProvider
{
    private static readonly TimeSpan MinForcedRefreshInterval = TimeSpan.FromSeconds(30);

    private readonly HttpClient _httpClient;
    private readonly GoogleAuthSettings _settings;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private IReadOnlyCollection<SecurityKey>? _cachedKeys;
    private DateTimeOffset _cachedAtUtc = DateTimeOffset.MinValue;
    private DateTimeOffset _lastRefreshAttemptUtc = DateTimeOffset.MinValue;

    public GoogleJwksKeyProvider(HttpClient httpClient, GoogleAuthSettings settings)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
    }

    public async Task<IReadOnlyCollection<SecurityKey>> GetSigningKeysAsync(
        bool forceRefresh = false,
        CancellationToken ct = default)
    {
        var cacheLifetime = TimeSpan.FromMinutes(
            _settings.JwksCacheMinutes > 0 ? _settings.JwksCacheMinutes : GoogleAuthSettings.DefaultJwksCacheMinutes);
        var now = DateTimeOffset.UtcNow;

        if (!forceRefresh && _cachedKeys is not null && (now - _cachedAtUtc) < cacheLifetime)
        {
            return _cachedKeys;
        }

        await _gate.WaitAsync(ct);
        try
        {
            now = DateTimeOffset.UtcNow;
            if (!forceRefresh && _cachedKeys is not null && (now - _cachedAtUtc) < cacheLifetime)
            {
                return _cachedKeys;
            }

            if (forceRefresh && _cachedKeys is not null && (now - _lastRefreshAttemptUtc) < MinForcedRefreshInterval)
            {
                return _cachedKeys;
            }

            _lastRefreshAttemptUtc = now;

            var jwksUri = string.IsNullOrWhiteSpace(_settings.JwksUri)
                ? GoogleAuthSettings.DefaultJwksUri
                : _settings.JwksUri.Trim();

            using var response = await _httpClient.GetAsync(jwksUri, ct);
            if (!response.IsSuccessStatusCode)
            {
                throw new InvalidTokenException($"Unable to retrieve Google JWKS signing keys (HTTP {(int)response.StatusCode}).");
            }

            var json = await response.Content.ReadAsStringAsync(ct);
            var jwks = new JsonWebKeySet(json);
            var keys = jwks.GetSigningKeys().ToArray();
            if (keys.Length == 0)
            {
                throw new InvalidTokenException("Google JWKS response contained no usable signing keys.");
            }

            _cachedKeys = keys;
            _cachedAtUtc = DateTimeOffset.UtcNow;
            return _cachedKeys;
        }
        catch (InvalidTokenException)
        {
            throw;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new InvalidTokenException($"Failed to load Google JWKS signing keys: {ex.Message}");
        }
        finally
        {
            _gate.Release();
        }
    }
}
