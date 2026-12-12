namespace RoomToRentRadar.Data;

public partial class RoomListingRepository : IMapRoomCatalog
{
    public async Task<IReadOnlyList<RoomPublication>> ListAsync(int pageIndex, int pageSize, CancellationToken cancellationToken)
    {
        var rooms = new List<RoomPublication>(pageSize);
        await using var connection = await Database.GetOpenConnectionAsync();
        await EnsurePublicationSchemaAsync(connection, cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT r.*, d.Electricity, d.Water, d.ModerationNote
            FROM RoomListing r LEFT JOIN RoomPublicationDetails d ON d.RoomId = r.Id
            WHERE r.IsVerified = 1 AND r.Status IN ($available, $unavailable, $rented)
            ORDER BY r.DistanceToCampusKm, r.Id
            LIMIT $limit OFFSET $offset;
            """;
        command.Parameters.AddWithValue("$available", Constants.ListingStatuses.Available);
        command.Parameters.AddWithValue("$unavailable", Constants.ListingStatuses.Unavailable);
        command.Parameters.AddWithValue("$rented", RentedMapStatus);
        command.Parameters.AddWithValue("$limit", pageSize);
        command.Parameters.AddWithValue("$offset", (long)pageIndex * pageSize);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            rooms.Add(ReadPublication(reader));
        return rooms;
    }
}
