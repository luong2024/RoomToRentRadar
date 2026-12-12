using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using RoomToRentRadar.Models;
using RoomToRentRadar.Services;

namespace RoomToRentRadar.Data;

public partial class RoomListingRepository : IMapRoomPublisher
{
    public const string RentedMapStatus = "Rented";
    public const string ChangesRequestedStatus = "ChangesRequested";
    public const string RejectedMapStatus = "Rejected";
    private const int PublicationPageSize = 40;

    public async Task<int> PublishAsync(RoomListing room, RoomPublicationDetails details, IReadOnlyList<ListingPhoto> photos,
        Guid requestId, string? expectedVersion, PhotoStorageOptions storage, CancellationToken cancellationToken)
    {
        await using var connection = await Database.GetOpenConnectionAsync();
        await EnsurePublicationSchemaAsync(connection, cancellationToken);
        await using var transaction = connection.BeginTransaction();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT r.Id FROM RoomListing r
            JOIN RoomPublicationDetails d ON d.RoomId = r.Id
            WHERE r.LandlordId = $owner AND d.LastRequestId = $request AND ($room = 0 OR r.Id = $room);
            """;
        command.Parameters.AddWithValue("$owner", room.LandlordId);
        command.Parameters.AddWithValue("$request", requestId.ToString("N"));
        command.Parameters.AddWithValue("$room", room.Id);
        if (await command.ExecuteScalarAsync(cancellationToken) is long previousId)
            return checked((int)previousId);

        var oldKeys = Array.Empty<string>();
        var thumbnail = "dotnet_bot.png";
        if (room.Id > 0)
        {
            command.CommandText = """
                SELECT PhotosJson, ThumbnailUrl FROM RoomListing
                WHERE Id = $room AND LandlordId = $owner AND UpdatedAt = $version;
                """;
            command.Parameters.AddWithValue("$version", (object?)expectedVersion ?? DBNull.Value);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken)) return 0;
            oldKeys = PhotoKeys(reader.GetString(0));
            thumbnail = reader.GetString(1);
        }

        var keys = photos.Count == 0
            ? oldKeys
            : photos.Select(photo => $"u/{Guid.NewGuid():N}.{photo.Extension}").ToArray();
        if (keys.Length < 3) return 0;

        command.Parameters.Clear();
        command.CommandText = room.Id <= 0 ? InsertPublicationSql : UpdatePublicationSql;
        BindPublication(command, room, keys, photos.Count > 0 ? "dotnet_bot.png" : thumbnail);
        if (room.Id > 0) command.Parameters.AddWithValue("$room", room.Id);
        var roomId = Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
        if (roomId <= 0) return 0;

        command.Parameters.Clear();
        command.CommandText = """
            INSERT INTO RoomPublicationDetails (RoomId, Electricity, Water, ModerationNote, LastRequestId)
            VALUES ($room, $electricity, $water, '', $request)
            ON CONFLICT (RoomId) DO UPDATE SET Electricity = excluded.Electricity, Water = excluded.Water,
                ModerationNote = '', LastRequestId = excluded.LastRequestId;
            """;
        command.Parameters.AddWithValue("$room", roomId);
        command.Parameters.AddWithValue("$electricity", details.Electricity);
        command.Parameters.AddWithValue("$water", details.Water);
        command.Parameters.AddWithValue("$request", requestId.ToString("N"));
        await command.ExecuteNonQueryAsync(cancellationToken);

        var directory = Path.Combine(storage.RootPath, roomId.ToString(CultureInfo.InvariantCulture));
        var written = new List<string>(photos.Count);
        try
        {
            if (photos.Count > 0) Directory.CreateDirectory(directory);
            for (var index = 0; index < photos.Count; index++)
            {
                var path = Path.Combine(directory, Path.GetFileName(keys[index]));
                written.Add(path);
                await File.WriteAllBytesAsync(path, photos[index].Bytes, cancellationToken);
            }
            cancellationToken.ThrowIfCancellationRequested();
            await transaction.CommitAsync(CancellationToken.None);
        }
        catch
        {
            foreach (var path in written) TryDeletePublishedPhoto(path);
            throw;
        }

        if (photos.Count > 0)
            foreach (var key in oldKeys)
            {
                if (key.StartsWith("u/", StringComparison.Ordinal) && Path.GetFileName(key) == key[2..])
                    TryDeletePublishedPhoto(Path.Combine(directory, key[2..]));
            }
        return roomId;
    }

    public async Task<bool> UpdatePublicStatusAsync(int roomId, int callerId, bool admin, string status, string version,
        string note, CancellationToken cancellationToken)
    {
        await using var connection = await Database.GetOpenConnectionAsync();
        await EnsurePublicationSchemaAsync(connection, cancellationToken);
        await using var transaction = connection.BeginTransaction();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            UPDATE RoomListing
            SET Status = $status,
                IsVerified = CASE WHEN $status = $available THEN 1 WHEN $status = $rented THEN IsVerified ELSE 0 END,
                UpdatedAt = $updated
            WHERE Id = $id AND UpdatedAt = $version AND (
                ($admin = 1 AND Status = $pending AND (
                    ($status = $available AND
                        CASE WHEN json_valid(PhotosJson) THEN json_array_length(PhotosJson) END >= 3)
                    OR $status IN ($rejected, $changes)
                ))
                OR (($admin = 1 OR LandlordId = $owner) AND IsVerified = 1 AND
                    $status = $rented AND Status IN ($available, $rented))
                OR (LandlordId = $owner AND $status = $withdrawn)
            );
            """;
        command.Parameters.AddWithValue("$status", status);
        command.Parameters.AddWithValue("$available", Constants.ListingStatuses.Available);
        command.Parameters.AddWithValue("$pending", Constants.ListingStatuses.PendingReview);
        command.Parameters.AddWithValue("$withdrawn", Constants.ListingStatuses.Unavailable);
        command.Parameters.AddWithValue("$rented", RentedMapStatus);
        command.Parameters.AddWithValue("$rejected", RejectedMapStatus);
        command.Parameters.AddWithValue("$changes", ChangesRequestedStatus);
        command.Parameters.AddWithValue("$updated", PublicationTimestamp());
        command.Parameters.AddWithValue("$id", roomId);
        command.Parameters.AddWithValue("$owner", callerId);
        command.Parameters.AddWithValue("$admin", admin ? 1 : 0);
        command.Parameters.AddWithValue("$version", version);
        if (await command.ExecuteNonQueryAsync(cancellationToken) == 0) return false;

        if (admin && status is Constants.ListingStatuses.Available or RejectedMapStatus or ChangesRequestedStatus)
        {
            command.Parameters.Clear();
            command.CommandText = """
                INSERT INTO RoomPublicationDetails (RoomId, ModerationNote) VALUES ($room, $note)
                ON CONFLICT (RoomId) DO UPDATE SET ModerationNote = excluded.ModerationNote;
                """;
            command.Parameters.AddWithValue("$room", roomId);
            command.Parameters.AddWithValue("$note", note);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    public async Task<IReadOnlyList<RoomPublication>> ListPublicationsAsync(int? ownerId, string? status, int pageIndex,
        CancellationToken cancellationToken)
    {
        await using var connection = await Database.GetOpenConnectionAsync();
        await EnsurePublicationSchemaAsync(connection, cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT r.*, d.Electricity, d.Water, d.ModerationNote
            FROM RoomListing r LEFT JOIN RoomPublicationDetails d ON d.RoomId = r.Id
            WHERE ($owner IS NULL OR r.LandlordId = $owner) AND ($status IS NULL OR r.Status = $status)
            ORDER BY r.UpdatedAt DESC, r.Id DESC LIMIT $size OFFSET $offset;
            """;
        command.Parameters.AddWithValue("$owner", (object?)ownerId ?? DBNull.Value);
        command.Parameters.AddWithValue("$status", (object?)status ?? DBNull.Value);
        command.Parameters.AddWithValue("$size", PublicationPageSize);
        command.Parameters.AddWithValue("$offset", (long)PublicationPageSize * pageIndex);
        var publications = new List<RoomPublication>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) publications.Add(ReadPublication(reader));
        return publications;
    }

    public async Task<RoomPublication?> ReadPublicationAsync(int roomId, CancellationToken cancellationToken)
    {
        await using var connection = await Database.GetOpenConnectionAsync();
        await EnsurePublicationSchemaAsync(connection, cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT r.*, d.Electricity, d.Water, d.ModerationNote
            FROM RoomListing r LEFT JOIN RoomPublicationDetails d ON d.RoomId = r.Id WHERE r.Id = $room;
            """;
        command.Parameters.AddWithValue("$room", roomId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? ReadPublication(reader) : null;
    }

    private static RoomPublication ReadPublication(SqliteDataReader reader) => new(MapRoomListing(reader), new(
        Convert.ToString(reader["Electricity"]) ?? string.Empty, Convert.ToString(reader["Water"]) ?? string.Empty,
        Convert.ToString(reader["ModerationNote"]) ?? string.Empty));

    private static async Task EnsurePublicationSchemaAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = RoomPublicationSchema.Create;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static string[] PhotoKeys(string raw)
    {
        try { return JsonSerializer.Deserialize<string[]>(raw) ?? []; }
        catch (JsonException) { return []; }
    }

    private static void TryDeletePublishedPhoto(string path)
    {
        try { File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static string PublicationTimestamp() => DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);

    private static void BindPublication(SqliteCommand command, RoomListing room, string[] keys, string thumbnail)
    {
        command.Parameters.AddWithValue("$title", room.Title);
        command.Parameters.AddWithValue("$description", room.Description);
        command.Parameters.AddWithValue("$rent", room.MonthlyRent);
        command.Parameters.AddWithValue("$deposit", room.Deposit);
        command.Parameters.AddWithValue("$area", room.Area);
        command.Parameters.AddWithValue("$type", room.RoomType);
        command.Parameters.AddWithValue("$address", room.Address);
        command.Parameters.AddWithValue("$ward", room.Ward);
        command.Parameters.AddWithValue("$latitude", room.Latitude);
        command.Parameters.AddWithValue("$longitude", room.Longitude);
        command.Parameters.AddWithValue("$distance", room.DistanceToCampusKm);
        command.Parameters.AddWithValue("$amenities", room.AmenitiesCsv);
        command.Parameters.AddWithValue("$thumbnail", thumbnail);
        command.Parameters.AddWithValue("$photos", JsonSerializer.Serialize(keys));
        command.Parameters.AddWithValue("$owner", room.LandlordId);
        command.Parameters.AddWithValue("$ownerName", room.LandlordName);
        command.Parameters.AddWithValue("$ownerPhone", room.LandlordPhone);
        command.Parameters.AddWithValue("$status", Constants.ListingStatuses.PendingReview);
        if (room.Id <= 0)
        {
            command.Parameters.AddWithValue("$security", room.SecurityScore);
            command.Parameters.AddWithValue("$quietHours", room.QuietHours);
            command.Parameters.AddWithValue("$guestPolicy", room.GuestPolicy);
            command.Parameters.AddWithValue("$cookingRules", room.CookingRules);
            command.Parameters.AddWithValue("$parkingRules", room.ParkingRules);
        }
        command.Parameters.AddWithValue("$updated", PublicationTimestamp());
    }

    private const string InsertPublicationSql = """
        INSERT INTO RoomListing (
            Title, Description, MonthlyRent, Deposit, Area, RoomType, Address, Ward,
            Latitude, Longitude, DistanceToCampusKm, MotorbikeMinutes, BusMinutes, WalkMinutes,
            AmenitiesCsv, ThumbnailUrl, PhotosJson, Panorama360Url,
            LandlordId, LandlordName, LandlordPhone, Status, IsVerified, SecurityScore,
            QuietHours, GuestPolicy, CookingRules, ParkingRules, RulesVersion, UpdatedAt
        ) VALUES (
            $title, $description, $rent, $deposit, $area, $type, $address, $ward,
            $latitude, $longitude, $distance, 0, 0, 0,
            $amenities, $thumbnail, $photos, '',
            $owner, $ownerName, $ownerPhone, $status, 0, $security,
            $quietHours, $guestPolicy, $cookingRules, $parkingRules, 1, $updated
        ) RETURNING Id;
        """;

    private const string UpdatePublicationSql = """
        UPDATE RoomListing SET Title = $title, Description = $description, MonthlyRent = $rent,
            Deposit = $deposit, Area = $area, RoomType = $type, Address = $address, Ward = $ward,
            Latitude = $latitude, Longitude = $longitude, DistanceToCampusKm = $distance,
            MotorbikeMinutes = 0, BusMinutes = 0, WalkMinutes = 0, AmenitiesCsv = $amenities,
            ThumbnailUrl = $thumbnail, PhotosJson = $photos, LandlordName = $ownerName, LandlordPhone = $ownerPhone,
            Status = $status, IsVerified = 0, UpdatedAt = $updated
        WHERE Id = $room AND LandlordId = $owner RETURNING Id;
        """;
}
