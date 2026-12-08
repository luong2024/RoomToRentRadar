using System.Text.Json;
using Microsoft.Maui.Authentication;
using RoomToRentRadar.Services.Auth.Core;

namespace RoomToRentRadar.DeviceAdapters;

/// <summary>
/// .NET MAUI Google OAuth 2.0 + PKCE (S256) client using system browser (<see cref="WebAuthenticator"/>).
/// Obtains a signed Google OIDC <c>id_token</c> without holding any <c>client_secret</c> on device (ADR-005).
/// </summary>
public sealed class MauiGoogleAuthClient : IGoogleAuthClient
{
    private readonly GoogleAuthOptions _options;
    private readonly HttpClient _httpClient;

    public MauiGoogleAuthClient(GoogleAuthOptions options, HttpClient? httpClient = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _httpClient = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
    }

    public bool IsConfigured => _options.IsConfigured;

    public async Task<GoogleAuthClientResult> SignInAsync(CancellationToken ct = default)
    {
        if (!_options.IsConfigured)
        {
            return GoogleAuthClientResult.NotConfigured();
        }

        try
        {
            var requestContext = GoogleOAuthPkceHelper.BuildAuthorizationRequest(_options);

            var authResult = await WebAuthenticator.Default.AuthenticateAsync(
                new WebAuthenticatorOptions
                {
                    Url = requestContext.AuthorizationUri,
                    CallbackUrl = requestContext.CallbackUri,
                    PrefersEphemeralWebBrowserSession = false
                });

            var code = GoogleOAuthPkceHelper.ValidateCallbackAndExtractCode(
                authResult.Properties,
                requestContext.State);

            var idToken = await ExchangeCodeForIdTokenAsync(code, requestContext, ct);
            return string.IsNullOrWhiteSpace(idToken)
                ? GoogleAuthClientResult.Failed("GOOGLE_MISSING_ID_TOKEN")
                : GoogleAuthClientResult.Succeeded(idToken);
        }
        catch (TaskCanceledException)
        {
            return GoogleAuthClientResult.Cancelled();
        }
        catch (OperationCanceledException)
        {
            return GoogleAuthClientResult.Cancelled();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[MauiGoogleAuthClient] OAuth sign-in failed: {ex.GetType().Name}: {ex.Message}");
            System.Diagnostics.Trace.TraceWarning("Google OAuth sign-in failed: {0} - {1}", ex.GetType().Name, ex.Message);
            return GoogleAuthClientResult.Failed("GOOGLE_OAUTH_FAILED");
        }
    }

    private async Task<string?> ExchangeCodeForIdTokenAsync(
        string authorizationCode,
        GoogleOAuthRequestContext requestContext,
        CancellationToken ct)
    {
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["code"] = authorizationCode,
            ["client_id"] = _options.ClientId.Trim(),
            ["redirect_uri"] = _options.RedirectUri.Trim(),
            ["grant_type"] = "authorization_code",
            ["code_verifier"] = requestContext.CodeVerifier
        });

        using var response = await _httpClient.PostAsync(GoogleAuthOptions.TokenEndpoint, form, ct);
        if (!response.IsSuccessStatusCode)
        {
            var errBody = await response.Content.ReadAsStringAsync(ct);
            System.Diagnostics.Debug.WriteLine($"[MauiGoogleAuthClient] Token exchange failed HTTP {(int)response.StatusCode}: {errBody}");
            System.Diagnostics.Trace.TraceWarning("Google token exchange failed HTTP {0}", (int)response.StatusCode);
            return null;
        }

        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        return doc.RootElement.TryGetProperty("id_token", out var idTokenProp) &&
               idTokenProp.ValueKind == JsonValueKind.String
            ? idTokenProp.GetString()
            : null;
    }
}
