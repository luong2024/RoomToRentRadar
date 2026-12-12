using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace RoomToRentRadar.Services.Api
{
    /// <summary>Stores an authentication session as one record in MAUI SecureStorage.</summary>
    public sealed class AuthTokenStore(ISecureStorage storage, ILogger<AuthTokenStore> logger)
    {
        private const string SessionKey = "auth_session_v2";
        private static readonly string[] LegacyKeys =
        [
            "auth_access_token", "auth_expires_at_utc", "auth_user_id", "auth_user_full_name",
            "auth_user_email", "auth_user_phone", "auth_user_role", "auth_user_campus"
        ];

        private readonly object _gate = new();
        private AuthTokenDto? _session;
        private bool _stateKnown;
        private Task? _restore;
        private Task _pendingStorageWork = Task.CompletedTask;

        internal AuthTokenDto? CurrentSession
        {
            get
            {
                lock (_gate)
                {
                    return IsUsable(_session) ? _session : null;
                }
            }
        }

        public string? AccessToken => CurrentSession?.AccessToken;
        public UserAccount? User => CurrentSession?.User?.ToAccount();
        public DateTime? ExpiresAtUtc => CurrentSession?.ExpiresAtUtc;

        internal static bool IsUsable(AuthTokenDto? session) => session is { User.Id: > 0 } &&
            !string.IsNullOrWhiteSpace(session.AccessToken) &&
            session.ExpiresAtUtc.ToUniversalTime() > DateTime.UtcNow.AddMinutes(1);

        public Task LoadAsync()
        {
            lock (_gate)
            {
                return _stateKnown ? Task.CompletedTask : _restore ??= QueueStorageWork(RestoreAsync);
            }
        }

        internal Task SaveAsync(AuthTokenDto session)
        {
            var normalized = session with { ExpiresAtUtc = session.ExpiresAtUtc.ToUniversalTime() };
            lock (_gate)
            {
                SetSession(normalized);
                return QueueStorageWork(() => PersistAsync(normalized));
            }
        }

        public void Clear()
        {
            lock (_gate)
            {
                SetSession(null);
                _ = QueueStorageWork(RemoveSessionAsync);
            }
        }

        internal Task ClearIfCurrentAsync(AuthTokenDto rejectedSession)
        {
            lock (_gate)
            {
                if (!ReferenceEquals(_session, rejectedSession)) return Task.CompletedTask;
                SetSession(null);
                return QueueStorageWork(RemoveSessionAsync);
            }
        }

        private void SetSession(AuthTokenDto? session)
        {
            _session = session;
            _stateKnown = true;
        }

        // The caller holds _gate. Serial storage work keeps a late read/write from undoing a newer sign-in or sign-out.
        private Task QueueStorageWork(Func<Task> operation) =>
            _pendingStorageWork = RunAfterAsync(_pendingStorageWork, operation);

        private static async Task RunAfterAsync(Task pending, Func<Task> operation)
        {
            await pending.ConfigureAwait(false);
            await operation().ConfigureAwait(false);
        }

        private async Task RestoreAsync()
        {
            AuthTokenDto? restored = null;
            try
            {
                var value = await storage.GetAsync(SessionKey).ConfigureAwait(false);
                if (value is not null)
                {
                    restored = JsonSerializer.Deserialize(value, AuthJsonContext.Default.AuthTokenDto);
                }
                else
                {
                    restored = await ReadLegacySessionAsync().ConfigureAwait(false);
                    if (IsUsable(restored))
                        await PersistAsync(restored!, migrating: true).ConfigureAwait(false);
                }
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Could not read the authentication session from SecureStorage.");
            }

            if (!IsUsable(restored))
            {
                await RemoveSessionAsync().ConfigureAwait(false);
                restored = null;
            }
            lock (_gate)
            {
                if (!_stateKnown) SetSession(restored);
            }
        }

        private async Task<AuthTokenDto?> ReadLegacySessionAsync()
        {
            var token = await storage.GetAsync(LegacyKeys[0]).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(token)) return null;

            var expiration = await storage.GetAsync(LegacyKeys[1]).ConfigureAwait(false);
            var userId = await storage.GetAsync(LegacyKeys[2]).ConfigureAwait(false);
            if (!DateTime.TryParse(expiration, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var expiresAt) ||
                !int.TryParse(userId, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0)
                return null;

            var user = new UserDto(
                id,
                await storage.GetAsync(LegacyKeys[3]).ConfigureAwait(false),
                await storage.GetAsync(LegacyKeys[4]).ConfigureAwait(false),
                await storage.GetAsync(LegacyKeys[5]).ConfigureAwait(false),
                await storage.GetAsync(LegacyKeys[6]).ConfigureAwait(false),
                await storage.GetAsync(LegacyKeys[7]).ConfigureAwait(false));
            return new AuthTokenDto(token, "Bearer", expiresAt.ToUniversalTime(), user);
        }

        private async Task PersistAsync(AuthTokenDto session, bool migrating = false)
        {
            try
            {
                var value = JsonSerializer.Serialize(session, AuthJsonContext.Default.AuthTokenDto);
                await storage.SetAsync(SessionKey, value).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Could not persist the authentication session to SecureStorage.");
                // Keep a valid legacy session if migration failed. A failed sign-in write must remove the old account.
                if (!migrating) await RemoveSessionAsync().ConfigureAwait(false);
                return;
            }

            RemoveKeys(LegacyKeys);
        }

        private Task RemoveSessionAsync()
        {
            RemoveKeys([SessionKey, .. LegacyKeys]);
            return Task.CompletedTask;
        }

        private void RemoveKeys(IEnumerable<string> keys)
        {
            foreach (var key in keys)
            {
                try
                {
                    storage.Remove(key);
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Could not remove an authentication entry from SecureStorage.");
                }
            }
        }
    }
}
