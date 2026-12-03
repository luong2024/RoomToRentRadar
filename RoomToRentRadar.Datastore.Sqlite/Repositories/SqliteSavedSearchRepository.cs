using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using RoomToRentRadar.Datastore.Sqlite.Context;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Datastore.Sqlite.Repositories;

/// <summary>SQLite persistence for <see cref="SavedSearch"/> (erd.md §4.10, anti-IDOR ownership scoped).</summary>
public sealed class SqliteSavedSearchRepository : ISavedSearchRepository
{
    internal const string SelectColumns = """
        Id, UserId, Name, CampusId, MinRentVnd, MaxRentVnd, MinAreaM2, MaxAreaM2,
        RoomTypes, MaxDistanceKm, SortBy, PolygonJson, AlertState, CreatedAtUtc, UpdatedAtUtc, Version
        """;

    private readonly SqliteDbContext _dbContext;

    public SqliteSavedSearchRepository(SqliteDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        _dbContext = dbContext;
    }

    public async Task<IReadOnlyList<SavedSearch>> ListByUserIdAsync(string userId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);

        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = $"""
            SELECT {SelectColumns}
            FROM SavedSearches
            WHERE UserId = @userId
            ORDER BY UpdatedAtUtc DESC, Id ASC;
            """;
        cmd.Parameters.AddWithValue("@userId", userId);

        var items = new List<SavedSearch>();
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            items.Add(MapSavedSearch(reader));
        }

        return items;
    }

    public async Task<SavedSearch?> GetOwnedByIdAsync(string id, string userId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);

        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = $"""
            SELECT {SelectColumns}
            FROM SavedSearches
            WHERE Id = @id AND UserId = @userId
            LIMIT 1;
            """;
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@userId", userId);

        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await reader.ReadAsync(ct).ConfigureAwait(false) ? MapSavedSearch(reader) : null;
    }

    public async Task<int> CountByUserIdAsync(string userId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);

        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = "SELECT COUNT(1) FROM SavedSearches WHERE UserId = @userId;";
        cmd.Parameters.AddWithValue("@userId", userId);

        var count = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        return Convert.ToInt32(count, CultureInfo.InvariantCulture);
    }

    public async Task<bool> ExistsByNameAsync(
        string userId,
        string name,
        string? excludeSavedSearchId = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = excludeSavedSearchId is null
            ? "SELECT COUNT(1) FROM SavedSearches WHERE UserId = @userId AND Name = @name;"
            : "SELECT COUNT(1) FROM SavedSearches WHERE UserId = @userId AND Name = @name AND Id <> @excludeId;";
        cmd.Parameters.AddWithValue("@userId", userId);
        cmd.Parameters.AddWithValue("@name", name);
        if (excludeSavedSearchId is not null)
        {
            cmd.Parameters.AddWithValue("@excludeId", excludeSavedSearchId);
        }

        var count = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        return Convert.ToInt64(count, CultureInfo.InvariantCulture) > 0;
    }

    public async Task AddAsync(SavedSearch savedSearch, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(savedSearch);

        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = """
            INSERT INTO SavedSearches (
                Id, UserId, Name, CampusId, MinRentVnd, MaxRentVnd, MinAreaM2, MaxAreaM2,
                RoomTypes, MaxDistanceKm, SortBy, PolygonJson,
                BboxMinLat, BboxMaxLat, BboxMinLng, BboxMaxLng,
                AlertState, CreatedAtUtc, UpdatedAtUtc, Version
            ) VALUES (
                @id, @userId, @name, @campusId, @minRentVnd, @maxRentVnd, @minAreaM2, @maxAreaM2,
                @roomTypes, @maxDistanceKm, @sortBy, @polygonJson,
                @bboxMinLat, @bboxMaxLat, @bboxMinLng, @bboxMaxLng,
                @alertState, @createdAtUtc, @updatedAtUtc, @version
            );
            """;
        BindParameters(cmd, savedSearch);

        try
        {
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 19)
        {
            throw new ConcurrencyConflictException($"Saved search '{savedSearch.Name}' conflicts with an existing record.");
        }
    }

    public async Task UpdateAsync(SavedSearch savedSearch, int expectedVersion, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(savedSearch);

        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = """
            UPDATE SavedSearches SET
                Name = @name,
                CampusId = @campusId,
                MinRentVnd = @minRentVnd,
                MaxRentVnd = @maxRentVnd,
                MinAreaM2 = @minAreaM2,
                MaxAreaM2 = @maxAreaM2,
                RoomTypes = @roomTypes,
                MaxDistanceKm = @maxDistanceKm,
                SortBy = @sortBy,
                PolygonJson = @polygonJson,
                BboxMinLat = @bboxMinLat,
                BboxMaxLat = @bboxMaxLat,
                BboxMinLng = @bboxMinLng,
                BboxMaxLng = @bboxMaxLng,
                AlertState = @alertState,
                UpdatedAtUtc = @updatedAtUtc,
                Version = @version
            WHERE Id = @id AND UserId = @userId AND Version = @expectedVersion;
            """;
        BindParameters(cmd, savedSearch);
        cmd.Parameters.AddWithValue("@expectedVersion", expectedVersion);

        int affected;
        try
        {
            affected = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 19)
        {
            throw new ConcurrencyConflictException($"Saved search '{savedSearch.Name}' conflicts with an existing record.");
        }

        if (affected == 0)
        {
            throw new ConcurrencyConflictException(
                $"SavedSearch '{savedSearch.Id}' was modified concurrently or does not exist for user '{savedSearch.UserId}'.");
        }
    }

    public async Task<bool> DeleteOwnedAsync(string id, string userId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);

        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = "DELETE FROM SavedSearches WHERE Id = @id AND UserId = @userId;";
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@userId", userId);

        var affected = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        return affected > 0;
    }

    private static void BindParameters(SqliteCommand cmd, SavedSearch item)
    {
        var c = item.Criteria;
        cmd.Parameters.AddWithValue("@id", item.Id);
        cmd.Parameters.AddWithValue("@userId", item.UserId);
        cmd.Parameters.AddWithValue("@name", item.Name);
        cmd.Parameters.AddWithValue("@campusId", c.CampusId);
        cmd.Parameters.AddWithValue("@minRentVnd", (object?)c.MinRentVnd ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@maxRentVnd", (object?)c.MaxRentVnd ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@minAreaM2", (object?)c.MinAreaM2 ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@maxAreaM2", (object?)c.MaxAreaM2 ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@roomTypes", c.RoomTypes.Count == 0 ? DBNull.Value : string.Join(",", c.RoomTypes));
        cmd.Parameters.AddWithValue("@maxDistanceKm", (object?)c.MaxDistanceKm ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@sortBy", c.SortBy);
        cmd.Parameters.AddWithValue("@polygonJson", (object?)SerializePolygon(c.Polygon) ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@bboxMinLat", (object?)c.BboxMinLat ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@bboxMaxLat", (object?)c.BboxMaxLat ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@bboxMinLng", (object?)c.BboxMinLng ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@bboxMaxLng", (object?)c.BboxMaxLng ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@alertState", item.AlertState.ToString());
        cmd.Parameters.AddWithValue("@createdAtUtc", item.CreatedAtUtc.ToString("O", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("@updatedAtUtc", item.UpdatedAtUtc.ToString("O", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("@version", item.Version);
    }

    internal static SavedSearch MapSavedSearch(SqliteDataReader reader)
    {
        var id = reader.GetString(0);
        var userId = reader.GetString(1);
        var name = reader.GetString(2);
        var campusId = reader.GetString(3);
        long? minRentVnd = reader.IsDBNull(4) ? null : reader.GetInt64(4);
        long? maxRentVnd = reader.IsDBNull(5) ? null : reader.GetInt64(5);
        double? minAreaM2 = reader.IsDBNull(6) ? null : reader.GetDouble(6);
        double? maxAreaM2 = reader.IsDBNull(7) ? null : reader.GetDouble(7);
        var roomTypesRaw = reader.IsDBNull(8) ? null : reader.GetString(8);
        double? maxDistanceKm = reader.IsDBNull(9) ? null : reader.GetDouble(9);
        var sortBy = reader.GetString(10);
        var polygonJson = reader.IsDBNull(11) ? null : reader.GetString(11);
        var alertState = Enum.Parse<AlertState>(reader.GetString(12), ignoreCase: false);
        var createdAtUtc = DateTime.Parse(reader.GetString(13), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
        var updatedAtUtc = DateTime.Parse(reader.GetString(14), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
        var version = reader.GetInt32(15);

        var roomTypes = ParseRoomTypes(roomTypesRaw);
        var polygon = DeserializePolygon(polygonJson);
        var criteria = new SavedSearchCriteria(
            campusId,
            minRentVnd,
            maxRentVnd,
            minAreaM2,
            maxAreaM2,
            roomTypes,
            maxDistanceKm,
            sortBy,
            polygon);

        return SavedSearch.Rehydrate(id, userId, name, criteria, alertState, createdAtUtc, updatedAtUtc, version);
    }

    private static IReadOnlyList<RoomType>? ParseRoomTypes(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        return raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => Enum.Parse<RoomType>(s, ignoreCase: false))
            .ToArray();
    }

    private static string? SerializePolygon(GeoPolygon? polygon)
    {
        if (polygon is null)
        {
            return null;
        }

        var coords = polygon.Vertices
            .Select(v => new[] { v.Latitude, v.Longitude })
            .ToArray();
        return JsonSerializer.Serialize(coords);
    }

    private static GeoPolygon? DeserializePolygon(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        var coords = JsonSerializer.Deserialize<double[][]>(json);
        if (coords is null || coords.Length == 0)
        {
            return null;
        }

        var points = coords.Select(pair => new GeoPoint(pair[0], pair[1])).ToArray();
        return new GeoPolygon(points);
    }
}
