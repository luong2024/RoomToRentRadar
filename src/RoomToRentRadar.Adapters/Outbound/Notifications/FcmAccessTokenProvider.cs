using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace RoomToRentRadar.Adapters.Outbound.Notifications;

/// <summary>
/// Mints and caches short-lived Google OAuth2 Bearer tokens for FCM HTTP v1 using a Firebase Service Account JSON
/// (RS256 JWT assertion with .NET built-in RSA — zero extra NuGet dependencies).
/// Falls back to static FcmProjectId + FcmAccessToken when FcmServiceAccountJsonPath is not configured.
/// </summary>
public sealed class FcmAccessTokenProvider : IFcmAccessTokenProvider, IDisposable
{
    private const string DefaultTokenUri = "https://oauth2.googleapis.com/token";
    private const string FcmScope = "https://www.googleapis.com/auth/firebase.messaging";
    private static readonly TimeSpan RefreshLeadTime = TimeSpan.FromMinutes(5);

    private readonly HttpClient _httpClient;
    private readonly PushNotificationsOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<FcmAccessTokenProvider> _logger;
    private readonly SemaphoreSlim _tokenLock = new(1, 1);

    private ServiceAccountInfo? _loadedServiceAccount;
    private string? _cachedToken;
    private DateTimeOffset _cachedTokenExpiresAtUtc;

    public FcmAccessTokenProvider(
        HttpClient httpClient,
        IOptions<PushNotificationsOptions> options,
        ILogger<FcmAccessTokenProvider> logger,
        TimeProvider? timeProvider = null)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<FcmCredentials?> GetCredentialsAsync(CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_options.FcmServiceAccountJsonPath))
        {
            if (!string.IsNullOrWhiteSpace(_options.FcmProjectId) &&
                !string.IsNullOrWhiteSpace(_options.FcmAccessToken))
            {
                return new FcmCredentials(_options.FcmProjectId.Trim(), _options.FcmAccessToken.Trim());
            }

            return null;
        }

        var nowUtc = _timeProvider.GetUtcNow();
        if (_cachedToken is not null &&
            _loadedServiceAccount is not null &&
            nowUtc < _cachedTokenExpiresAtUtc.Subtract(RefreshLeadTime))
        {
            return new FcmCredentials(ResolveProjectId(_loadedServiceAccount), _cachedToken);
        }

        await _tokenLock.WaitAsync(cancellationToken);
        try
        {
            nowUtc = _timeProvider.GetUtcNow();
            if (_cachedToken is not null &&
                _loadedServiceAccount is not null &&
                nowUtc < _cachedTokenExpiresAtUtc.Subtract(RefreshLeadTime))
            {
                return new FcmCredentials(ResolveProjectId(_loadedServiceAccount), _cachedToken);
            }

            _loadedServiceAccount ??= await LoadServiceAccountAsync(_options.FcmServiceAccountJsonPath, cancellationToken);
            if (_loadedServiceAccount is null)
            {
                return null;
            }

            var assertion = CreateSignedJwtAssertion(_loadedServiceAccount, nowUtc);
            using var formContent = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "urn:ietf:params:oauth:grant-type:jwt-bearer",
                ["assertion"] = assertion
            });

            using var response = await _httpClient.PostAsync(_loadedServiceAccount.TokenUri, formContent, cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("Failed to obtain FCM OAuth2 access token. HTTP {StatusCode}.", (int)response.StatusCode);
                if ((int)response.StatusCode is 408 or 429 or >= 500)
                {
                    throw new HttpRequestException("FCM OAuth2 service is temporarily unavailable.", null, response.StatusCode);
                }
                return null;
            }

            using var doc = JsonDocument.Parse(body);
            if (!doc.RootElement.TryGetProperty("access_token", out var tokenProp) ||
                string.IsNullOrWhiteSpace(tokenProp.GetString()))
            {
                return null;
            }

            var expiresIn = doc.RootElement.TryGetProperty("expires_in", out var expProp) && expProp.TryGetInt32(out var secs)
                ? Math.Clamp(secs, 60, 7200)
                : 3600;

            _cachedToken = tokenProp.GetString()!;
            _cachedTokenExpiresAtUtc = nowUtc.AddSeconds(expiresIn);

            return new FcmCredentials(ResolveProjectId(_loadedServiceAccount), _cachedToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not HttpRequestException)
        {
            _logger.LogWarning(ex, "Unexpected error while minting FCM OAuth2 access token.");
            return null;
        }
        finally
        {
            _tokenLock.Release();
        }
    }

    private string ResolveProjectId(ServiceAccountInfo info) =>
        !string.IsNullOrWhiteSpace(_options.FcmProjectId) ? _options.FcmProjectId.Trim() : info.ProjectId;

    private async Task<ServiceAccountInfo?> LoadServiceAccountAsync(string path, CancellationToken cancellationToken)
    {
        var fullPath = Path.GetFullPath(path.Trim());
        if (!File.Exists(fullPath))
        {
            _logger.LogWarning("Configured FcmServiceAccountJsonPath does not exist: {Path}", fullPath);
            return null;
        }

        var json = await File.ReadAllTextAsync(fullPath, cancellationToken);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        var projectId = root.TryGetProperty("project_id", out var p) ? p.GetString() : null;
        var clientEmail = root.TryGetProperty("client_email", out var e) ? e.GetString() : null;
        var privateKey = root.TryGetProperty("private_key", out var k) ? k.GetString() : null;
        var tokenUri = root.TryGetProperty("token_uri", out var t) && !string.IsNullOrWhiteSpace(t.GetString())
            ? t.GetString()!
            : DefaultTokenUri;

        if (string.IsNullOrWhiteSpace(projectId) ||
            string.IsNullOrWhiteSpace(clientEmail) ||
            string.IsNullOrWhiteSpace(privateKey))
        {
            _logger.LogWarning("Firebase service account JSON is missing required fields (project_id, client_email, private_key).");
            return null;
        }

        return new ServiceAccountInfo(projectId.Trim(), clientEmail.Trim(), privateKey.Trim(), tokenUri.Trim());
    }

    internal static string CreateSignedJwtAssertion(ServiceAccountInfo account, DateTimeOffset nowUtc)
    {
        var headerJson = JsonSerializer.Serialize(new { alg = "RS256", typ = "JWT" });
        var iat = nowUtc.ToUnixTimeSeconds();
        var exp = nowUtc.AddMinutes(55).ToUnixTimeSeconds();
        var payloadJson = JsonSerializer.Serialize(new
        {
            iss = account.ClientEmail,
            scope = FcmScope,
            aud = account.TokenUri,
            iat,
            exp
        });

        var headerB64 = Base64UrlEncode(Encoding.UTF8.GetBytes(headerJson));
        var payloadB64 = Base64UrlEncode(Encoding.UTF8.GetBytes(payloadJson));
        var signingInput = $"{headerB64}.{payloadB64}";

        using var rsa = RSA.Create();
        rsa.ImportFromPem(account.PrivateKeyPem);
        var signature = rsa.SignData(Encoding.UTF8.GetBytes(signingInput), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return $"{signingInput}.{Base64UrlEncode(signature)}";
    }

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public void Dispose() => _tokenLock.Dispose();

    internal sealed record ServiceAccountInfo(
        string ProjectId,
        string ClientEmail,
        string PrivateKeyPem,
        string TokenUri);
}
