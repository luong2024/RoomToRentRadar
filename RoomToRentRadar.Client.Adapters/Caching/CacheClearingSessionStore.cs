using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Ports.Contracts.Responses.Auth;

namespace RoomToRentRadar.Client.Adapters.Caching;

/// <summary>
/// Decorates <see cref="ISessionStore"/> so the offline cache is wiped on sign-out,
/// session expiry, and account switches (including guest -> signed-in user),
/// while preserving cached data across token refreshes for the same user (AC-6).
/// </summary>
public sealed class CacheClearingSessionStore : ISessionStore
{
    private readonly ISessionStore _inner;
    private readonly ICacheStore _cacheStore;

    public CacheClearingSessionStore(ISessionStore inner, ICacheStore cacheStore)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _cacheStore = cacheStore ?? throw new ArgumentNullException(nameof(cacheStore));
    }

    public async Task<bool> SaveSessionAsync(AuthTokensDto tokens, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(tokens);

        var previousProfile = await _inner.GetCachedUserProfileAsync(ct);
        if (!string.Equals(previousProfile?.Id, tokens.User?.Id, StringComparison.Ordinal))
        {
            await _cacheStore.ClearAsync(CancellationToken.None);
        }

        return await _inner.SaveSessionAsync(tokens, ct);
    }

    public Task<string?> GetAccessTokenAsync(CancellationToken ct = default)
        => _inner.GetAccessTokenAsync(ct);

    public Task<string?> GetRefreshTokenAsync(CancellationToken ct = default)
        => _inner.GetRefreshTokenAsync(ct);

    public Task<UserProfileDto?> GetCachedUserProfileAsync(CancellationToken ct = default)
        => _inner.GetCachedUserProfileAsync(ct);

    public Task<bool> HasValidTokenAsync(CancellationToken ct = default)
        => _inner.HasValidTokenAsync(ct);

    public async Task ClearSessionAsync(CancellationToken ct = default)
    {
        try
        {
            await _inner.ClearSessionAsync(ct);
        }
        finally
        {
            await _cacheStore.ClearAsync(CancellationToken.None);
        }
    }
}
