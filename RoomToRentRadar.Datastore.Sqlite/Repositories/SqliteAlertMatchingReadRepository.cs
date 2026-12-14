using System.Globalization;
using RoomToRentRadar.Datastore.Sqlite.Context;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Datastore.Sqlite.Repositories;

/// <summary>
/// SQLite read queries for background saved-search alert matching (BR-ALR-02..03, BR-I18N-04).
/// The sweep only returns rooms whose landlord is still verified and not locked (BR-LST-06, BR-ADM-02).
/// </summary>
public sealed class SqliteAlertMatchingReadRepository : IAlertMatchingQueryRepository
{
    private readonly SqliteDbContext _dbContext;

    public SqliteAlertMatchingReadRepository(SqliteDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        _dbContext = dbContext;
    }

    public async Task<IReadOnlyList<SavedSearch>> ListActiveSavedSearchesAsync(CancellationToken ct = default)
    {
        using var gate = await SqliteSharedConnectionGate.AcquireAsync(_dbContext, ct: ct).ConfigureAwait(false);
        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = $"""
            SELECT {SqliteSavedSearchRepository.SelectColumns}
            FROM SavedSearches
            WHERE AlertState = @activeState
            ORDER BY CreatedAtUtc ASC, Id ASC;
            """;
        cmd.Parameters.AddWithValue("@activeState", nameof(AlertState.Active));

        var items = new List<SavedSearch>();
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            items.Add(SqliteSavedSearchRepository.MapSavedSearch(reader));
        }

        return items;
    }

    public async Task<IReadOnlyList<string>> ListRecentlyPublishedRoomIdsAsync(DateTime publishedSinceUtc, CancellationToken ct = default)
    {
        using var gate = await SqliteSharedConnectionGate.AcquireAsync(_dbContext, ct: ct).ConfigureAwait(false);
        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = """
            SELECT r.Id
            FROM Rooms r
            WHERE r.Status = @availableStatus
              AND r.PublishedAtUtc IS NOT NULL
              AND r.PublishedAtUtc >= @publishedSinceUtc
              AND EXISTS (
                  SELECT 1
                  FROM Users u
                  WHERE u.Id = r.LandlordId
                    AND u.IsVerified = 1
                    AND u.IsLockedByAdmin = 0
              )
              AND EXISTS (
                  SELECT 1
                  FROM SavedSearches s
                  WHERE s.AlertState = @activeState
                    AND NOT EXISTS (
                        SELECT 1
                        FROM SavedSearchAlertLogs l
                        WHERE l.SavedSearchId = s.Id AND l.RoomId = r.Id
                    )
              )
            ORDER BY r.PublishedAtUtc ASC, r.Id ASC;
            """;
        cmd.Parameters.AddWithValue("@availableStatus", nameof(ListingStatus.Available));
        cmd.Parameters.AddWithValue("@activeState", nameof(AlertState.Active));
        cmd.Parameters.AddWithValue("@publishedSinceUtc", publishedSinceUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));

        var roomIds = new List<string>();
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            roomIds.Add(reader.GetString(0));
        }

        return roomIds;
    }

    public async Task<IReadOnlyDictionary<string, RecipientNotificationPreference>> GetRecipientPreferencesAsync(
        IReadOnlyCollection<string> userIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(userIds);
        var distinct = userIds.Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => id.Trim()).Distinct(StringComparer.Ordinal).ToArray();
        if (distinct.Length == 0)
        {
            return new Dictionary<string, RecipientNotificationPreference>(StringComparer.Ordinal);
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

        cmd.CommandText = $"SELECT Id, PreferredLanguage FROM Users WHERE Id IN ({string.Join(", ", placeholders)});";

        var map = new Dictionary<string, RecipientNotificationPreference>(StringComparer.Ordinal);
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            var userId = reader.GetString(0);
            var language = reader.IsDBNull(1) ? User.DefaultPreferredLanguage : reader.GetString(1);
            map[userId] = new RecipientNotificationPreference(userId, language);
        }

        return map;
    }
}
