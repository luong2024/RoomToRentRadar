using RoomToRentRadar.Datastore.Sqlite.Configurations;
using RoomToRentRadar.Datastore.Sqlite.Context;
using RoomToRentRadar.Datastore.Sqlite.Repositories;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadarUnitTests.Infrastructure;

/// <summary>
/// US14 / T14.1 / ERD §4.18: SQLite persistence for messages, idempotency by <c>(SenderId, ClientMessageId)</c>,
/// and keyset paging newest-first with deterministic tie-breaking.
/// </summary>
[TestFixture]
public class SqliteMessageRepositoryTests
{
    private static readonly SqliteSettings InMemorySettings = new() { ConnectionString = "Data Source=:memory:" };
    private static readonly DateTime FixedNow = new(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);

    private SqliteDbContext _dbContext = null!;
    private IConversationRepository _conversationRepo = null!;
    private IMessageRepository _messageRepo = null!;
    private string _conversationId = null!;

    [SetUp]
    public async Task SetUp()
    {
        _dbContext = new SqliteDbContext(InMemorySettings);
        InsertUser("student-1", "s1@ictu.edu.vn", UserRole.Student);
        InsertUser("landlord-1", "l1@example.com", UserRole.Landlord);
        InsertRoom("room-1", "landlord-1");

        _conversationRepo = new SqliteConversationRepository(_dbContext);
        _messageRepo = new SqliteMessageRepository(_dbContext);

        var conv = Conversation.Create("room-1", "student-1", "landlord-1", FixedNow);
        await _conversationRepo.GetOrCreateAsync(conv);
        _conversationId = conv.Id;
    }

    [TearDown]
    public void TearDown() => _dbContext.Dispose();

    [Test]
    public async Task AddIdempotentAsync_DuplicateClientMessageId_ReturnsExistingMessage()
    {
        var clientId = Guid.NewGuid().ToString("D");
        var first = Message.Create(_conversationId, "student-1", clientId, "Xin chào", FixedNow);
        var retry = Message.Create(_conversationId, "student-1", clientId, "Xin chào", FixedNow.AddSeconds(30));

        var res1 = await _messageRepo.AddIdempotentAsync(first);
        var res2 = await _messageRepo.AddIdempotentAsync(retry);

        Assert.Multiple(() =>
        {
            Assert.That(res1.Inserted, Is.True);
            Assert.That(res1.Message.Id, Is.EqualTo(first.Id));
            Assert.That(res2.Inserted, Is.False);
            Assert.That(res2.Message.Id, Is.EqualTo(first.Id));
            Assert.That(res2.Message.SentAtUtc, Is.EqualTo(FixedNow));
        });
    }

    [Test]
    public async Task ListPageAsync_KeysetPagingOrdersNewestFirstWithoutSkipsOrDuplicates()
    {
        // Include two messages with identical SentAtUtc to test tie-breaking by Id DESC.
        var m1 = Message.Reconstitute("00000000000000000000000000000001", _conversationId, "student-1", Guid.NewGuid().ToString("D"), "M1", FixedNow.AddSeconds(1));
        var m2 = Message.Reconstitute("00000000000000000000000000000002", _conversationId, "landlord-1", Guid.NewGuid().ToString("D"), "M2-tie-a", FixedNow.AddSeconds(2));
        var m3 = Message.Reconstitute("00000000000000000000000000000003", _conversationId, "student-1", Guid.NewGuid().ToString("D"), "M3-tie-b", FixedNow.AddSeconds(2));
        var m4 = Message.Reconstitute("00000000000000000000000000000004", _conversationId, "landlord-1", Guid.NewGuid().ToString("D"), "M4", FixedNow.AddSeconds(3));

        foreach (var m in new[] { m1, m2, m3, m4 })
        {
            await _messageRepo.AddIdempotentAsync(m);
        }

        var page1 = await _messageRepo.ListPageAsync(_conversationId, null, null, 2);
        Assert.That(page1.Select(m => m.Id), Is.EqualTo(new[] { m4.Id, m3.Id }));

        var cursor = page1[^1];
        var page2 = await _messageRepo.ListPageAsync(_conversationId, cursor.SentAtUtc, cursor.Id, 2);
        Assert.That(page2.Select(m => m.Id), Is.EqualTo(new[] { m2.Id, m1.Id }));

        var cursor2 = page2[^1];
        var page3 = await _messageRepo.ListPageAsync(_conversationId, cursor2.SentAtUtc, cursor2.Id, 2);
        Assert.That(page3, Is.Empty);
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

    private void InsertRoom(string id, string landlordId)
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
                @id, @landlordId, 'Phòng 1', 'BoardingRoom', 1800000, 1800000, 20.0,
                'Tân Thịnh', 'Tân Thịnh', 'TP. Thái Nguyên', 21.5851, 105.8066,
                'Available', 0, 1, @now, @now,
                @now, @now, 1
            );
            """;
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@landlordId", landlordId);
        cmd.Parameters.AddWithValue("@now", FixedNow.ToString("O"));
        cmd.ExecuteNonQuery();
    }
}
