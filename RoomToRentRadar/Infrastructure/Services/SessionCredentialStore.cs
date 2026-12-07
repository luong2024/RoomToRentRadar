using System.Text.Json;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Core.Models.Authentication;

namespace RoomToRentRadar.Infrastructure.Services;

/// <summary>
/// Encapsulates multi-key credential persistence, deserialization, and atomic rollback over <see cref="ISecureStorageService"/>.
/// </summary>
internal sealed class SessionCredentialStore
{
    private readonly ISecureStorageService _secureStorage;

    public SessionCredentialStore(ISecureStorageService secureStorage)
    {
        _secureStorage = secureStorage;
    }

    public Task<string?> GetAccessTokenAsync() =>
        _secureStorage.GetAsync(AuthenticationSessionService.AccessTokenKey);

    public Task<string?> GetRefreshTokenAsync() =>
        _secureStorage.GetAsync(AuthenticationSessionService.RefreshTokenKey);

    public async Task<(string? AccessToken, string? RefreshToken, AuthUser? User, bool IsValidPayload)> LoadAsync()
    {
        var accessToken = await _secureStorage.GetAsync(AuthenticationSessionService.AccessTokenKey);
        var refreshToken = await _secureStorage.GetAsync(AuthenticationSessionService.RefreshTokenKey);
        var userData = await _secureStorage.GetAsync(AuthenticationSessionService.UserDataKey);

        if (string.IsNullOrWhiteSpace(refreshToken) || string.IsNullOrWhiteSpace(userData))
        {
            return (null, null, null, false);
        }

        AuthUser? user;
        try
        {
            user = JsonSerializer.Deserialize<AuthUser>(userData);
        }
        catch
        {
            return (null, null, null, false);
        }

        if (user is null || user.Id == Guid.Empty)
        {
            return (null, null, null, false);
        }

        return (accessToken, refreshToken, user, true);
    }

    public async Task SaveWithRollbackAsync(
        string accessToken,
        string refreshToken,
        AuthUser user,
        string? previousAccessToken,
        string? previousRefreshToken,
        AuthUser? previousUser)
    {
        try
        {
            await WriteNullableKeyAsync(AuthenticationSessionService.AccessTokenKey, accessToken);
            await WriteNullableKeyAsync(AuthenticationSessionService.RefreshTokenKey, refreshToken);
            await _secureStorage.SetAsync(AuthenticationSessionService.UserDataKey, JsonSerializer.Serialize(user));
        }
        catch
        {
            try
            {
                await WriteNullableKeyAsync(AuthenticationSessionService.AccessTokenKey, previousAccessToken);
                await WriteNullableKeyAsync(AuthenticationSessionService.RefreshTokenKey, previousRefreshToken);

                if (previousUser is not null)
                {
                    await _secureStorage.SetAsync(
                        AuthenticationSessionService.UserDataKey,
                        JsonSerializer.Serialize(previousUser));
                }
                else
                {
                    _secureStorage.Remove(AuthenticationSessionService.UserDataKey);
                }
            }
            catch
            {
                // Suppress secondary cleanup exceptions so original storage exception propagates
            }

            throw;
        }
    }

    public async Task ClearAsync()
    {
        try
        {
            _secureStorage.Remove(AuthenticationSessionService.AccessTokenKey);
            _secureStorage.Remove(AuthenticationSessionService.RefreshTokenKey);
            _secureStorage.Remove(AuthenticationSessionService.UserDataKey);
        }
        catch
        {
            try
            {
                await _secureStorage.SetAsync(AuthenticationSessionService.AccessTokenKey, string.Empty);
                await _secureStorage.SetAsync(AuthenticationSessionService.RefreshTokenKey, string.Empty);
                await _secureStorage.SetAsync(AuthenticationSessionService.UserDataKey, string.Empty);
            }
            catch
            {
                // Storage remove/set exception suppressed
            }
        }
    }

    private async Task WriteNullableKeyAsync(string key, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            await _secureStorage.SetAsync(key, value);
        }
        else
        {
            _secureStorage.Remove(key);
        }
    }
}
