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
}
