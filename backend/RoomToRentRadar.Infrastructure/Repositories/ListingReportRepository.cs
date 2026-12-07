using System.Globalization;
using Microsoft.Data.Sqlite;
using RoomToRentRadar.Abstractions.Reports;
using RoomToRentRadar.Models;

namespace RoomToRentRadar.Data
{
    /// <summary>
    /// T13.1 (Lâm Minh Hiếu — US13):
    /// SQLite implementation of <see cref="IListingReportRepository"/> for listing reports and the Admin moderation queue.
    /// </summary>
    public sealed class ListingReportRepository : IListingReportRepository
    {
        private readonly RentalDatabaseService _database;

        public ListingReportRepository(RentalDatabaseService database)
        {
            _database = database;
        }

        public async Task<int> SubmitReportAsync(ListingReport report)
        {
            ArgumentNullException.ThrowIfNull(report);

            await using var conn = await _database.GetOpenConnectionAsync();
            await using var cmd = conn.CreateCommand();

            report.Status = Constants.ReportStatuses.Pending;
            report.CreatedAt = string.IsNullOrWhiteSpace(report.CreatedAt)
                ? DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
                : report.CreatedAt;

            cmd.CommandText = """
                INSERT INTO ListingReport (RoomId, ReporterUserId, Reason, Note, Status, CreatedAt)
                VALUES (@RoomId, @ReporterUserId, @Reason, @Note, @Status, @CreatedAt);
                SELECT last_insert_rowid();
                """;

            cmd.Parameters.AddWithValue("@RoomId", report.RoomId);
            cmd.Parameters.AddWithValue("@ReporterUserId", report.ReporterUserId);
            cmd.Parameters.AddWithValue("@Reason", report.Reason?.Trim() ?? string.Empty);
            cmd.Parameters.AddWithValue("@Note", report.Note?.Trim() ?? string.Empty);
            cmd.Parameters.AddWithValue("@Status", report.Status);
            cmd.Parameters.AddWithValue("@CreatedAt", report.CreatedAt);

            var insertedId = await cmd.ExecuteScalarAsync();
            report.Id = Convert.ToInt32(insertedId, CultureInfo.InvariantCulture);
            return report.Id;
        }

        public async Task<List<ListingReport>> ListPendingReportsAsync()
        {
            await using var conn = await _database.GetOpenConnectionAsync();
            await using var cmd = conn.CreateCommand();

            cmd.CommandText = """
                SELECT Id, RoomId, ReporterUserId, Reason, Note, Status, CreatedAt
                FROM ListingReport
                WHERE Status = @Status
                ORDER BY Id DESC;
                """;
            cmd.Parameters.AddWithValue("@Status", Constants.ReportStatuses.Pending);

            var reports = new List<ListingReport>();
            await using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                reports.Add(MapReport(reader));
            }

            return reports;
        }

        private static ListingReport MapReport(SqliteDataReader reader) => new()
        {
            Id = Convert.ToInt32(reader["Id"], CultureInfo.InvariantCulture),
            RoomId = Convert.ToInt32(reader["RoomId"], CultureInfo.InvariantCulture),
            ReporterUserId = Convert.ToInt32(reader["ReporterUserId"], CultureInfo.InvariantCulture),
            Reason = Convert.ToString(reader["Reason"]) ?? string.Empty,
            Note = Convert.ToString(reader["Note"]) ?? string.Empty,
            Status = Convert.ToString(reader["Status"]) ?? Constants.ReportStatuses.Pending,
            CreatedAt = Convert.ToString(reader["CreatedAt"]) ?? string.Empty
        };
    }
}
