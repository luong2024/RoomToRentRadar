using System.Security.Cryptography;
using System.Text;

namespace RoomToRentRadar.Services.Auth.Core;

public sealed record GoogleOAuthRequestContext(
    Uri AuthorizationUri,
    Uri CallbackUri,
    string CodeVerifier,
    string State,
    string Nonce);

public static class GoogleOAuthPkceHelper
{
    public static string GenerateCodeVerifier()
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        return Base64UrlEncode(bytes);
    }

    public static string ComputeCodeChallengeS256(string codeVerifier)
    {
        if (string.IsNullOrWhiteSpace(codeVerifier))
        {
            throw new ArgumentException("PKCE code verifier is required.", nameof(codeVerifier));
        }

        var hash = SHA256.HashData(Encoding.ASCII.GetBytes(codeVerifier));
        return Base64UrlEncode(hash);
    }

    public static GoogleOAuthRequestContext BuildAuthorizationRequest(GoogleAuthOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!options.IsConfigured)
        {
            throw new InvalidOperationException("Google OAuth ClientId and RedirectUri must be configured.");
        }

        var verifier = GenerateCodeVerifier();
        var challenge = ComputeCodeChallengeS256(verifier);
        var state = Base64UrlEncode(RandomNumberGenerator.GetBytes(24));
        var nonce = Base64UrlEncode(RandomNumberGenerator.GetBytes(24));

        // All-user Google Sign-In (T13.6 / BR-AUTH-04a): intentionally omit hd= so every Google account can sign in.
        var query = string.Join("&", new[]
        {
            $"client_id={Uri.EscapeDataString(options.ClientId.Trim())}",
            $"redirect_uri={Uri.EscapeDataString(options.RedirectUri.Trim())}",
            "response_type=code",
            $"scope={Uri.EscapeDataString(GoogleAuthOptions.DefaultScopes)}",
            $"code_challenge={Uri.EscapeDataString(challenge)}",
            "code_challenge_method=S256",
            $"state={Uri.EscapeDataString(state)}",
            $"nonce={Uri.EscapeDataString(nonce)}",
            "prompt=select_account"
        });

        var authUri = new Uri($"{GoogleAuthOptions.AuthorizationEndpoint}?{query}");
        var callbackUri = new Uri(options.RedirectUri.Trim());

        return new GoogleOAuthRequestContext(
            AuthorizationUri: authUri,
            CallbackUri: callbackUri,
            CodeVerifier: verifier,
            State: state,
            Nonce: nonce);
    }

    public static string ValidateCallbackAndExtractCode(
        IReadOnlyDictionary<string, string> callbackProperties,
        string expectedState)
    {
        ArgumentNullException.ThrowIfNull(callbackProperties);
        if (string.IsNullOrWhiteSpace(expectedState))
        {
            throw new ArgumentException("Expected OAuth state is required.", nameof(expectedState));
        }

        if (callbackProperties.TryGetValue("error", out var error) && !string.IsNullOrWhiteSpace(error))
        {
            throw new InvalidOperationException($"Google OAuth returned error '{error}'.");
        }

        if (!callbackProperties.TryGetValue("state", out var returnedState) ||
            !CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(returnedState ?? string.Empty),
                Encoding.UTF8.GetBytes(expectedState)))
        {
            throw new InvalidOperationException("Google OAuth callback state mismatch.");
        }

        if (!callbackProperties.TryGetValue("code", out var code) || string.IsNullOrWhiteSpace(code))
        {
            throw new InvalidOperationException("Google OAuth callback did not contain an authorization code.");
        }

        return code;
    }

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
}
