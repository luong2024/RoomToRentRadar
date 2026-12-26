using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Core.Models.Authentication;

namespace RoomToRentRadar.Infrastructure.Services;

/// <summary>
/// Implements IAuthenticationSessionService to coordinate in-memory shared session state,
/// startup session restoration, single-flight token refresh, and logout cleanup.
/// </summary>
public class AuthenticationSessionService : IAuthenticationSessionService
{
    public const string AccessTokenKey = "auth_access_token";
    public const string RefreshTokenKey = "auth_refresh_token";
    public const string UserDataKey = "auth_user_data";

    private readonly SessionCredentialStore _credentialStore;
    private readonly IAuthenticationPort _authenticationPort;
    private readonly SemaphoreSlim _refreshLock = new(1, 1);
    private readonly SemaphoreSlim _sessionLock = new(1, 1);
    private readonly TaskCompletionSource<bool> _initTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private long _sessionEpoch;
    private string? _cachedAccessToken;
    private string? _cachedRefreshToken;
    private AuthUser? _currentUser;

    public AuthenticationSessionService(
        ISecureStorageService secureStorage,
        IAuthenticationPort authenticationPort)
    {
        ArgumentNullException.ThrowIfNull(secureStorage);
        ArgumentNullException.ThrowIfNull(authenticationPort);

        _credentialStore = new SessionCredentialStore(secureStorage);
        _authenticationPort = authenticationPort;
    }

    public bool IsAuthenticated => _currentUser != null && !string.IsNullOrWhiteSpace(_cachedAccessToken);

    public bool IsInitialized => _initTcs.Task.IsCompleted;

    public AuthUser? CurrentUser => _currentUser;

    public long SessionEpoch => Interlocked.Read(ref _sessionEpoch);

    public event EventHandler<AuthUser?>? CurrentUserChanged;

    public async Task SaveSessionAsync(string accessToken, string refreshToken, AuthUser user, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);

        // Immediately advance epoch on entry so any in-flight refresh started before this call is invalidated
        Interlocked.Increment(ref _sessionEpoch);

        AuthUser? committedUser;
        await _sessionLock.WaitAsync(cancellationToken);
        try
        {
            await SaveSessionCoreAsync(accessToken, refreshToken, user, advanceSessionEpoch: true);
            committedUser = _currentUser;
        }
        finally
        {
            _sessionLock.Release();
        }

        CurrentUserChanged?.Invoke(this, committedUser);
    }

    private async Task SaveSessionCoreAsync(string accessToken, string refreshToken, AuthUser user, bool advanceSessionEpoch)
    {
        if (advanceSessionEpoch)
        {
            Interlocked.Increment(ref _sessionEpoch);
        }

        user = user with { IsVerified = JwtTokenExpirationReader.IsVerified(accessToken) };
        var prevAccessToken = _cachedAccessToken;
        var prevRefreshToken = _cachedRefreshToken;
        var prevUser = _currentUser;

        try
        {
            await _credentialStore.SaveWithRollbackAsync(
                accessToken,
                refreshToken,
                user,
                prevAccessToken,
                prevRefreshToken,
                prevUser);

            _cachedAccessToken = accessToken;
            _cachedRefreshToken = refreshToken;
            _currentUser = user;
            if (advanceSessionEpoch)
            {
                Interlocked.Increment(ref _sessionEpoch);
            }

            _initTcs.TrySetResult(true);
        }
        catch
        {
            _cachedAccessToken = prevAccessToken;
            _cachedRefreshToken = prevRefreshToken;
            _currentUser = prevUser;
            if (advanceSessionEpoch)
            {
                Interlocked.Increment(ref _sessionEpoch);
            }

            throw;
        }
    }

    public async Task<string?> GetAccessTokenAsync(CancellationToken cancellationToken = default)
    {
        if (_currentUser == null)
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(_cachedAccessToken))
        {
            return _cachedAccessToken;
        }

        try
        {
            _cachedAccessToken = await _credentialStore.GetAccessTokenAsync();
            return _cachedAccessToken;
        }
        catch
        {
            return null;
        }
    }

    public async Task<string?> GetRefreshTokenAsync(CancellationToken cancellationToken = default)
    {
        if (_currentUser == null)
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(_cachedRefreshToken))
        {
            return _cachedRefreshToken;
        }

        try
        {
            _cachedRefreshToken = await _credentialStore.GetRefreshTokenAsync();
            return _cachedRefreshToken;
        }
        catch
        {
            return null;
        }
    }

    public async Task<bool> TryRestoreSessionAsync(CancellationToken cancellationToken = default)
    {
        var restored = false;
        try
        {
            var (accessToken, refreshToken, user, isValidPayload) = await _credentialStore.LoadAsync();
            if (!isValidPayload || user is null || string.IsNullOrWhiteSpace(refreshToken))
            {
                await ClearSessionAsync(cancellationToken);
                return false;
            }

            // Check if access token is present and still valid
            if (!string.IsNullOrWhiteSpace(accessToken) && !IsJwtExpired(accessToken, clockSkewSeconds: 60))
            {
                _cachedAccessToken = accessToken;
                _cachedRefreshToken = refreshToken;
                _currentUser = user with { IsVerified = JwtTokenExpirationReader.IsVerified(accessToken) };
                CurrentUserChanged?.Invoke(this, _currentUser);
                restored = true;
                return true;
            }

            // Access token is missing or expired, attempt to refresh using the refresh token
            _cachedRefreshToken = refreshToken;
            _currentUser = user;
            var restoreEpoch = Interlocked.Read(ref _sessionEpoch);

            var refreshed = await RefreshTokenAsync(cancellationToken);
            if (refreshed)
            {
                restored = true;
                return true;
            }

            if (Interlocked.Read(ref _sessionEpoch) == restoreEpoch)
            {
                _currentUser = null;
            }

            return false;
        }
        catch
        {
            // Error reading secure storage or unexpected exception - do not clear storage on transient exceptions
            return false;
        }
        finally
        {
            _initTcs.TrySetResult(restored);
        }
    }

    public async Task EnsureInitializedAsync(CancellationToken cancellationToken = default)
    {
        if (_initTcs.Task.IsCompleted)
        {
            return;
        }

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(5));

        try
        {
            await _initTcs.Task.WaitAsync(cts.Token);
        }
        catch (TimeoutException)
        {
            _initTcs.TrySetResult(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            _initTcs.TrySetResult(false);
        }
    }

    public async Task<bool> RefreshTokenAsync(CancellationToken cancellationToken = default)
    {
        var initialEpoch = Interlocked.Read(ref _sessionEpoch);
        var initialUserId = _currentUser?.Id;
        var initialAccessToken = _cachedAccessToken;
        var initialRefreshToken = _cachedRefreshToken;

        await _refreshLock.WaitAsync(cancellationToken);
        try
        {
            if (Interlocked.Read(ref _sessionEpoch) != initialEpoch ||
                (initialUserId.HasValue && _currentUser?.Id != initialUserId.Value))
            {
                return false;
            }

            if (!string.IsNullOrWhiteSpace(_cachedAccessToken) &&
                ((!string.IsNullOrWhiteSpace(initialAccessToken) && !string.Equals(_cachedAccessToken, initialAccessToken, StringComparison.Ordinal)) ||
                 (!string.IsNullOrWhiteSpace(initialRefreshToken) && !string.Equals(_cachedRefreshToken, initialRefreshToken, StringComparison.Ordinal)) ||
                 !IsJwtExpired(_cachedAccessToken, clockSkewSeconds: 30)))
            {
                return true;
            }

            var expectedUserId = _currentUser?.Id;
            var currentRefreshToken = _cachedRefreshToken ?? await _credentialStore.GetRefreshTokenAsync();
            if (string.IsNullOrWhiteSpace(currentRefreshToken))
            {
                await ClearSessionAsync(cancellationToken);
                return false;
            }

            var result = await _authenticationPort.RefreshTokenAsync(currentRefreshToken, cancellationToken);

            if (Interlocked.Read(ref _sessionEpoch) != initialEpoch)
            {
                return false;
            }

            AuthUser? updatedUserToNotify = null;
            var sessionUpdated = false;
            var sessionCleared = false;

            await _sessionLock.WaitAsync(cancellationToken);
            try
            {
                var activeRefreshToken = _cachedRefreshToken;
                if (Interlocked.Read(ref _sessionEpoch) != initialEpoch ||
                    (activeRefreshToken != null && !string.Equals(activeRefreshToken, currentRefreshToken, StringComparison.Ordinal)) ||
                    (expectedUserId.HasValue && _currentUser != null && _currentUser.Id != expectedUserId.Value))
                {
                    return false;
                }

                if (result.IsSuccess &&
                    !string.IsNullOrWhiteSpace(result.AccessToken) &&
                    !string.IsNullOrWhiteSpace(result.RefreshToken) &&
                    result.User != null)
                {
                    if (expectedUserId.HasValue && result.User.Id != expectedUserId.Value)
                    {
                        return false;
                    }

                    await SaveSessionCoreAsync(result.AccessToken, result.RefreshToken, result.User, advanceSessionEpoch: false);
                    updatedUserToNotify = _currentUser;
                    sessionUpdated = true;
                }
                else if (result.FailureType is AuthFailureType.RefreshTokenExpiredOrRevoked or AuthFailureType.InvalidCredentials)
                {
                    await ClearSessionCoreAsync();
                    sessionCleared = true;
                }
            }
            finally
            {
                _sessionLock.Release();
            }

            if (sessionUpdated)
            {
                CurrentUserChanged?.Invoke(this, updatedUserToNotify);
                return true;
            }

            if (sessionCleared)
            {
                CurrentUserChanged?.Invoke(this, null);
            }

            return false;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return false;
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    public async Task ClearSessionAsync(CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _sessionEpoch);

        await _sessionLock.WaitAsync(cancellationToken);
        try
        {
            await ClearSessionCoreAsync();
        }
        finally
        {
            _sessionLock.Release();
        }

        CurrentUserChanged?.Invoke(this, null);
    }

    private async Task ClearSessionCoreAsync()
    {
        Interlocked.Increment(ref _sessionEpoch);

        _cachedAccessToken = null;
        _cachedRefreshToken = null;
        _currentUser = null;

        await _credentialStore.ClearAsync();

        Interlocked.Increment(ref _sessionEpoch);
    }

    public async Task<LogoutResult> LogoutAsync(CancellationToken cancellationToken = default)
    {
        // 1. Immediately invalidate session epoch to discard any in-flight token refresh
        Interlocked.Increment(ref _sessionEpoch);

        var serverRevoked = false;
        string? errorMessage = null;

        try
        {
            var refreshToken = _cachedRefreshToken ?? await _credentialStore.GetRefreshTokenAsync();
            if (!string.IsNullOrWhiteSpace(refreshToken))
            {
                try
                {
                    serverRevoked = await _authenticationPort.LogoutAsync(refreshToken, cancellationToken);
                }
                catch (Exception ex)
                {
                    errorMessage = ex.Message;
                    serverRevoked = false;
                }
            }
        }
        catch (Exception ex)
        {
            errorMessage = ex.Message;
        }
        finally
        {
            // 2. Unconditionally wipe local session credentials and state even if cancellation occurred mid-request
            await ClearSessionAsync(CancellationToken.None);
            _initTcs.TrySetResult(false);
        }

        return new LogoutResult(true, serverRevoked, errorMessage);
    }

    /// <summary>
    /// Checks whether a JWT is expired based on its 'exp' claim.
    /// </summary>
    public static bool IsJwtExpired(string jwt, int clockSkewSeconds = 60) =>
        JwtTokenExpirationReader.IsExpired(jwt, clockSkewSeconds);
}
