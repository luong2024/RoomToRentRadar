using RoomToRentRadar.Datastore.Sqlite.Configurations;
using RoomToRentRadar.Datastore.Sqlite.Context;
using RoomToRentRadar.Datastore.Sqlite.Repositories;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadarUnitTests.Infrastructure;

/// <summary>
/// US14 / T14.1 / ERD §4.16–4.17: SQLite persistence for conversations, atomic get-or-create,
/// participant anti-IDOR scoping, unread counting, and monotonic read watermarks.
/// </summary>
[TestFixture]
public class SqliteConversationRepositoryTests
{
    private static readonly SqliteSettings InMemorySettings = new() { ConnectionString = "Data Source=:memory:" };
    private static readonly DateTime FixedNow = new(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);

    private SqliteDbContext _dbContext = null!;
    private IConversationRepository _conversationRepo = null!;
    private IMessageRepository _messageRepo = null!;

    [SetUp]
    public void SetUp()
    {
        _dbContext = new SqliteDbContext(InMemorySettings);
        InsertUser("student-1", "s1@ictu.edu.vn", "Sinh Viên Một", UserRole.Student);
        InsertUser("student-2", "s2@ictu.edu.vn", "Sinh Viên Hai", UserRole.Student);
        InsertUser("landlord-1", "l1@example.com", "Chủ Trọ Một", UserRole.Landlord);
        InsertUser("admin-1", "admin@example.com", "Quản Trị", UserRole.Admin);
        InsertRoom("room-1", "landlord-1", ListingStatus.Available, 2_000_000);
        InsertRoom("room-2", "landlord-1", ListingStatus.Available, 2_500_000);
        InsertPhoto("photo-1", "room-1", 0, "rooms/2026/12/p1/thumb.jpg");

        _conversationRepo = new SqliteConversationRepository(_dbContext);
        _messageRepo = new SqliteMessageRepository(_dbContext);
    }

    [TearDown]
    public void TearDown() => _dbContext.Dispose();

    [Test]
    public async Task GetOrCreateAsync_SameRoomAndStudent_ReturnsExistingOnSecondCall()
    {
        var firstAttempt = Conversation.Create("room-1", "student-1", "landlord-1", FixedNow);
        var secondAttempt = Conversation.Create("room-1", "student-1", "landlord-1", FixedNow.AddMinutes(5));

        var first = await _conversationRepo.GetOrCreateAsync(firstAttempt);
        var second = await _conversationRepo.GetOrCreateAsync(secondAttempt);

        Assert.Multiple(() =>
        {
            Assert.That(first.Created, Is.True);
            Assert.That(first.Conversation.Id, Is.EqualTo(firstAttempt.Id));
            Assert.That(second.Created, Is.False);
            Assert.That(second.Conversation.Id, Is.EqualTo(firstAttempt.Id));
        });
    }

    [Test]
    public async Task GetByIdForParticipantAsync_NonParticipantOrAdmin_ReturnsNull()
    {
        var conv = Conversation.Create("room-1", "student-1", "landlord-1", FixedNow);
        await _conversationRepo.GetOrCreateAsync(conv);

        var forStudent = await _conversationRepo.GetByIdForParticipantAsync(conv.Id, "student-1");
        var forLandlord = await _conversationRepo.GetByIdForParticipantAsync(conv.Id, "landlord-1");
        var forOtherStudent = await _conversationRepo.GetByIdForParticipantAsync(conv.Id, "student-2");
        var forAdmin = await _conversationRepo.GetByIdForParticipantAsync(conv.Id, "admin-1");

        Assert.Multiple(() =>
        {
            Assert.That(forStudent, Is.Not.Null);
            Assert.That(forLandlord, Is.Not.Null);
            Assert.That(forOtherStudent, Is.Null);
            Assert.That(forAdmin, Is.Null);
        });
    }

    [Test]
    public async Task UnreadCount_AndUpsertLastReadAtAsync_TrackMessagesAfterWatermark()
    {
        var conv = Conversation.Create("room-1", "student-1", "landlord-1", FixedNow);
        await _conversationRepo.GetOrCreateAsync(conv);

        await _messageRepo.AddIdempotentAsync(
            Message.Create(conv.Id, "student-1", Guid.NewGuid().ToString("D"), "Em hỏi phòng", FixedNow.AddSeconds(10)));
        await _messageRepo.AddIdempotentAsync(
            Message.Create(conv.Id, "student-1", Guid.NewGuid().ToString("D"), "Còn trống không ạ?", FixedNow.AddSeconds(20)));
        await _conversationRepo.UpdateLastMessageAsync(conv.Id, "Còn trống không ạ?", FixedNow.AddSeconds(20));

        var landlordBeforeRead = await _conversationRepo.GetSummaryForParticipantAsync(conv.Id, "landlord-1");
        var studentSummary = await _conversationRepo.GetSummaryForParticipantAsync(conv.Id, "student-1");

        Assert.Multiple(() =>
        {
            Assert.That(landlordBeforeRead, Is.Not.Null);
            Assert.That(landlordBeforeRead!.UnreadCount, Is.EqualTo(2));
            Assert.That(landlordBeforeRead.OtherPartyId, Is.EqualTo("student-1"));
            Assert.That(landlordBeforeRead.OtherPartyDisplayName, Is.EqualTo("Sinh Viên Một"));
            Assert.That(landlordBeforeRead.RoomCoverThumbPath, Is.EqualTo("rooms/2026/12/p1/thumb.jpg"));
            Assert.That(studentSummary!.UnreadCount, Is.EqualTo(0));
            Assert.That(studentSummary.OtherPartyId, Is.EqualTo("landlord-1"));
            Assert.That(studentSummary.OtherPartyDisplayName, Is.EqualTo("Chủ Trọ Một"));
        });

        // Mark read up to t+15s -> 1 unread remains (t+20s)
        var effectiveFirst = await _conversationRepo.UpsertLastReadAtAsync(conv.Id, "landlord-1", FixedNow.AddSeconds(15));
        // Attempting an older timestamp must not rewind watermark
        var effectiveBackwards = await _conversationRepo.UpsertLastReadAtAsync(conv.Id, "landlord-1", FixedNow.AddSeconds(5));
        var landlordMid = await _conversationRepo.GetSummaryForParticipantAsync(conv.Id, "landlord-1");

        // Mark read up to t+25s -> 0 unread
        await _conversationRepo.UpsertLastReadAtAsync(conv.Id, "landlord-1", FixedNow.AddSeconds(25));
        var landlordAfterRead = await _conversationRepo.GetSummaryForParticipantAsync(conv.Id, "landlord-1");

        Assert.Multiple(() =>
        {
            Assert.That(effectiveFirst, Is.EqualTo(FixedNow.AddSeconds(15)));
            Assert.That(effectiveBackwards, Is.EqualTo(FixedNow.AddSeconds(15)));
            Assert.That(landlordMid!.UnreadCount, Is.EqualTo(1));
            Assert.That(landlordAfterRead!.UnreadCount, Is.EqualTo(0));
        });
    }

    [Test]
    public async Task ListByParticipantAsync_OrdersByLastActivityDescending()
    {
        var c1 = Conversation.Create("room-1", "student-1", "landlord-1", FixedNow);
        var c2 = Conversation.Create("room-2", "student-1", "landlord-1", FixedNow.AddMinutes(1));
        await _conversationRepo.GetOrCreateAsync(c1);
        await _conversationRepo.GetOrCreateAsync(c2);

        // New message on c1 makes c1 more recent than c2
        await _conversationRepo.UpdateLastMessageAsync(c1.Id, "Tin mới nhất", FixedNow.AddMinutes(10));

        var page = await _conversationRepo.ListByParticipantAsync("student-1", 1, 20);

        Assert.Multiple(() =>
        {
            Assert.That(page.TotalCount, Is.EqualTo(2));
            Assert.That(page.Items.Select(x => x.ConversationId), Is.EqualTo(new[] { c1.Id, c2.Id }));
        });
    }

    private void InsertUser(string id, string email, string fullName, UserRole role)
    {
        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        using var cmd = lease.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Users (
                Id, Email, NormalizedEmail, FullName, Role, AuthProvider,
                IsVerified, FailedLoginCount, CreatedAtUtc, UpdatedAtUtc, Version
            ) VALUES (
                @id, @email, @norm, @fullName, @role, 'Local',
                1, 0, @now, @now, 1
            );
            """;
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@email", email);
        cmd.Parameters.AddWithValue("@norm", email.ToUpperInvariant());
        cmd.Parameters.AddWithValue("@fullName", fullName);
        cmd.Parameters.AddWithValue("@role", role.ToString());
        cmd.Parameters.AddWithValue("@now", FixedNow.ToString("O"));
        cmd.ExecuteNonQuery();
    }

    private void InsertRoom(string id, string landlordId, ListingStatus status, long rentVnd)
    {
        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        using var cmd = lease.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Rooms (
                Id, LandlordId, Title, RoomType, MonthlyRentVnd, DepositVnd, AreaM2,
                AddressLine, Ward, District, Latitude, Longitude,
                Status, NeedsReReview, IsSafetyVerified, VerifiedAtUtc, PublishedAtUtc,
                LastUpdatedAtUtc, CreatedAtUtc, Version
            ) VALUES (
                @id, @landlordId, @title, 'BoardingRoom', @rent, @rent, 20.0,
                'Tân Thịnh', 'Tân Thịnh', 'TP. Thái Nguyên', 21.5851, 105.8066,
                @status, 0, 1, @now, @now,
                @now, @now, 1
            );
            """;
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@landlordId", landlordId);
        cmd.Parameters.AddWithValue("@title", $"Phòng {id}");
        cmd.Parameters.AddWithValue("@rent", rentVnd);
        cmd.Parameters.AddWithValue("@status", status.ToString());
        cmd.Parameters.AddWithValue("@now", FixedNow.ToString("O"));
        cmd.ExecuteNonQuery();
    }

    private void InsertPhoto(string id, string roomId, int sortOrder, string thumbPath)
    {
        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        using var cmd = lease.CreateCommand();
        cmd.CommandText = """
            INSERT INTO RoomPhotos (
                Id, RoomId, UploadedByUserId, Kind, ContentType, SizeBytes, Width, Height,
                OriginalPath, MediumPath, ThumbPath, SortOrder, CreatedAtUtc, AttachedAtUtc
            ) VALUES (
                @id, @roomId, 'landlord-1', 'Standard', 'image/jpeg', 102400, 1280, 720,
                @thumb, @thumb, @thumb, @sortOrder, @now, @now
            );
            """;
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@roomId", roomId);
        cmd.Parameters.AddWithValue("@thumb", thumbPath);
        cmd.Parameters.AddWithValue("@sortOrder", sortOrder);
        cmd.Parameters.AddWithValue("@now", FixedNow.ToString("O"));
        cmd.ExecuteNonQuery();
    }
}
