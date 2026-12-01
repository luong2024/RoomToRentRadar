using RoomToRentRadar.Datastore.Sqlite.Configurations;
using RoomToRentRadar.Datastore.Sqlite.Context;
using RoomToRentRadar.Datastore.Sqlite.Repositories;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadarUnitTests.Infrastructure;

/// <summary>
/// US06 / T06.1 / ERD §4.9: SQLite storage of <c>Favourites</c>, idempotent insert/delete,
/// 200-item cap, newest-first ordering, and live room price/status projection.
/// </summary>
[TestFixture]
public class SqliteFavouriteRepositoryTests
{
    private static readonly SqliteSettings InMemorySettings = new() { ConnectionString = "Data Source=:memory:" };
    private static readonly DateTime FixedNow = new(2026, 11, 30, 8, 0, 0, DateTimeKind.Utc);

    private SqliteDbContext _dbContext = null!;
    private IFavouriteRepository _repository = null!;

    [SetUp]
    public void SetUp()
    {
        _dbContext = new SqliteDbContext(InMemorySettings);
        InsertUser("student-1", "student1@ictu.edu.vn", UserRole.Student);
        InsertUser("student-2", "student2@ictu.edu.vn", UserRole.Student);
        InsertUser("landlord-1", "landlord1@example.com", UserRole.Landlord);
        _repository = new SqliteFavouriteRepository(_dbContext);
    }

    [TearDown]
    public void TearDown() => _dbContext.Dispose();

    [Test]
    public async Task AddIdempotentAsync_NewAndDuplicate_ReturnsAddedThenAlreadyExists()
    {
        InsertRoom("room-1", ListingStatus.Available, rentVnd: 1_500_000);

        var first = await _repository.AddIdempotentAsync(
            new Favourite("student-1", "room-1", FixedNow),
            Favourite.MaxFavouritesPerUser);
        var second = await _repository.AddIdempotentAsync(
            new Favourite("student-1", "room-1", FixedNow.AddMinutes(5)),
            Favourite.MaxFavouritesPerUser);

        Assert.Multiple(() =>
        {
            Assert.That(first, Is.EqualTo(FavouriteAddOutcome.Added));
            Assert.That(second, Is.EqualTo(FavouriteAddOutcome.AlreadyExists));
        });
    }

    [Test]
    public async Task AddIdempotentAsync_AtLimit_RejectsNewRoomButAllowsExistingDuplicate()
    {
        InsertRoom("room-1", ListingStatus.Available);
        InsertRoom("room-2", ListingStatus.Available);
        InsertRoom("room-3", ListingStatus.Available);

        const int testLimit = 2;
        await _repository.AddIdempotentAsync(new Favourite("student-1", "room-1", FixedNow), testLimit);
        await _repository.AddIdempotentAsync(new Favourite("student-1", "room-2", FixedNow.AddSeconds(1)), testLimit);

        var duplicateAtLimit = await _repository.AddIdempotentAsync(
            new Favourite("student-1", "room-1", FixedNow.AddSeconds(2)), testLimit);
        var overLimit = await _repository.AddIdempotentAsync(
            new Favourite("student-1", "room-3", FixedNow.AddSeconds(3)), testLimit);

        Assert.Multiple(() =>
        {
            Assert.That(duplicateAtLimit, Is.EqualTo(FavouriteAddOutcome.AlreadyExists));
            Assert.That(overLimit, Is.EqualTo(FavouriteAddOutcome.LimitExceeded));
        });
    }

    [Test]
    public async Task RemoveAsync_ScopedToUser_DoesNotAffectOtherUsers()
    {
        InsertRoom("room-1", ListingStatus.Available);
        await _repository.AddIdempotentAsync(new Favourite("student-1", "room-1", FixedNow), Favourite.MaxFavouritesPerUser);
        await _repository.AddIdempotentAsync(new Favourite("student-2", "room-1", FixedNow), Favourite.MaxFavouritesPerUser);

        await _repository.RemoveAsync("student-1", "room-1");
        await _repository.RemoveAsync("student-1", "room-1"); // idempotent repeat

        var page1 = await _repository.ListByUserAsync("student-1", 1, 20);
        var page2 = await _repository.ListByUserAsync("student-2", 1, 20);

        Assert.Multiple(() =>
        {
            Assert.That(page1.TotalCount, Is.Zero);
            Assert.That(page2.TotalCount, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task ListByUserAsync_OrdersNewestFirst_ReflectsLiveRentAndStatus_AndPicksLowestSortOrderCover()
    {
        InsertRoom("room-old", ListingStatus.Available, rentVnd: 1_500_000, furnishing: Furnishing.Unfurnished);
        InsertRoom("room-rented", ListingStatus.Rented, rentVnd: 2_200_000, furnishing: Furnishing.Full);
        InsertRoom("room-hidden", ListingStatus.PendingReview, rentVnd: 3_000_000);

        InsertPhoto("p-2", "room-old", sortOrder: 2, thumbPath: "rooms/old/thumb2.jpg");
        InsertPhoto("p-1", "room-old", sortOrder: 0, thumbPath: "rooms/old/thumb0.jpg");
        InsertPhoto("p-pano", "room-old", sortOrder: 0, kind: PhotoKind.Panorama, thumbPath: "rooms/old/pano.jpg");

        await _repository.AddIdempotentAsync(
            new Favourite("student-1", "room-old", FixedNow), Favourite.MaxFavouritesPerUser);
        await _repository.AddIdempotentAsync(
            new Favourite("student-1", "room-rented", FixedNow.AddMinutes(10)), Favourite.MaxFavouritesPerUser);
        await _repository.AddIdempotentAsync(
            new Favourite("student-1", "room-hidden", FixedNow.AddMinutes(20)), Favourite.MaxFavouritesPerUser);

        var page = await _repository.ListByUserAsync("student-1", 1, 20);

        Assert.That(page.TotalCount, Is.EqualTo(3));
        Assert.That(page.Items, Has.Count.EqualTo(3));

        Assert.Multiple(() =>
        {
            Assert.That(page.Items[0].RoomId, Is.EqualTo("room-hidden"));
            Assert.That(page.Items[0].Status, Is.EqualTo(ListingStatus.PendingReview));

            Assert.That(page.Items[1].RoomId, Is.EqualTo("room-rented"));
            Assert.That(page.Items[1].Status, Is.EqualTo(ListingStatus.Rented));
            Assert.That(page.Items[1].MonthlyRentVnd, Is.EqualTo(2_200_000L));
            Assert.That(page.Items[1].Furnishing, Is.EqualTo(Furnishing.Full));

            Assert.That(page.Items[2].RoomId, Is.EqualTo("room-old"));
            Assert.That(page.Items[2].CoverThumbPath, Is.EqualTo("rooms/old/thumb0.jpg"));
        });
    }

    [Test]
    public async Task DeleteUser_CascadesToFavourites()
    {
        InsertRoom("room-1", ListingStatus.Available);
        await _repository.AddIdempotentAsync(new Favourite("student-1", "room-1", FixedNow), Favourite.MaxFavouritesPerUser);

        using (var lease = SqliteConnectionLease.Acquire(_dbContext))
        {
            await using var cmd = lease.CreateCommand();
            cmd.CommandText = "DELETE FROM Users WHERE Id = 'student-1';";
            await cmd.ExecuteNonQueryAsync();
        }

        var remaining = await _repository.ListByUserAsync("student-1", 1, 20);
        Assert.That(remaining.TotalCount, Is.Zero);
    }

    [Test]
    public async Task ListByUserAsync_LargePageNumber_DoesNotOverflowOffsetAndReturnsEmptyPage()
    {
        InsertRoom("room-1", ListingStatus.Available);
        await _repository.AddIdempotentAsync(new Favourite("student-1", "room-1", FixedNow), Favourite.MaxFavouritesPerUser);

        var page = await _repository.ListByUserAsync("student-1", pageNumber: int.MaxValue, pageSize: 20);

        Assert.Multiple(() =>
        {
            Assert.That(page.TotalCount, Is.EqualTo(1));
            Assert.That(page.PageNumber, Is.EqualTo(int.MaxValue));
            Assert.That(page.Items, Is.Empty);
        });
    }

    private void InsertUser(string id, string email, UserRole role)
    {
        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        using var cmd = lease.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Users (
                Id, Email, NormalizedEmail, FullName, Role, AuthProvider,
                IsVerified, FailedLoginCount, CreatedAtUtc, UpdatedAtUtc, Version
            ) VALUES (
                @id, @email, @norm, 'Test User', @role, 'Local',
                1, 0, @now, @now, 1
            );
            """;
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@email", email);
        cmd.Parameters.AddWithValue("@norm", email.ToUpperInvariant());
        cmd.Parameters.AddWithValue("@role", role.ToString());
        cmd.Parameters.AddWithValue("@now", FixedNow.ToString("O"));
        cmd.ExecuteNonQuery();
    }

    private void InsertRoom(
        string id,
        ListingStatus status,
        long rentVnd = 1_800_000,
        Furnishing? furnishing = null)
    {
        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        using var cmd = lease.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Rooms (
                Id, LandlordId, Title, RoomType, MonthlyRentVnd, DepositVnd, AreaM2, Furnishing,
                AddressLine, Ward, District, Latitude, Longitude,
                Status, NeedsReReview, IsSafetyVerified, VerifiedAtUtc, PublishedAtUtc,
                LastUpdatedAtUtc, CreatedAtUtc, Version
            ) VALUES (
                @id, 'landlord-1', @title, 'BoardingRoom', @rent, @rent, 20.0, @furnishing,
                'Tân Thịnh', 'Tân Thịnh', 'TP. Thái Nguyên', 21.5851, 105.8066,
                @status, 0, 1, @now, @now,
                @now, @now, 1
            );
            """;
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@title", $"Phòng {id} gần ICTU");
        cmd.Parameters.AddWithValue("@rent", rentVnd);
        cmd.Parameters.AddWithValue("@furnishing", (object?)furnishing?.ToString() ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@status", status.ToString());
        cmd.Parameters.AddWithValue("@now", FixedNow.ToString("O"));
        cmd.ExecuteNonQuery();
    }

    private void InsertPhoto(
        string id,
        string roomId,
        int sortOrder,
        string thumbPath,
        PhotoKind kind = PhotoKind.Standard)
    {
        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        using var cmd = lease.CreateCommand();
        cmd.CommandText = """
            INSERT INTO RoomPhotos (
                Id, RoomId, UploadedByUserId, Kind, ContentType, SizeBytes, Width, Height,
                OriginalPath, MediumPath, ThumbPath, SortOrder, CreatedAtUtc, AttachedAtUtc
            ) VALUES (
                @id, @roomId, 'landlord-1', @kind, 'image/jpeg', 102400, 1280, 720,
                @thumb, @thumb, @thumb, @sortOrder, @now, @now
            );
            """;
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@roomId", roomId);
        cmd.Parameters.AddWithValue("@kind", kind.ToString());
        cmd.Parameters.AddWithValue("@thumb", thumbPath);
        cmd.Parameters.AddWithValue("@sortOrder", sortOrder);
        cmd.Parameters.AddWithValue("@now", FixedNow.ToString("O"));
        cmd.ExecuteNonQuery();
    }
}
