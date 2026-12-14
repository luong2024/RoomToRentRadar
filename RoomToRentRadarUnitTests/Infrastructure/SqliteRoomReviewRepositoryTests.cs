using RoomToRentRadar.Datastore.Sqlite.Configurations;
using RoomToRentRadar.Datastore.Sqlite.Context;
using RoomToRentRadar.Datastore.Sqlite.Repositories;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadarUnitTests.Infrastructure;

[TestFixture]
public class SqliteRoomReviewRepositoryTests
{
    private static readonly SqliteSettings InMemorySettings = new() { ConnectionString = "Data Source=:memory:" };
    private static readonly DateTime FixedNow = new(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);

    private SqliteDbContext _dbContext = null!;
    private IRoomReviewRepository _repository = null!;

    [SetUp]
    public void SetUp()
    {
        _dbContext = new SqliteDbContext(InMemorySettings);
        InsertUser("student-1", "student1@ictu.edu.vn", "Student One", UserRole.Student);
        InsertUser("student-2", "student2@ictu.edu.vn", "Student Two", UserRole.Student);
        InsertUser("landlord-1", "landlord1@example.com", "Landlord One", UserRole.Landlord);
        InsertRoom("room-1", "landlord-1");
        _repository = new SqliteRoomReviewRepository(_dbContext);
    }

    [TearDown]
    public void TearDown() => _dbContext.Dispose();

    [Test]
    public async Task AddAsync_DuplicateRoomAndStudent_ThrowsConcurrencyConflictException()
    {
        var first = RoomReview.Create("rev-1", "room-1", "student-1", 5, "Great", FixedNow);
        var duplicate = RoomReview.Create("rev-2", "room-1", "student-1", 4, "Again", FixedNow.AddMinutes(1));

        await _repository.AddAsync(first);

        Assert.ThrowsAsync<ConcurrencyConflictException>(async () =>
            await _repository.AddAsync(duplicate));
    }

    [Test]
    public async Task UpdateAsync_ValidAndStaleVersion_EnforcesOptimisticConcurrency()
    {
        var review = RoomReview.Create("rev-1", "room-1", "student-1", 3, "Ok", FixedNow);
        await _repository.AddAsync(review);

        review.Update(5, "Updated", FixedNow.AddMinutes(10));
        await _repository.UpdateAsync(review);

        var reloaded = await _repository.GetByIdAsync("rev-1");
        Assert.Multiple(() =>
        {
            Assert.That(reloaded, Is.Not.Null);
            Assert.That(reloaded!.Rating, Is.EqualTo(5));
            Assert.That(reloaded.Comment, Is.EqualTo("Updated"));
            Assert.That(reloaded.Version, Is.EqualTo(2));
        });

        // Stale version (1) must fail.
        Assert.ThrowsAsync<ConcurrencyConflictException>(async () =>
            await _repository.UpdateAsync(review));
    }

    [Test]
    public async Task GetSummaryAndListByRoomAsync_ReturnsNewestFirstAndAccurateBreakdown()
    {
        await _repository.AddAsync(RoomReview.Create("rev-1", "room-1", "student-1", 5, "First", FixedNow));
        await _repository.AddAsync(RoomReview.Create("rev-2", "room-1", "student-2", 3, "Second", FixedNow.AddMinutes(5)));

        var summary = await _repository.GetSummaryByRoomIdAsync("room-1");
        var page = await _repository.ListByRoomAsync("room-1", pageNumber: 1, pageSize: 10);

        Assert.Multiple(() =>
        {
            Assert.That(summary.TotalReviews, Is.EqualTo(2));
            Assert.That(summary.AverageRating, Is.EqualTo(4.0));
            Assert.That(summary.Breakdown.FiveStars, Is.EqualTo(1));
            Assert.That(summary.Breakdown.ThreeStars, Is.EqualTo(1));
            Assert.That(summary.Tier, Is.EqualTo(RatingTier.High));

            Assert.That(page.TotalCount, Is.EqualTo(2));
            Assert.That(page.Items[0].Id, Is.EqualTo("rev-2")); // newest first
            Assert.That(page.Items[0].StudentName, Is.EqualTo("Student Two"));
            Assert.That(page.Items[1].Id, Is.EqualTo("rev-1"));
        });
    }

    [Test]
    public async Task DeleteAsync_ScopedByStudentId_DoesNotDeleteOtherStudentReview()
    {
        await _repository.AddAsync(RoomReview.Create("rev-1", "room-1", "student-1", 4, "Mine", FixedNow));

        await _repository.DeleteAsync("rev-1", "student-2");
        Assert.That(await _repository.GetByIdAsync("rev-1"), Is.Not.Null);

        await _repository.DeleteAsync("rev-1", "student-1");
        Assert.That(await _repository.GetByIdAsync("rev-1"), Is.Null);
    }

    [Test]
    public async Task ListByRoomAsync_EqualTimestamps_OrdersByIdDescending()
    {
        await _repository.AddAsync(RoomReview.Create("rev-a", "room-1", "student-1", 4, "A", FixedNow));
        await _repository.AddAsync(RoomReview.Create("rev-b", "room-1", "student-2", 5, "B", FixedNow));

        var page = await _repository.ListByRoomAsync("room-1", pageNumber: 1, pageSize: 10);

        Assert.That(page.Items.Select(x => x.Id), Is.EqualTo(new[] { "rev-b", "rev-a" }));
    }

    [Test]
    public async Task ListByRoomAsync_MultiplePages_ReturnsCorrectSlicesAndEmptyBeyondLastPage()
    {
        InsertUser("student-3", "student3@ictu.edu.vn", "Student Three", UserRole.Student);
        await _repository.AddAsync(RoomReview.Create("rev-1", "room-1", "student-1", 3, "First", FixedNow));
        await _repository.AddAsync(RoomReview.Create("rev-2", "room-1", "student-2", 4, "Second", FixedNow.AddMinutes(1)));
        await _repository.AddAsync(RoomReview.Create("rev-3", "room-1", "student-3", 5, "Third", FixedNow.AddMinutes(2)));

        var page1 = await _repository.ListByRoomAsync("room-1", pageNumber: 1, pageSize: 2);
        var page2 = await _repository.ListByRoomAsync("room-1", pageNumber: 2, pageSize: 2);
        var page3 = await _repository.ListByRoomAsync("room-1", pageNumber: 3, pageSize: 2);

        Assert.Multiple(() =>
        {
            Assert.That(page1.TotalCount, Is.EqualTo(3));
            Assert.That(page1.Items.Select(x => x.Id), Is.EqualTo(new[] { "rev-3", "rev-2" }));

            Assert.That(page2.TotalCount, Is.EqualTo(3));
            Assert.That(page2.Items.Select(x => x.Id), Is.EqualTo(new[] { "rev-1" }));

            Assert.That(page3.TotalCount, Is.EqualTo(3));
            Assert.That(page3.Items, Is.Empty);
        });
    }

    [Test]
    public async Task GetSummaryByRoomIdAsync_AfterUpdateAndDelete_RecalculatesAndResetsToEmpty()
    {
        var rev1 = RoomReview.Create("rev-1", "room-1", "student-1", 5, "Great", FixedNow);
        var rev2 = RoomReview.Create("rev-2", "room-1", "student-2", 3, "Okay", FixedNow.AddMinutes(1));
        await _repository.AddAsync(rev1);
        await _repository.AddAsync(rev2);

        var initial = await _repository.GetSummaryByRoomIdAsync("room-1");
        Assert.Multiple(() =>
        {
            Assert.That(initial.AverageRating, Is.EqualTo(4.0));
            Assert.That(initial.Tier, Is.EqualTo(RatingTier.High));
        });

        rev1.Update(1, "Changed mind", FixedNow.AddMinutes(10));
        await _repository.UpdateAsync(rev1);

        var afterUpdate = await _repository.GetSummaryByRoomIdAsync("room-1");
        Assert.Multiple(() =>
        {
            Assert.That(afterUpdate.AverageRating, Is.EqualTo(2.0));
            Assert.That(afterUpdate.TotalReviews, Is.EqualTo(2));
            Assert.That(afterUpdate.Breakdown.FiveStars, Is.Zero);
            Assert.That(afterUpdate.Breakdown.OneStar, Is.EqualTo(1));
            Assert.That(afterUpdate.Tier, Is.EqualTo(RatingTier.Low));
        });

        await _repository.DeleteAsync("rev-1", "student-1");
        await _repository.DeleteAsync("rev-2", "student-2");

        var afterDeleteAll = await _repository.GetSummaryByRoomIdAsync("room-1");
        Assert.Multiple(() =>
        {
            Assert.That(afterDeleteAll.AverageRating, Is.Null);
            Assert.That(afterDeleteAll.TotalReviews, Is.Zero);
            Assert.That(afterDeleteAll.Tier, Is.EqualTo(RatingTier.Unrated));
        });
    }

    [Test]
    public async Task GetSummaryByRoomIdAsync_MultipleRooms_IsolatesPerRoom()
    {
        InsertRoom("room-2", "landlord-1");
        await _repository.AddAsync(RoomReview.Create("rev-1", "room-1", "student-1", 5, "Room 1", FixedNow));
        await _repository.AddAsync(RoomReview.Create("rev-2", "room-2", "student-1", 1, "Room 2", FixedNow));

        var summary1 = await _repository.GetSummaryByRoomIdAsync("room-1");
        var summary2 = await _repository.GetSummaryByRoomIdAsync("room-2");

        Assert.Multiple(() =>
        {
            Assert.That(summary1.AverageRating, Is.EqualTo(5.0));
            Assert.That(summary1.TotalReviews, Is.EqualTo(1));
            Assert.That(summary2.AverageRating, Is.EqualTo(1.0));
            Assert.That(summary2.TotalReviews, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task DeleteRoom_CascadesToRoomReviews()
    {
        await _repository.AddAsync(RoomReview.Create("rev-1", "room-1", "student-1", 4, "Cascade test", FixedNow));

        using (var lease = SqliteConnectionLease.Acquire(_dbContext))
        using (var cmd = lease.CreateCommand())
        {
            cmd.CommandText = "DELETE FROM Rooms WHERE Id = 'room-1';";
            cmd.ExecuteNonQuery();
        }

        Assert.That(await _repository.GetByIdAsync("rev-1"), Is.Null);
    }

    private void InsertUser(string id, string email, string fullName, UserRole role)
    {
        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        using var cmd = lease.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Users (Id, Email, NormalizedEmail, FullName, Role, AuthProvider, IsVerified, FailedLoginCount, CreatedAtUtc, UpdatedAtUtc)
            VALUES (@id, @email, @norm, @name, @role, 'Local', 1, 0, @now, @now);
            """;
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@email", email);
        cmd.Parameters.AddWithValue("@norm", email.ToUpperInvariant());
        cmd.Parameters.AddWithValue("@name", fullName);
        cmd.Parameters.AddWithValue("@role", role.ToString());
        cmd.Parameters.AddWithValue("@now", FixedNow.ToString("O"));
        cmd.ExecuteNonQuery();
    }

    private void InsertRoom(string id, string landlordId)
    {
        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        using var cmd = lease.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Rooms (
                Id, LandlordId, Title, RoomType, MonthlyRentVnd, DepositVnd, AreaM2,
                AddressLine, Ward, District, Latitude, Longitude, Status,
                NeedsReReview, IsSafetyVerified, LastUpdatedAtUtc, CreatedAtUtc, Version
            ) VALUES (
                @id, @landlordId, 'Room 1', 'BoardingRoom', 1500000, 1500000, 20,
                '123 Quyet Thang', 'Quyet Thang', 'Thai Nguyen', 21.585, 105.806, 'Available',
                0, 0, @now, @now, 1
            );
            """;
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@landlordId", landlordId);
        cmd.Parameters.AddWithValue("@now", FixedNow.ToString("O"));
        cmd.ExecuteNonQuery();
    }
}
