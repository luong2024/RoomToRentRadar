using System.Globalization;
using RoomToRentRadar.Data;
using RoomToRentRadar.Models;

namespace RoomToRentRadar.Infrastructure.Repositories.Reports;

public sealed class RentalIssueRepository(RentalDatabaseService database) : IRentalIssueRepository
{
    public async Task<int?> SubmitAsync(int userId, int roomId, string reason, CancellationToken cancellationToken)
    {
        await using var connection = await database.GetOpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO ListingReport (RoomId, ReporterUserId, Reason, Note, Status, CreatedAt)
            SELECT Id, $userId, $reason, '', 'Pending', $createdAt
            FROM RoomListing
            WHERE Id = $roomId AND IsVerified = 1
            RETURNING Id;
            """;
        command.Parameters.AddWithValue("$userId", userId);
        command.Parameters.AddWithValue("$roomId", roomId);
        command.Parameters.AddWithValue("$reason", reason);
        command.Parameters.AddWithValue("$createdAt", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        return await command.ExecuteScalarAsync(cancellationToken) is long id ? checked((int)id) : null;
    }

    public async Task<IReadOnlyList<ListingReport>> ListForUserAsync(int userId, CancellationToken cancellationToken)
    {
        await using var connection = await database.GetOpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, RoomId, Reason, Status, CreatedAt
            FROM ListingReport
            WHERE ReporterUserId = $userId
            ORDER BY Id DESC LIMIT 50;
            """;
        command.Parameters.AddWithValue("$userId", userId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var reports = new List<ListingReport>();
        while (await reader.ReadAsync(cancellationToken))
        {
            reports.Add(new ListingReport
            {
                Id = reader.GetInt32(0),
                RoomId = reader.GetInt32(1),
                Reason = reader.GetString(2),
                Status = reader.GetString(3),
                CreatedAt = reader.GetString(4)
            });
        }
        return reports;
    }
}
