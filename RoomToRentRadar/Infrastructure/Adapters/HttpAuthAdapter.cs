using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Core.Models.Authentication;

namespace RoomToRentRadar.Infrastructure.Adapters;

/// <summary>
/// Outbound HTTP Adapter implementing IAuthenticationPort to communicate with backend auth endpoints.
/// </summary>
public class HttpAuthAdapter : IAuthenticationPort
{
    private readonly HttpClient _httpClient;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public HttpAuthAdapter(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public Task<AuthResult> RegisterAsync(RegisterUserRequest request, CancellationToken cancellationToken = default)
    {
        var payload = new
        {
            email = request.Email,
            password = request.Password,
            role = request.Role
        };

        return ExecuteAuthPostAsync(
            "api/v1/auth/register",
            payload,
            async response =>
            {
                var userResponse = await response.Content.ReadFromJsonAsync<BackendRegisterResponseDto>(JsonOptions, cancellationToken);
                if (userResponse is null ||
                    userResponse.UserId == Guid.Empty ||
                    string.IsNullOrWhiteSpace(userResponse.Email) ||
                    string.IsNullOrWhiteSpace(userResponse.Role))
                {
                    return AuthResult.Failed("Invalid registration response from authentication service.");
                }

                var user = new AuthUser(
                    userResponse.UserId,
                    userResponse.Email,
                    userResponse.Role,
                    "LOCAL",
                    true);

                return AuthResult.Success(string.Empty, string.Empty, user);
            },
            (statusCode, errorDetails) => (int)statusCode >= 500
                ? AuthResult.ServerFailure(errorDetails.Message)
                : AuthResult.Failed(errorDetails.Message),
            cancellationToken);
    }

    public Task<AuthResult> LoginWithEmailAsync(LoginWithEmailRequest request, CancellationToken cancellationToken = default)
    {
        var payload = new
        {
            email = request.Email,
            password = request.Password
        };

        return ExecuteAuthPostAsync(
            "api/v1/auth/login",
            payload,
            async response =>
            {
                var authDto = await response.Content.ReadFromJsonAsync<BackendAuthSessionDto>(JsonOptions, cancellationToken);
                return BuildSessionAuthResult(authDto, "LOCAL");
            },
            (statusCode, errorDetails) => (int)statusCode >= 500
                ? AuthResult.ServerFailure(errorDetails.Message)
                : AuthResult.Failed(errorDetails.Message, AuthFailureType.InvalidCredentials),
            cancellationToken);
    }

    public Task<AuthResult> LoginWithGoogleAsync(LoginWithGoogleRequest request, CancellationToken cancellationToken = default)
    {
        var payload = new
        {
            idToken = request.IdToken,
            role = request.Role
        };

        return ExecuteAuthPostAsync(
            "api/v1/auth/google",
            payload,
            async response =>
            {
                var authDto = await response.Content.ReadFromJsonAsync<BackendAuthSessionDto>(JsonOptions, cancellationToken);
                return BuildSessionAuthResult(authDto, "GOOGLE");
            },
            (statusCode, errorDetails) =>
            {
                if (statusCode == HttpStatusCode.BadRequest && errorDetails.HasRoleValidationError)
                {
                    return AuthResult.NeedRoleSelection(request.IdToken);
                }

                return (int)statusCode >= 500
                    ? AuthResult.ServerFailure(errorDetails.Message)
                    : AuthResult.Failed(errorDetails.Message, AuthFailureType.InvalidCredentials);
            },
            cancellationToken);
    }

    public Task<AuthResult> RefreshTokenAsync(string refreshToken, CancellationToken cancellationToken = default)
    {
        var payload = new { refreshToken };

        return ExecuteAuthPostAsync(
            "api/v1/auth/refresh",
            payload,
            async response =>
            {
                var authDto = await response.Content.ReadFromJsonAsync<BackendAuthSessionDto>(JsonOptions, cancellationToken);
                return BuildSessionAuthResult(authDto, "REFRESH");
            },
            (statusCode, errorDetails) =>
            {
                if ((int)statusCode >= 500)
                {
                    return AuthResult.ServerFailure(errorDetails.Message);
                }

                if (errorDetails.IsTokenExpiredOrRevoked)
                {
                    return AuthResult.InvalidToken(errorDetails.Message);
                }

                return statusCode switch
                {
                    HttpStatusCode.BadRequest => AuthResult.BadRequest(errorDetails.Message),
                    HttpStatusCode.Forbidden => AuthResult.Forbidden(errorDetails.Message),
                    HttpStatusCode.Unauthorized => AuthResult.Failed(errorDetails.Message, AuthFailureType.InvalidCredentials),
                    _ => AuthResult.Failed(errorDetails.Message, AuthFailureType.Unknown)
                };
            },
            cancellationToken);
    }

    public async Task<bool> LogoutAsync(string refreshToken, CancellationToken cancellationToken = default)
    {
        try
        {
            var payload = new { refreshToken };
            var response = await _httpClient.PostAsJsonAsync("api/v1/auth/logout", payload, cancellationToken);
            return response.IsSuccessStatusCode;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return false;
        }
    }

    private async Task<AuthResult> ExecuteAuthPostAsync(
        string endpoint,
        object payload,
        Func<HttpResponseMessage, Task<AuthResult>> onSuccess,
        Func<HttpStatusCode, AuthErrorDetails, AuthResult> onFailure,
        CancellationToken cancellationToken)
    {
        try
        {
            var response = await _httpClient.PostAsJsonAsync(endpoint, payload, cancellationToken);
            if (response.IsSuccessStatusCode)
            {
                return await onSuccess(response);
            }

            var errorDetails = await AuthErrorResponseParser.ParseAsync(response, cancellationToken);
            return onFailure(response.StatusCode, errorDetails);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return AuthResult.TimeoutFailure("Connection timed out. Please check that the backend server is running and reachable.");
        }
        catch (HttpRequestException ex)
        {
            return AuthResult.NetworkFailure($"Unable to connect to authentication server. Please ensure the backend API is running. ({ex.Message})");
        }
        catch (Exception ex)
        {
            return AuthResult.Failed(ex.Message, AuthFailureType.Unknown);
        }
    }

    private static AuthResult BuildSessionAuthResult(BackendAuthSessionDto? authDto, string provider)
    {
        if (authDto is null ||
            authDto.UserId == Guid.Empty ||
            string.IsNullOrWhiteSpace(authDto.Email) ||
            string.IsNullOrWhiteSpace(authDto.Role) ||
            string.IsNullOrWhiteSpace(authDto.AccessToken))
        {
            return AuthResult.Failed("Invalid authentication response from authentication service.");
        }

        var user = new AuthUser(
            authDto.UserId,
            authDto.Email,
            authDto.Role,
            provider,
            true);

        return AuthResult.Success(authDto.AccessToken, authDto.RefreshToken, user);
    }

    private sealed class BackendAuthSessionDto
    {
        public Guid UserId { get; set; }
        public string Email { get; set; } = string.Empty;
        public string Role { get; set; } = string.Empty;
        public string AccessToken { get; set; } = string.Empty;
        public string RefreshToken { get; set; } = string.Empty;
    }

    private sealed class BackendRegisterResponseDto
    {
        public Guid UserId { get; set; }
        public string Email { get; set; } = string.Empty;
        public string Role { get; set; } = string.Empty;
    }
}
