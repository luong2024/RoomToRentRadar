using Microsoft.Data.Sqlite;

namespace RoomToRentRadar.Datastore.Sqlite.Seed;

/// <summary>
/// BR-ADDR-01..04 / <c>docs/erd.md</c> §4.1b: idempotent reference-data seeding and the transitional
/// legacy room backfill. Both methods own a single transaction on the supplied connection.
/// </summary>
internal static class AddressCatalogSeeder
{
    private const string InsertProvinceSql = """
        INSERT OR IGNORE INTO AddressProvinces
            (Id, NameVi, ShortNameVi, UnitType, IsActive, IsListingSupported, SortOrder)
        VALUES (@id, @nameVi, @shortNameVi, @unitType, @isActive, @isListingSupported, @sortOrder);
        """;

    private const string InsertWardSql = """
        INSERT OR IGNORE INTO AddressWards
            (Id, ProvinceId, NameVi, UnitType, IsActive, SortOrder)
        VALUES (@id, @provinceId, @nameVi, @unitType, @isActive, @sortOrder);
        """;

    private const string InsertHamletSql = """
        INSERT OR IGNORE INTO AddressHamlets
            (Id, WardId, NameVi, Kind, IsActive, SortOrder)
        VALUES (@id, @wardId, @nameVi, @kind, @isActive, @sortOrder);
        """;

    public static void Seed(SqliteConnection conn)
    {
        ArgumentNullException.ThrowIfNull(conn);

        using var tx = conn.BeginTransaction();
        InsertProvinces(conn, tx);
        InsertWards(conn, tx);
        InsertHamlets(conn, tx);
        tx.Commit();
    }

    /// <summary>
    /// BR-ADDR-04: maps only legacy rooms with both catalog ids still NULL and only verified
    /// (District, Ward) pairs. Legacy <c>Ward</c>/<c>District</c> text is never modified.
    /// Returns how many rows were mapped.
    /// </summary>
    public static int BackfillLegacyRoomAddresses(SqliteConnection conn)
    {
        ArgumentNullException.ThrowIfNull(conn);

        var unresolved = new List<(string Id, string District, string Ward)>();
        using (var select = conn.CreateCommand())
        {
            select.CommandText = "SELECT Id, District, Ward FROM Rooms WHERE ProvinceId IS NULL AND WardId IS NULL;";
            using var reader = select.ExecuteReader();
            while (reader.Read())
            {
                unresolved.Add((reader.GetString(0), reader.GetString(1), reader.GetString(2)));
            }
        }

        if (unresolved.Count == 0)
        {
            return 0;
        }

        var mapped = 0;
        using var tx = conn.BeginTransaction();
        using (var update = conn.CreateCommand())
        {
            update.Transaction = tx;
            update.CommandText = """
                UPDATE Rooms
                SET ProvinceId = @provinceId, WardId = @wardId
                WHERE Id = @id AND ProvinceId IS NULL AND WardId IS NULL;
                """;
            var provinceId = update.Parameters.Add("@provinceId", SqliteType.Text);
            var wardId = update.Parameters.Add("@wardId", SqliteType.Text);
            var id = update.Parameters.Add("@id", SqliteType.Text);

            foreach (var row in unresolved)
            {
                if (!AddressCatalogSeedData.TryResolveLegacyWard(row.District, row.Ward, out var p, out var w))
                {
                    continue;
                }

                provinceId.Value = p;
                wardId.Value = w;
                id.Value = row.Id;
                mapped += update.ExecuteNonQuery();
            }
        }

        tx.Commit();
        return mapped;
    }

    private static void InsertProvinces(SqliteConnection conn, SqliteTransaction tx)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = InsertProvinceSql;

        var id = cmd.Parameters.Add("@id", SqliteType.Text);
        var nameVi = cmd.Parameters.Add("@nameVi", SqliteType.Text);
        var shortNameVi = cmd.Parameters.Add("@shortNameVi", SqliteType.Text);
        var unitType = cmd.Parameters.Add("@unitType", SqliteType.Text);
        var isActive = cmd.Parameters.Add("@isActive", SqliteType.Integer);
        var isListingSupported = cmd.Parameters.Add("@isListingSupported", SqliteType.Integer);
        var sortOrder = cmd.Parameters.Add("@sortOrder", SqliteType.Integer);

        foreach (var province in AddressCatalogSeedData.CreateProvinces())
        {
            id.Value = province.Id;
            nameVi.Value = province.NameVi;
            shortNameVi.Value = province.ShortNameVi;
            unitType.Value = province.UnitType;
            isActive.Value = province.IsActive ? 1 : 0;
            isListingSupported.Value = province.IsListingSupported ? 1 : 0;
            sortOrder.Value = province.SortOrder;
            cmd.ExecuteNonQuery();
        }
    }

    private static void InsertWards(SqliteConnection conn, SqliteTransaction tx)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = InsertWardSql;

        var id = cmd.Parameters.Add("@id", SqliteType.Text);
        var provinceId = cmd.Parameters.Add("@provinceId", SqliteType.Text);
        var nameVi = cmd.Parameters.Add("@nameVi", SqliteType.Text);
        var unitType = cmd.Parameters.Add("@unitType", SqliteType.Text);
        var isActive = cmd.Parameters.Add("@isActive", SqliteType.Integer);
        var sortOrder = cmd.Parameters.Add("@sortOrder", SqliteType.Integer);

        foreach (var ward in AddressCatalogSeedData.CreateWards())
        {
            id.Value = ward.Id;
            provinceId.Value = ward.ProvinceId;
            nameVi.Value = ward.NameVi;
            unitType.Value = ward.UnitType;
            isActive.Value = ward.IsActive ? 1 : 0;
            sortOrder.Value = ward.SortOrder;
            cmd.ExecuteNonQuery();
        }
    }

    private static void InsertHamlets(SqliteConnection conn, SqliteTransaction tx)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = InsertHamletSql;

        var id = cmd.Parameters.Add("@id", SqliteType.Text);
        var wardId = cmd.Parameters.Add("@wardId", SqliteType.Text);
        var nameVi = cmd.Parameters.Add("@nameVi", SqliteType.Text);
        var kind = cmd.Parameters.Add("@kind", SqliteType.Text);
        var isActive = cmd.Parameters.Add("@isActive", SqliteType.Integer);
        var sortOrder = cmd.Parameters.Add("@sortOrder", SqliteType.Integer);

        foreach (var hamlet in AddressCatalogSeedData.CreateHamlets())
        {
            id.Value = hamlet.Id;
            wardId.Value = hamlet.WardId;
            nameVi.Value = hamlet.NameVi;
            kind.Value = hamlet.Kind.ToString();
            isActive.Value = hamlet.IsActive ? 1 : 0;
            sortOrder.Value = hamlet.SortOrder;
            cmd.ExecuteNonQuery();
        }
    }
}
