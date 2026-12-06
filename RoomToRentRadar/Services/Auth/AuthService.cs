using System.Net;
using System.Text.Json;
using RoomToRentRadar.Models;
using RoomToRentRadar.Services.Api;
using RoomToRentRadar.Services.Chat;
using RoomToRentRadar.Shared.Auth;

namespace RoomToRentRadar.Services.Auth;

public sealed class AuthService(
    IAuthApiClient apiClient,
    ITokenStore tokenStore,
    IChatRealtimeClient? chatRealtimeClient = null)
{
    public AppUserRole? CurrentRole { get; private set; }

    public string? CurrentDisplayName { get; private set; }

    public bool IsSignedIn => CurrentRole is not null;

    public event EventHandler? SessionChanged;

    public async Task SignInAsync(
        string email,
        string password,
        CancellationToken cancellationToken = default)
    {
        var response = await apiClient.LoginAsync(new LoginRequest(email, password), cancellationToken);
        if (response is null)
        {
            throw new ApiException(
                HttpStatusCode.Unauthorized,
                "The email or password is incorrect.",
                "invalid_credentials");
        }

        await ApplySessionAsync(response, cancellationToken);
    }

    public Task<RegisterChallengeResponse> BeginRegistrationAsync(
        RegisterRequest request,
        CancellationToken cancellationToken = default)
        => apiClient.BeginRegistrationAsync(request, cancellationToken);

    public async Task VerifyRegistrationAsync(
        Guid challengeId,
        string code,
        CancellationToken cancellationToken = default)
    {
        var response = await apiClient.VerifyRegistrationAsync(
            new VerifyRegistrationRequest(challengeId, code),
            cancellationToken);

        await ApplySessionAsync(response, cancellationToken);
    }

    public async Task<bool> EnsureSignedInAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            if (await tokenStore.GetAccessTokenAsync(cancellationToken) is not null)
            {
                // Sessions stored before roles existed belong to the old user role,
                // which is now the student role.
                CurrentRole ??= await tokenStore.GetRoleAsync(cancellationToken) ?? AppUserRole.Student;
                SessionChanged?.Invoke(this, EventArgs.Empty);
                return true;
            }

            var response = await apiClient.DemoLoginAsync(cancellationToken);
            if (response is null)
            {
                return false;
            }

            await ApplySessionAsync(response, cancellationToken);
            return true;
        }
        catch (Exception)
        {
            // Automatic sign-in is best effort; the app must still start when the API is unreachable.
            return false;
        }
    }

    public async Task<AppUserRole?> GetCurrentRoleAsync(CancellationToken cancellationToken = default)
    {
        if (CurrentRole is { } role)
        {
            return role;
        }

        if (!await IsSignedInAsync(cancellationToken))
        {
            return null;
        }

        // Sessions stored before roles existed belong to the old user role,
        // which is now the student role.
        CurrentRole = await tokenStore.GetRoleAsync(cancellationToken) ?? AppUserRole.Student;
        return CurrentRole;
    }

    public async Task SignOutAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await apiClient.LogoutAsync(cancellationToken);
        }
        catch (Exception)
        {
            // A local sign-out must succeed even when the API cannot be reached.
        }
        finally
        {
            await DisconnectRealtimeBestEffortAsync();
            await tokenStore.ClearAsync(cancellationToken);
            CurrentRole = null;
            CurrentDisplayName = null;
            SessionChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void UpdateCurrentDisplayName(string? displayName)
    {
        var normalized = string.IsNullOrWhiteSpace(displayName) ? null : displayName.Trim();
        if (normalized == CurrentDisplayName)
        {
            return;
        }

        CurrentDisplayName = normalized;
        SessionChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task<bool> IsSignedInAsync(CancellationToken cancellationToken = default)
        => await tokenStore.GetAccessTokenAsync(cancellationToken) is not null;

    public async Task<Guid?> GetCurrentUserIdAsync(CancellationToken cancellationToken = default)
    {
        var accessToken = await tokenStore.GetAccessTokenAsync(cancellationToken);
        return TryReadSubject(accessToken);
    }

    private static Guid? TryReadSubject(string? accessToken)
    {
        // The payload only gates claim-related UI; the API authorizes every action.
        if (string.IsNullOrWhiteSpace(accessToken))
        {
            return null;
        }

        var parts = accessToken.Split('.');
        if (parts.Length != 3)
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(DecodeBase64Url(parts[1]));
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("sub", out var subject)
                && Guid.TryParse(subject.GetString(), out var userId)
                ? userId
                : null;
        }
        catch (FormatException)
        {
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static byte[] DecodeBase64Url(string value)
    {
        var base64 = value.Replace('-', '+').Replace('_', '/');
        base64 = base64.PadRight(base64.Length + ((4 - (base64.Length % 4)) % 4), '=');
        return Convert.FromBase64String(base64);
    }

    private async Task ApplySessionAsync(LoginResponse response, CancellationToken cancellationToken)
    {
        await DisconnectRealtimeBestEffortAsync();
        var role = AppUserRoleWire.TryParse(response.Role) ?? AppUserRole.Student;
        await tokenStore.SaveAsync(response.AccessToken, response.ExpiresAt, role, cancellationToken);
        CurrentRole = role;
        CurrentDisplayName = string.IsNullOrWhiteSpace(response.DisplayName)
            ? null
            : response.DisplayName.Trim();
        SessionChanged?.Invoke(this, EventArgs.Empty);
    }

    private async Task DisconnectRealtimeBestEffortAsync()
    {
        if (chatRealtimeClient is null)
        {
            return;
        }

        try
        {
            await chatRealtimeClient.DisconnectAsync();
        }
        catch (Exception)
        {
            // Best-effort realtime cleanup must not block authentication state transitions.
        }
    }
}
