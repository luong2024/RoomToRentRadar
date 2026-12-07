using System.Globalization;
using RoomToRentRadar.Datastore.Sqlite.Context;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Datastore.Sqlite.Repositories;

/// <summary>
/// CQRS read model of the Admin pending-landlord queue (UC-40, BR-AUTH-03). Two parameterised SELECTs
/// push the <c>Role = Landlord AND IsVerified = 0</c> filter, the oldest-first ordering and the page
/// window down to SQL, and project only the five non-sensitive columns.
/// </summary>
public sealed class SqlitePendingLandlordReadRepository : IPendingLandlordReadRepository
{
    private readonly SqliteDbContext _dbContext;

    public SqlitePendingLandlordReadRepository(SqliteDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        _dbContext = dbContext;
    }

    public async Task<PagedPendingLandlordRows> ListPendingAsync(
        int pageNumber,
        int pageSize,
        CancellationToken ct = default)
    {
        var effectivePageNumber = Math.Max(pageNumber, 1);
        var effectivePageSize = Math.Max(pageSize, 0);
        var offset = ((long)effectivePageNumber - 1) * effectivePageSize;

        using var lease = SqliteConnectionLease.Acquire(_dbContext);

        var totalCount = await ReadTotalCountAsync(lease, ct);
        var items = await ReadPageAsync(lease, effectivePageSize, offset, ct);

        return new PagedPendingLandlordRows(items, totalCount, effectivePageNumber, effectivePageSize);
    }

    private static async Task<int> ReadTotalCountAsync(SqliteConnectionLease lease, CancellationToken ct)
    {
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = "SELECT COUNT(1) FROM Users WHERE Role = @role AND IsVerified = 0;";
        cmd.Parameters.AddWithValue("@role", UserRole.Landlord.ToString());

        var count = await cmd.ExecuteScalarAsync(ct);
        return Convert.ToInt32(count, CultureInfo.InvariantCulture);
    }

    private static async Task<IReadOnlyList<PendingLandlordRow>> ReadPageAsync(
        SqliteConnectionLease lease,
        int pageSize,
        long offset,
        CancellationToken ct)
    {
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = """
            SELECT Id, FullName, Email, COALESCE(PhoneNumber, '') AS PhoneNumber, CreatedAtUtc
            FROM Users
            WHERE Role = @role AND IsVerified = 0
            ORDER BY CreatedAtUtc ASC, Id ASC
            LIMIT @pageSize OFFSET @offset;
            """;
        cmd.Parameters.AddWithValue("@role", UserRole.Landlord.ToString());
        cmd.Parameters.AddWithValue("@pageSize", pageSize);
        cmd.Parameters.AddWithValue("@offset", offset);

        var items = new List<PendingLandlordRow>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            items.Add(new PendingLandlordRow(
                Id: reader.GetString(0),
                FullName: reader.GetString(1),
                Email: reader.GetString(2),
                PhoneNumber: reader.GetString(3),
                CreatedAtUtc: ParseUtc(reader.GetString(4))));
        }

        return items;
    }

    private static DateTime ParseUtc(string iso8601) =>
        DateTime.Parse(iso8601, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
}
