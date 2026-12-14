using Microsoft.Data.Sqlite;
using RoomToRentRadar.Datastore.Sqlite.Context;
using RoomToRentRadar.Datastore.Sqlite.Seed;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Responses.Addresses;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Datastore.Sqlite.Repositories;

/// <summary>
/// Read-only SQLite access to the seeded Vietnam address catalog (BR-ADDR-01..04, <c>docs/erd.md</c> §4.1b).
/// Every method takes exactly one <see cref="SqliteConnectionLease"/> and maps rows directly to domain entities.
/// </summary>
public sealed class SqliteAddressCatalogRepository : IAddressCatalogRepository
{
    private const string ProvinceColumns =
        "Id, NameVi, ShortNameVi, UnitType, IsActive, IsListingSupported, SortOrder";

    private const string WardColumns =
        "Id, ProvinceId, NameVi, UnitType, IsActive, SortOrder";

    private const string HamletColumns =
        "Id, WardId, NameVi, Kind, IsActive, SortOrder";

    private readonly SqliteDbContext _dbContext;

    public SqliteAddressCatalogRepository(SqliteDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        _dbContext = dbContext;
    }

    public async Task<IReadOnlyList<AddressProvince>> ListProvincesAsync(
        bool onlyListingSupported = false,
        CancellationToken ct = default)
    {
        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = onlyListingSupported
            ? $"SELECT {ProvinceColumns} FROM AddressProvinces WHERE IsActive = 1 AND IsListingSupported = 1 ORDER BY SortOrder, Id;"
            : $"SELECT {ProvinceColumns} FROM AddressProvinces WHERE IsActive = 1 ORDER BY SortOrder, Id;";

        var provinces = new List<AddressProvince>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            provinces.Add(MapProvince(reader));
        }

        return provinces;
    }

    public async Task<AddressProvince?> GetProvinceByIdAsync(string provinceId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(provinceId);

        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = $"SELECT {ProvinceColumns} FROM AddressProvinces WHERE Id = @id LIMIT 1;";
        cmd.Parameters.AddWithValue("@id", provinceId);

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? MapProvince(reader) : null;
    }

    public async Task<IReadOnlyList<AddressWard>> ListWardsByProvinceAsync(
        string provinceId,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(provinceId);

        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = $"""
            SELECT {WardColumns} FROM AddressWards
            WHERE ProvinceId = @provinceId AND IsActive = 1
            ORDER BY SortOrder, Id;
            """;
        cmd.Parameters.AddWithValue("@provinceId", provinceId);

        var wards = new List<AddressWard>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            wards.Add(MapWard(reader));
        }

        return wards;
    }

    public async Task<AddressWard?> GetWardByIdAsync(string wardId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(wardId);

        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = $"SELECT {WardColumns} FROM AddressWards WHERE Id = @id LIMIT 1;";
        cmd.Parameters.AddWithValue("@id", wardId);

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? MapWard(reader) : null;
    }

    public async Task<IReadOnlyList<AddressHamlet>> ListHamletsByWardAsync(
        string wardId,
        AddressSubdivisionKind? kind = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(wardId);

        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = kind.HasValue
            ? $"""
                SELECT {HamletColumns} FROM AddressHamlets
                WHERE WardId = @wardId AND IsActive = 1 AND Kind = @kind
                ORDER BY SortOrder, Id;
                """
            : $"""
                SELECT {HamletColumns} FROM AddressHamlets
                WHERE WardId = @wardId AND IsActive = 1
                ORDER BY SortOrder, Id;
                """;
        cmd.Parameters.AddWithValue("@wardId", wardId);
        if (kind.HasValue)
        {
            cmd.Parameters.AddWithValue("@kind", kind.Value.ToString());
        }

        var hamlets = new List<AddressHamlet>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            hamlets.Add(MapHamlet(reader));
        }

        return hamlets;
    }

    public async Task<AddressHamlet?> GetHamletByIdAsync(string hamletId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hamletId);

        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = $"SELECT {HamletColumns} FROM AddressHamlets WHERE Id = @id LIMIT 1;";
        cmd.Parameters.AddWithValue("@id", hamletId);

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? MapHamlet(reader) : null;
    }

    public async Task<AddressCatalogVersionDto> GetCatalogVersionAsync(CancellationToken ct = default)
    {
        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = """
            SELECT
                (SELECT COUNT(1) FROM AddressProvinces WHERE IsActive = 1),
                (SELECT COUNT(1) FROM AddressWards WHERE IsActive = 1),
                (SELECT COUNT(1) FROM AddressHamlets WHERE IsActive = 1);
            """;

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        await reader.ReadAsync(ct);

        return new AddressCatalogVersionDto(
            AddressCatalogSeedData.CatalogVersion,
            AddressCatalogSeedData.EffectiveDate,
            AddressCatalogSeedData.CatalogSource,
            ProvinceCount: reader.GetInt32(0),
            WardCount: reader.GetInt32(1),
            HamletCount: reader.GetInt32(2));
    }

    private static AddressProvince MapProvince(SqliteDataReader reader) => new(
        id: reader.GetString(0),
        nameVi: reader.GetString(1),
        shortNameVi: reader.GetString(2),
        unitType: reader.GetString(3),
        isActive: reader.GetInt64(4) != 0,
        isListingSupported: reader.GetInt64(5) != 0,
        sortOrder: reader.GetInt32(6));

    private static AddressWard MapWard(SqliteDataReader reader) => new(
        id: reader.GetString(0),
        provinceId: reader.GetString(1),
        nameVi: reader.GetString(2),
        unitType: reader.GetString(3),
        isActive: reader.GetInt64(4) != 0,
        sortOrder: reader.GetInt32(5));

    private static AddressHamlet MapHamlet(SqliteDataReader reader) => new(
        id: reader.GetString(0),
        wardId: reader.GetString(1),
        nameVi: reader.GetString(2),
        kind: Enum.Parse<AddressSubdivisionKind>(reader.GetString(3), ignoreCase: false),
        isActive: reader.GetInt64(4) != 0,
        sortOrder: reader.GetInt32(5));
}
