using RoomToRentRadar.Datastore.Sqlite.Configurations;
using RoomToRentRadar.Datastore.Sqlite.Context;
using RoomToRentRadar.Datastore.Sqlite.Repositories;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadarUnitTests.Infrastructure;

/// <summary>T16.3: rating aggregation in the search read model (US16 AC3).</summary>
[TestFixture]
public class SqliteRoomSearchReadModelRatingTests
{
    private SqliteDbContext _dbContext = null!;

    [SetUp]
    public void SetUp() => _dbContext = new SqliteDbContext(new SqliteSettings
    {
        ConnectionString = "Data Source=:memory:",
        SeedDemoRooms = true
    });

    [TearDown]
    public void TearDown() => _dbContext.Dispose();

    private void Execute(string sql)
    {
        var conn = _dbContext.CreateOpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private void AddStudent(string id, string email) => Execute($"""
        INSERT INTO Users (Id, Email, NormalizedEmail, FullName, Role, AuthProvider, IsVerified, FailedLoginCount, CreatedAtUtc, UpdatedAtUtc, Version)
        VALUES ('{id}', '{email}', '{email.ToUpperInvariant()}', 'Student {id}', 'Student', 'Local', 1, 0,
            '2026-11-01T00:00:00.0000000Z', '2026-11-01T00:00:00.0000000Z', 1);
        """);

    private void AddReview(string id, string roomId, string studentId, int rating) => Execute($"""
        INSERT INTO RoomReviews (Id, RoomId, StudentId, Rating, Comment, CreatedAtUtc, UpdatedAtUtc, Version)
        VALUES ('{id}', '{roomId}', '{studentId}', {rating}, NULL,
            '2026-11-05T00:00:00.0000000Z', '2026-11-05T00:00:00.0000000Z', 1);
        """);

    private async Task<IReadOnlyList<RoomSearchCandidate>> QueryAllAsync()
    {
        var filter = new RoomSearchQueryFilter(null, null, null, null, null, null, null, null, null);
        return await new SqliteRoomSearchReadModel(_dbContext).QueryCandidatesAsync(filter);
    }

    [Test]
    public async Task RoomWithoutReviews_ReturnsNullAverageAndZeroCount()
    {
        var candidates = await QueryAllAsync();
        var room = candidates.Single(c => c.Id == "seed-z115");

        Assert.Multiple(() =>
        {
            Assert.That(room.AverageRating, Is.Null);
            Assert.That(room.ReviewCount, Is.Zero);
        });
    }

    [Test]
    public async Task RoomWithMultipleReviews_AggregatesAverageAndCountWithoutDuplicatingRows()
    {
        AddStudent("stu-1", "stu1@ictu.edu.vn");
        AddStudent("stu-2", "stu2@ictu.edu.vn");
        AddStudent("stu-3", "stu3@ictu.edu.vn");

        // (4 + 3 + 3) / 3 = 3.333... -> 3.33
        AddReview("rev-1", "seed-z115", "stu-1", 4);
        AddReview("rev-2", "seed-z115", "stu-2", 3);
        AddReview("rev-3", "seed-z115", "stu-3", 3);

        var candidates = await QueryAllAsync();
        var matches = candidates.Where(c => c.Id == "seed-z115").ToList();

        Assert.That(matches, Has.Count.EqualTo(1));
        Assert.Multiple(() =>
        {
            Assert.That(matches[0].AverageRating, Is.EqualTo(3.33));
            Assert.That(matches[0].ReviewCount, Is.EqualTo(3));
        });
    }

    private void AddLandlord(string id, string email) => Execute($"""
        INSERT INTO Users (Id, Email, NormalizedEmail, FullName, Role, AuthProvider, IsVerified, FailedLoginCount, CreatedAtUtc, UpdatedAtUtc, Version)
        VALUES ('{id}', '{email}', '{email.ToUpperInvariant()}', 'Landlord {id}', 'Landlord', 'Local', 1, 0,
            '2026-11-01T00:00:00.0000000Z', '2026-11-01T00:00:00.0000000Z', 1);
        """);

    private void AddRoom(string id, string landlordId) => Execute($"""
        INSERT INTO Rooms (
            Id, LandlordId, Title, RoomType, MonthlyRentVnd, DepositVnd, AreaM2,
            AddressLine, Ward, District, Latitude, Longitude, Status,
            NeedsReReview, IsSafetyVerified, VerifiedAtUtc, PublishedAtUtc, LastUpdatedAtUtc, CreatedAtUtc, Version
        ) VALUES (
            '{id}', '{landlordId}', 'Room {id}', 'BoardingRoom', 2000000, 2000000, 20,
            '123 Quyet Thang', 'Quyet Thang', 'Thai Nguyen', 21.585, 105.806, 'Available',
            0, 0, '2026-11-01T00:00:00.0000000Z', '2026-11-01T00:00:00.0000000Z', '2026-11-01T00:00:00.0000000Z', '2026-11-01T00:00:00.0000000Z', 1
        );
        """);

    [Test]
    public async Task QueryCandidatesAsync_MixedRatingTiers_AggregatesEachRoomIndependently()
    {
        AddLandlord("ll-test", "ll-test@example.com");
        AddStudent("stu-1", "stu1@ictu.edu.vn");
        AddStudent("stu-2", "stu2@ictu.edu.vn");
        AddRoom("room-low", "ll-test");
        AddRoom("room-high", "ll-test");
        AddRoom("room-unrated", "ll-test");

        // Low: (2 + 2) / 2 = 2.0
        AddReview("rev-l1", "room-low", "stu-1", 2);
        AddReview("rev-l2", "room-low", "stu-2", 2);
        // High: (5 + 4) / 2 = 4.5
        AddReview("rev-h1", "room-high", "stu-1", 5);
        AddReview("rev-h2", "room-high", "stu-2", 4);

        var candidates = await QueryAllAsync();
        var low = candidates.Single(c => c.Id == "room-low");
        var high = candidates.Single(c => c.Id == "room-high");
        var unrated = candidates.Single(c => c.Id == "room-unrated");

        Assert.Multiple(() =>
        {
            Assert.That(low.AverageRating, Is.EqualTo(2.0));
            Assert.That(low.ReviewCount, Is.EqualTo(2));

            Assert.That(high.AverageRating, Is.EqualTo(4.5));
            Assert.That(high.ReviewCount, Is.EqualTo(2));

            Assert.That(unrated.AverageRating, Is.Null);
            Assert.That(unrated.ReviewCount, Is.Zero);
        });
    }

    [Test]
    public async Task QueryCandidatesAsync_AfterReviewUpdateAndDelete_ReflectsLatestAggregation()
    {
        AddStudent("stu-1", "stu1@ictu.edu.vn");
        AddReview("rev-1", "seed-z115", "stu-1", 5);

        var initial = (await QueryAllAsync()).Single(c => c.Id == "seed-z115");
        Assert.Multiple(() =>
        {
            Assert.That(initial.AverageRating, Is.EqualTo(5.0));
            Assert.That(initial.ReviewCount, Is.EqualTo(1));
        });

        Execute("UPDATE RoomReviews SET Rating = 2, Version = Version + 1 WHERE Id = 'rev-1';");
        var updated = (await QueryAllAsync()).Single(c => c.Id == "seed-z115");
        Assert.Multiple(() =>
        {
            Assert.That(updated.AverageRating, Is.EqualTo(2.0));
            Assert.That(updated.ReviewCount, Is.EqualTo(1));
        });

        Execute("DELETE FROM RoomReviews WHERE Id = 'rev-1';");
        var deleted = (await QueryAllAsync()).Single(c => c.Id == "seed-z115");
        Assert.Multiple(() =>
        {
            Assert.That(deleted.AverageRating, Is.Null);
            Assert.That(deleted.ReviewCount, Is.Zero);
        });
    }
}
