using RoomToRentRadar.Datastore.Sqlite.Configurations;
using RoomToRentRadar.Datastore.Sqlite.Context;
using RoomToRentRadar.Datastore.Sqlite.Repositories;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadarUnitTests.Infrastructure;

/// <summary>
/// US14 / T14.4 / ERD §4.18: SQLite persistence tests for <see cref="SqliteMessageRepository"/>
/// covering atomic <c>(SenderId, ClientMessageId)</c> idempotency and keyset paging newest-first.
/// </summary>
[TestFixture]
public class SqliteMessageRepositoryTests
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
        InsertUser("landlord-1", "l1@example.com", "Chủ Trọ Một", UserRole.Landlord);
        InsertRoom("room-1", "landlord-1");

        _conversationRepo = new SqliteConversationRepository(_dbContext);
        _messageRepo = new SqliteMessageRepository(_dbContext);
    }

    [TearDown]
    public void TearDown() => _dbContext.Dispose();

    [Test]
    public async Task AddIdempotentAsync_SameSenderAndClientMessageId_ReturnsExistingMessageWithoutOverwrite()
    {
        var conv = Conversation.Create("room-1", "student-1", "landlord-1", FixedNow);
        await _conversationRepo.GetOrCreateAsync(conv);

        var clientMsgId = Guid.NewGuid().ToString("D");
        var first = Message.Create(conv.Id, "student-1", clientMsgId, "Tin gốc ban đầu", FixedNow);
        var retry = Message.Create(conv.Id, "student-1", clientMsgId, "Tin thử gửi lại", FixedNow.AddSeconds(5));

        var res1 = await _messageRepo.AddIdempotentAsync(first);
        var res2 = await _messageRepo.AddIdempotentAsync(retry);

        Assert.Multiple(() =>
        {
            Assert.That(res1.Inserted, Is.True);
            Assert.That(res2.Inserted, Is.False);
            Assert.That(res2.Message.Id, Is.EqualTo(first.Id));
            Assert.That(res2.Message.Body, Is.EqualTo("Tin gốc ban đầu"));
        });
    }

    [Test]
    public async Task ListPageAsync_NewestFirstWithTieBreaking_PaginatesWithoutDuplicatesOrSkips()
    {
        var conv = Conversation.Create("room-1", "student-1", "landlord-1", FixedNow);
        await _conversationRepo.GetOrCreateAsync(conv);

        var sameInstant = FixedNow.AddMinutes(5);
        var m1 = Message.Reconstitute("msg-1", conv.Id, "student-1", Guid.NewGuid().ToString("D"), "Oldest", FixedNow.AddMinutes(1));
        var m2 = Message.Reconstitute("msg-a", conv.Id, "landlord-1", Guid.NewGuid().ToString("D"), "Tie A", sameInstant);
        var m3 = Message.Reconstitute("msg-b", conv.Id, "student-1", Guid.NewGuid().ToString("D"), "Tie B", sameInstant);
        var m4 = Message.Reconstitute("msg-4", conv.Id, "landlord-1", Guid.NewGuid().ToString("D"), "Newest", FixedNow.AddMinutes(10));

        foreach (var msg in new[] { m1, m2, m3, m4 })
        {
            await _messageRepo.AddIdempotentAsync(msg);
        }

        var page1 = await _messageRepo.ListPageAsync(conv.Id, null, null, limit: 2);
        var last1 = page1[^1];
        var page2 = await _messageRepo.ListPageAsync(conv.Id, last1.SentAtUtc, last1.Id, limit: 2);
        var page3 = await _messageRepo.ListPageAsync(conv.Id, page2[^1].SentAtUtc, page2[^1].Id, limit: 2);

        Assert.Multiple(() =>
        {
            Assert.That(page1.Select(m => m.Id), Is.EqualTo(new[] { "msg-4", "msg-b" }));
            Assert.That(page2.Select(m => m.Id), Is.EqualTo(new[] { "msg-a", "msg-1" }));
            Assert.That(page3, Is.Empty);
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
                @id, @landlordId, 'Phòng test', 'BoardingRoom', 2000000, 2000000, 20.0,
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
