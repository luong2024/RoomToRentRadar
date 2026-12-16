using RoomToRentRadar.Datastore.Sqlite.Configurations;
using RoomToRentRadar.Datastore.Sqlite.Context;
using RoomToRentRadar.Datastore.Sqlite.Repositories;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadarUnitTests.Infrastructure;

[TestFixture]
public sealed class SqliteAssistantRepositoriesTests
{
    private string _dbPath = null!;
    private SqliteDbContext _dbContext = null!;
    private SqliteAssistantConversationRepository _conversations = null!;
    private SqliteAssistantPendingActionRepository _pendingActions = null!;

    [SetUp]
    public void SetUp()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"rtr_ai_test_{Guid.NewGuid():N}.db");
        _dbContext = new SqliteDbContext(new SqliteSettings
        {
            ConnectionString = $"Data Source={_dbPath}",
            SeedDemoRooms = false,
            SeedExtendedDemoData = false
        });
        _conversations = new SqliteAssistantConversationRepository(_dbContext);
        _pendingActions = new SqliteAssistantPendingActionRepository(_dbContext);

        SeedUser("user-a", "usera@ictu.edu.vn", "Student");
        SeedUser("user-b", "userb@ictu.edu.vn", "Landlord");
    }

    [TearDown]
    public void TearDown()
    {
        _dbContext.Dispose();
        if (File.Exists(_dbPath))
        {
            try { File.Delete(_dbPath); } catch { }
        }
    }

    [Test]
    public async Task ConversationRepository_UserIsolation_PreventsCrossUserAccess()
    {
        var now = new DateTimeOffset(2026, 12, 16, 10, 0, 0, TimeSpan.Zero);
        var conv = AssistantConversation.Create("conv-1", "user-a", "Tìm phòng gần ICTU", now);
        await _conversations.AddConversationAsync(conv);

        var msg1 = AssistantMessage.Create("m1", "conv-1", AssistantMessageSender.User, "Xin chào", now);
        var msg2 = AssistantMessage.Create("m2", "conv-1", AssistantMessageSender.Assistant, "Chào bạn", now.AddSeconds(1));
        await _conversations.AddMessageAsync(msg1);
        await _conversations.AddMessageAsync(msg2);

        var owned = await _conversations.GetByIdForUserAsync("conv-1", "user-a");
        var other = await _conversations.GetByIdForUserAsync("conv-1", "user-b");
        var recent = await _conversations.GetRecentMessagesAsync("conv-1", 10);

        Assert.That(owned, Is.Not.Null);
        Assert.That(other, Is.Null);
        Assert.That(recent.Select(m => m.Id), Is.EqualTo(new[] { "m1", "m2" }));
    }

    [Test]
    public async Task PendingActionRepository_TryUpdateAsync_EnforcesOptimisticSingleUse()
    {
        var now = new DateTimeOffset(2026, 12, 16, 10, 0, 0, TimeSpan.Zero);
        var conv = AssistantConversation.Create("conv-ll", "user-b", "Đổi trạng thái", now);
        await _conversations.AddConversationAsync(conv);

        var action = AssistantPendingAction.Create(
            "act-1",
            "conv-ll",
            "user-b",
            AssistantEffectiveRole.Landlord,
            "change_listing_status",
            "{\"roomId\":\"r1\",\"targetStatus\":\"Rented\"}",
            "Đổi trạng thái",
            "Đổi phòng A sang Rented",
            "[]",
            "r1",
            "1",
            now);
        await _pendingActions.AddAsync(action);

        var expectedVersion = action.Version;
        action.Confirm("user-b", now.AddMinutes(1));

        var firstUpdate = await _pendingActions.TryUpdateAsync(action, expectedVersion);
        var replayUpdate = await _pendingActions.TryUpdateAsync(action, expectedVersion);
        var reloaded = await _pendingActions.GetByIdAsync("act-1");

        Assert.That(firstUpdate, Is.True);
        Assert.That(replayUpdate, Is.False);
        Assert.That(reloaded!.Status, Is.EqualTo(AssistantPendingActionStatus.Confirmed));
        Assert.That(reloaded.Version, Is.EqualTo(2));
    }

    [Test]
    public async Task ConversationRepository_UpdateConversationWithStaleVersion_ThrowsConcurrencyConflictException()
    {
        var now = new DateTimeOffset(2026, 12, 16, 10, 0, 0, TimeSpan.Zero);
        var conv = AssistantConversation.Create("conv-cc", "user-a", "Tìm phòng", now);
        await _conversations.AddConversationAsync(conv);

        var copy1 = await _conversations.GetByIdForUserAsync("conv-cc", "user-a");
        var copy2 = await _conversations.GetByIdForUserAsync("conv-cc", "user-a");

        copy1!.Touch(now.AddMinutes(1));
        await _conversations.UpdateConversationAsync(copy1);

        copy2!.Touch(now.AddMinutes(2));
        Assert.ThrowsAsync<ConcurrencyConflictException>(async () =>
            await _conversations.UpdateConversationAsync(copy2));
    }

    private void SeedUser(string id, string email, string role)
    {
        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        using var cmd = lease.Connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Users
                (Id, FullName, Email, NormalizedEmail, PasswordHash, Role, AuthProvider, IsVerified, PhoneNumber, FailedLoginCount, CreatedAtUtc, UpdatedAtUtc, Version)
            VALUES
                (@id, @name, @email, @norm, 'hash', @role, 'Local', 1, '0900000000', 0, '2026-12-01T00:00:00Z', '2026-12-01T00:00:00Z', 1);
            """;
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@name", id);
        cmd.Parameters.AddWithValue("@email", email);
        cmd.Parameters.AddWithValue("@norm", email.ToUpperInvariant());
        cmd.Parameters.AddWithValue("@role", role);
        cmd.ExecuteNonQuery();
    }
}
