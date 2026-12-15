using System.Globalization;
using Microsoft.Data.Sqlite;
using RoomToRentRadar.Datastore.Sqlite.Context;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Datastore.Sqlite.Repositories;

/// <summary>
/// SQLite repository for the <c>Campuses</c> reference table (ERD §4.1, BR-CMP-01..03, BR-ADM-06).
/// Supports public reads (<see cref="ICampusRepository"/>) and Admin master-data updates (<see cref="ICampusWriteRepository"/>).
/// </summary>
public sealed class SqliteCampusRepository : ICampusRepository, ICampusWriteRepository
{
    private const string SelectColumns = """
        Id, Name, ShortName, Address, Latitude, Longitude, IsCoordinatesVerified, IsDefault, SortOrder, UpdatedAtUtc, Version
        """;

    private readonly SqliteDbContext _dbContext;

    public SqliteCampusRepository(SqliteDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        _dbContext = dbContext;
    }

    public async Task<Campus?> GetByIdAsync(string id, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        var conn = _dbContext.CreateOpenConnection();
        try
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"SELECT {SelectColumns} FROM Campuses WHERE Id = @id LIMIT 1;";
            cmd.Parameters.AddWithValue("@id", id);

            await using var reader = await cmd.ExecuteReaderAsync(ct);
            return await reader.ReadAsync(ct) ? MapCampus(reader) : null;
        }
        finally
        {
            ReleaseConnection(conn);
        }
    }

    public async Task<Campus?> GetDefaultCampusAsync(CancellationToken ct = default)
    {
        var conn = _dbContext.CreateOpenConnection();
        try
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"SELECT {SelectColumns} FROM Campuses WHERE IsDefault = 1 ORDER BY SortOrder, Id LIMIT 1;";

            await using var reader = await cmd.ExecuteReaderAsync(ct);
            return await reader.ReadAsync(ct) ? MapCampus(reader) : null;
        }
        finally
        {
            ReleaseConnection(conn);
        }
    }

    public async Task<IReadOnlyList<Campus>> GetAllAsync(CancellationToken ct = default)
    {
        var conn = _dbContext.CreateOpenConnection();
        try
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"SELECT {SelectColumns} FROM Campuses ORDER BY SortOrder, Id;";

            var campuses = new List<Campus>(8);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                campuses.Add(MapCampus(reader));
            }

            return campuses;
        }
        finally
        {
            ReleaseConnection(conn);
        }
    }

    public async Task UpdateAsync(Campus campus, long expectedVersion, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(campus);

        var conn = _dbContext.CreateOpenConnection();
        try
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                UPDATE Campuses
                SET Name = @name,
                    ShortName = @shortName,
                    Address = @address,
                    Latitude = @latitude,
                    Longitude = @longitude,
                    IsCoordinatesVerified = @isCoordinatesVerified,
                    UpdatedAtUtc = @updatedAtUtc,
                    Version = @newVersion
                WHERE Id = @id AND Version = @expectedVersion;
                """;
            cmd.Parameters.AddWithValue("@id", campus.Id);
            cmd.Parameters.AddWithValue("@name", campus.Name);
            cmd.Parameters.AddWithValue("@shortName", campus.ShortName);
            cmd.Parameters.AddWithValue("@address", (object?)campus.Address ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@latitude", campus.Latitude);
            cmd.Parameters.AddWithValue("@longitude", campus.Longitude);
            cmd.Parameters.AddWithValue("@isCoordinatesVerified", campus.IsCoordinatesVerified ? 1 : 0);
            cmd.Parameters.AddWithValue(
                "@updatedAtUtc",
                campus.UpdatedAtUtc.HasValue
                    ? campus.UpdatedAtUtc.Value.ToString("O", CultureInfo.InvariantCulture)
                    : DBNull.Value);
            cmd.Parameters.AddWithValue("@newVersion", campus.Version);
            cmd.Parameters.AddWithValue("@expectedVersion", expectedVersion);

            var rowsAffected = await cmd.ExecuteNonQueryAsync(ct);
            if (rowsAffected > 0)
            {
                return;
            }

            await using var existsCmd = conn.CreateCommand();
            existsCmd.CommandText = "SELECT COUNT(1) FROM Campuses WHERE Id = @id;";
            existsCmd.Parameters.AddWithValue("@id", campus.Id);
            var exists = Convert.ToInt64(await existsCmd.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture) > 0;
            if (!exists)
            {
                throw new EntityNotFoundException(ProblemCodes.NotFound, $"Campus '{campus.Id}' was not found.");
            }

            throw new ConcurrencyConflictException($"Campus '{campus.Id}' was modified by another request.");
        }
        finally
        {
            ReleaseConnection(conn);
        }
    }

    private static Campus MapCampus(SqliteDataReader reader) => new(
        id: reader.GetString(0),
        name: reader.GetString(1),
        shortName: reader.GetString(2),
        address: reader.IsDBNull(3) ? null : reader.GetString(3),
        latitude: reader.GetDouble(4),
        longitude: reader.GetDouble(5),
        isCoordinatesVerified: reader.GetInt64(6) != 0,
        isDefault: reader.GetInt64(7) != 0,
        sortOrder: reader.GetInt32(8),
        updatedAtUtc: reader.IsDBNull(9)
            ? null
            : DateTime.Parse(reader.GetString(9), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
        version: reader.GetInt64(10));

    private void ReleaseConnection(SqliteConnection conn)
    {
        if (!_dbContext.OwnsSharedConnection)
        {
            conn.Dispose();
        }
    }
}
