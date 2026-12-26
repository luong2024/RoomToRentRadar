using System.Globalization;
using Microsoft.Data.Sqlite;

namespace RoomToRentRadarUnitTests.TestInfrastructure;

internal static class AdminUs21SqliteSeedHelper
{
    public static void SeedUser(
        SqliteConnection conn,
        string id,
        string email,
        string role,
        bool isVerified,
        string? landlordStatus,
        DateTime timestampUtc)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Users (
                Id, Email, NormalizedEmail, FullName, PasswordHash, Role, AuthProvider,
                SsoSubjectId, PhoneNumber, StudentCode, IsVerified, FailedLoginCount,
                LockoutEndUtc, CreatedAtUtc, UpdatedAtUtc, SelectedCampusId, PreferredLanguage,
                Version, LandlordVerificationStatus, IsLockedByAdmin
            ) VALUES (
                @id, @email, @normalizedEmail, @id, NULL, @role, 'Local',
                NULL, NULL, NULL, @isVerified, 0,
                NULL, @now, @now, 'ICTU', 'en',
                1, @llStatus, 0
            );
            """;
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@email", email);
        cmd.Parameters.AddWithValue("@normalizedEmail", email.ToLowerInvariant());
        cmd.Parameters.AddWithValue("@role", role);
        cmd.Parameters.AddWithValue("@isVerified", isVerified ? 1 : 0);
        cmd.Parameters.AddWithValue("@now", timestampUtc.ToString("O", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("@llStatus", (object?)landlordStatus ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    public static void SeedRoom(
        SqliteConnection conn,
        string id,
        string landlordId,
        string status,
        DateTime timestampUtc)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Rooms (
                Id, LandlordId, Title, Description, RoomType, MonthlyRentVnd, DepositVnd,
                AreaM2, AddressLine, Ward, District, Latitude, Longitude,
                Status, NeedsReReview, IsSafetyVerified, LastUpdatedAtUtc, CreatedAtUtc, Version
            ) VALUES (
                @id, @landlordId, @id, 'Desc', 'Single', 2000000, 2000000,
                20, '123 Z115', 'Quyet Thang', 'Thai Nguyen', 21.5851, 105.8066,
                @status, 0, 0, @now, @now, 1
            );
            """;
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@landlordId", landlordId);
        cmd.Parameters.AddWithValue("@status", status);
        cmd.Parameters.AddWithValue("@now", timestampUtc.ToString("O", CultureInfo.InvariantCulture));
        cmd.ExecuteNonQuery();
    }

    public static void SeedReview(
        SqliteConnection conn,
        string id,
        string roomId,
        string studentId,
        int rating,
        DateTime timestampUtc)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO RoomReviews (Id, RoomId, StudentId, Rating, Comment, CreatedAtUtc, UpdatedAtUtc, Version)
            VALUES (@id, @roomId, @studentId, @rating, 'Test', @now, @now, 1);
            """;
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@roomId", roomId);
        cmd.Parameters.AddWithValue("@studentId", studentId);
        cmd.Parameters.AddWithValue("@rating", rating);
        cmd.Parameters.AddWithValue("@now", timestampUtc.ToString("O", CultureInfo.InvariantCulture));
        cmd.ExecuteNonQuery();
    }

    public static void SeedReport(
        SqliteConnection conn,
        string id,
        string targetType,
        string? roomId,
        string? targetUserId,
        string reporterId,
        string status,
        DateTime timestampUtc)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO ListingReports (
                Id, TargetType, RoomId, TargetUserId, ReporterUserId, Reason, Note, Status, CreatedAtUtc, Version
            ) VALUES (
                @id, @targetType, @roomId, @targetUserId, @reporterId, 'Scam', 'Note', @status, @now, 1
            );
            """;
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@targetType", targetType);
        cmd.Parameters.AddWithValue("@roomId", (object?)roomId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@targetUserId", (object?)targetUserId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@reporterId", reporterId);
        cmd.Parameters.AddWithValue("@status", status);
        cmd.Parameters.AddWithValue("@now", timestampUtc.ToString("O", CultureInfo.InvariantCulture));
        cmd.ExecuteNonQuery();
    }
}
