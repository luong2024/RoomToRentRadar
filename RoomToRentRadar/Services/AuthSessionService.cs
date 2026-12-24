using System.Text.Json;
using Microsoft.Maui.Storage;

namespace RoomToRentRadar.Services;

public sealed class AuthSessionService : IAuthSessionService
{
    private const string StorageKey = "radar.auth.jwt";
    private string? _token, _userId, _role;
    private DateTimeOffset _expiresAt;
    public bool IsAuthenticated => _token is not null && _expiresAt > DateTimeOffset.UtcNow;
    public string? UserId => IsAuthenticated ? _userId : null;
    public string UserRole => IsAuthenticated ? _role! : "Guest";
    public string? AccessToken => IsAuthenticated ? _token : null;
    public event EventHandler? Changed;

    public async Task RestoreAsync()
    {
        try
        {
            var token = await SecureStorage.Default.GetAsync(StorageKey);
            if (token is not null) await SetTokenAsync(token);
        }
        catch (Exception)
        {
            await SignOutAsync();
        }
    }

    public async Task SetTokenAsync(string token)
    {
        var parts = token.Split('.');
        if (parts.Length != 3) throw new FormatException("JWT không hợp lệ.");
        var encoded = parts[1].Replace('-', '+').Replace('_', '/');
        using var document = JsonDocument.Parse(Convert.FromBase64String(encoded.PadRight((encoded.Length + 3) / 4 * 4, '=')));
        var payload = document.RootElement;
        var user = payload.GetProperty("sub").GetString();
        var role = payload.GetProperty("role").GetString();
        var expires = DateTimeOffset.FromUnixTimeSeconds(payload.GetProperty("exp").GetInt64());
        if (string.IsNullOrWhiteSpace(user) || role is not ("Student" or "Landlord" or "Moderator") || expires <= DateTimeOffset.UtcNow)
            throw new FormatException("Phiên đăng nhập không hợp lệ hoặc đã hết hạn.");

        await SecureStorage.Default.SetAsync(StorageKey, token);
        _token = token;
        _userId = user;
        _role = role;
        _expiresAt = expires;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public Task SignOutAsync()
    {
        _token = _userId = _role = null;
        try { SecureStorage.Default.Remove(StorageKey); }
        finally { Changed?.Invoke(this, EventArgs.Empty); }
        return Task.CompletedTask;
    }
}
