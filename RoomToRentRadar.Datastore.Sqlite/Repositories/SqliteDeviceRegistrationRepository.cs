using System.Globalization;
using Microsoft.Data.Sqlite;
using RoomToRentRadar.Datastore.Sqlite.Context;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Datastore.Sqlite.Repositories;

/// <summary>SQLite persistence for push device registrations (<c>docs/erd.md</c> §4.12).</summary>
public sealed class SqliteDeviceRegistrationRepository : IDeviceRegistrationRepository
{
    private readonly SqliteDbContext _dbContext;

    public SqliteDeviceRegistrationRepository(SqliteDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        _dbContext = dbContext;
    }

    public async Task UpsertAsync(DeviceRegistration registration, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(registration);

        using var gate = await SqliteSharedConnectionGate.AcquireAsync(_dbContext, ct: ct).ConfigureAwait(false);
        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = """
            INSERT INTO DeviceRegistrations (InstallationId, UserId, PushToken, Platform, CreatedAtUtc, LastSeenAtUtc)
            VALUES (@installationId, @userId, @pushToken, @platform, @createdAtUtc, @lastSeenAtUtc)
            ON CONFLICT(InstallationId) DO UPDATE SET
                UserId = excluded.UserId,
                PushToken = excluded.PushToken,
                Platform = excluded.Platform,
                LastSeenAtUtc = excluded.LastSeenAtUtc;
            """;
        cmd.Parameters.AddWithValue("@installationId", registration.InstallationId.ToString("D"));
        cmd.Parameters.AddWithValue("@userId", registration.UserId);
        cmd.Parameters.AddWithValue("@pushToken", registration.PushToken);
        cmd.Parameters.AddWithValue("@platform", registration.Platform.ToString());
        cmd.Parameters.AddWithValue("@createdAtUtc", registration.CreatedAtUtc.ToString("O", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("@lastSeenAtUtc", registration.LastSeenAtUtc.ToString("O", CultureInfo.InvariantCulture));

        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task DeleteOwnedAsync(Guid installationId, string userId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);

        using var gate = await SqliteSharedConnectionGate.AcquireAsync(_dbContext, ct: ct).ConfigureAwait(false);
        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = "DELETE FROM DeviceRegistrations WHERE InstallationId = @installationId AND UserId = @userId;";
        cmd.Parameters.AddWithValue("@installationId", installationId.ToString("D"));
        cmd.Parameters.AddWithValue("@userId", userId);

        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<DeviceRegistration>> ListByUserIdAsync(string userId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);

        using var gate = await SqliteSharedConnectionGate.AcquireAsync(_dbContext, ct: ct).ConfigureAwait(false);
        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = """
            SELECT InstallationId, UserId, PushToken, Platform, CreatedAtUtc, LastSeenAtUtc
            FROM DeviceRegistrations
            WHERE UserId = @userId
            ORDER BY LastSeenAtUtc DESC, InstallationId ASC;
            """;
        cmd.Parameters.AddWithValue("@userId", userId);

        var items = new List<DeviceRegistration>();
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            items.Add(Map(reader));
        }

        return items;
    }

    public async Task<IReadOnlyDictionary<string, IReadOnlyList<DeviceRegistration>>> ListByUserIdsAsync(
        IReadOnlyCollection<string> userIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(userIds);
        var distinct = userIds
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (distinct.Length == 0)
        {
            return new Dictionary<string, IReadOnlyList<DeviceRegistration>>(StringComparer.Ordinal);
        }

        using var gate = await SqliteSharedConnectionGate.AcquireAsync(_dbContext, ct: ct).ConfigureAwait(false);
        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();
        var placeholders = new string[distinct.Length];
        for (var i = 0; i < distinct.Length; i++)
        {
            var paramName = $"@uid{i}";
            placeholders[i] = paramName;
            cmd.Parameters.AddWithValue(paramName, distinct[i]);
        }

        cmd.CommandText = $"""
            SELECT InstallationId, UserId, PushToken, Platform, CreatedAtUtc, LastSeenAtUtc
            FROM DeviceRegistrations
            WHERE UserId IN ({string.Join(", ", placeholders)})
            ORDER BY UserId ASC, LastSeenAtUtc DESC, InstallationId ASC;
            """;

        var grouped = new Dictionary<string, List<DeviceRegistration>>(StringComparer.Ordinal);
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            var reg = Map(reader);
            if (!grouped.TryGetValue(reg.UserId, out var list))
            {
                list = new List<DeviceRegistration>();
                grouped[reg.UserId] = list;
            }

            list.Add(reg);
        }

        return grouped.ToDictionary(
            pair => pair.Key,
            pair => (IReadOnlyList<DeviceRegistration>)pair.Value,
            StringComparer.Ordinal);
    }

    public async Task DeleteByPushTokensAsync(IReadOnlyCollection<string> pushTokens, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(pushTokens);
        var distinct = pushTokens.Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t.Trim()).Distinct(StringComparer.Ordinal).ToArray();
        if (distinct.Length == 0)
        {
            return;
        }

        using var gate = await SqliteSharedConnectionGate.AcquireAsync(_dbContext, alwaysSerialize: true, ct).ConfigureAwait(false);
        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();
        var placeholders = new string[distinct.Length];
        for (var i = 0; i < distinct.Length; i++)
        {
            var paramName = $"@tok{i}";
            placeholders[i] = paramName;
            cmd.Parameters.AddWithValue(paramName, distinct[i]);
        }

        cmd.CommandText = $"DELETE FROM DeviceRegistrations WHERE PushToken IN ({string.Join(", ", placeholders)});";
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static DeviceRegistration Map(SqliteDataReader reader) =>
        DeviceRegistration.Rehydrate(
            installationId: Guid.Parse(reader.GetString(0)),
            userId: reader.GetString(1),
            pushToken: reader.GetString(2),
            platform: Enum.Parse<DevicePlatform>(reader.GetString(3), ignoreCase: false),
            createdAtUtc: DateTime.Parse(reader.GetString(4), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
            lastSeenAtUtc: DateTime.Parse(reader.GetString(5), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind));
}
