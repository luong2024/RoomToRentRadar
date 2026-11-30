using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Context;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Adapters.Tests.Persistence;

[TestFixture]
public sealed class CosmosChatRepositoryTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 11, 30, 10, 0, 0, TimeSpan.Zero);
    private CosmosDbContext _dbContext = null!;
    private CosmosChatRepository _repository = null!;

    [SetUp]
    public void SetUp()
    {
        _dbContext = CosmosDbContext.CreateInMemory();
        _repository = new CosmosChatRepository(_dbContext);
    }

    [TearDown]
    public void TearDown() => _dbContext.Dispose();

    [Test]
    public async Task CreateIfNotExistsAsync_WhenSameConversationIsRequestedTwice_ShouldReturnOriginalConversation()
    {
        var tenantId = Guid.NewGuid();
        var landlordId = Guid.NewGuid();
        var original = Conversation.Create("room-001", tenantId, landlordId, FixedNow);
        var duplicate = Conversation.Create(" ROOM-001 ", tenantId, landlordId, FixedNow.AddMinutes(1));

        var created = await _repository.CreateIfNotExistsAsync(original);
        var replay = await _repository.CreateIfNotExistsAsync(duplicate);
        var conversations = await _repository.GetByParticipantAsync(tenantId, 10, null);

        Assert.Multiple(() =>
        {
            Assert.That(created.WasCreated, Is.True);
            Assert.That(replay.WasCreated, Is.False);
            Assert.That(replay.Conversation.Id, Is.EqualTo(created.Conversation.Id));
            Assert.That(replay.Conversation.CreatedAt, Is.EqualTo(FixedNow));
            Assert.That(conversations, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task AppendAsync_WhenClientMessageIsRetried_ShouldPersistOneMessageAndUpdateConversationAtomically()
    {
        var conversation = await CreateConversationAsync();
        var message = Message.Create(conversation.Id, conversation.TenantId, "client-001", "Hello", 1, FixedNow.AddMinutes(1));
        conversation.UpdateLastMessage(message, FixedNow.AddMinutes(1));

        var first = await _repository.AppendAsync(conversation, message);
        var replay = await _repository.AppendAsync(conversation, message);
        var storedConversation = await _repository.GetByIdAsync(conversation.Id);
        var messages = await _repository.GetByConversationAsync(conversation.Id, 10, null);

        Assert.Multiple(() =>
        {
            Assert.That(replay.Id, Is.EqualTo(first.Id));
            Assert.That(messages, Has.Count.EqualTo(1));
            Assert.That(storedConversation?.LastMessageId, Is.EqualTo(message.Id));
            Assert.That(storedConversation?.LastSequence, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task GetByConversationAndCountUnread_ShouldUseCursorAndExcludeOwnMessages()
    {
        var conversation = await CreateConversationAsync();
        await AppendAsync(conversation, conversation.TenantId, "tenant-1", "one", 1);
        await AppendAsync(conversation, conversation.LandlordId, "landlord-2", "two", 2);
        await AppendAsync(conversation, conversation.TenantId, "tenant-3", "three", 3);

        var page = await _repository.GetByConversationAsync(conversation.Id, 2, beforeSequence: 3);
        var unreadForLandlord = await _repository.CountUnreadAsync(conversation.Id, conversation.LandlordId, lastReadSequence: 1);

        Assert.Multiple(() =>
        {
            Assert.That(page.Select(message => message.Sequence), Is.EqualTo(new long[] { 2, 1 }));
            Assert.That(unreadForLandlord, Is.EqualTo(1));
        });
    }

    private async Task<Conversation> CreateConversationAsync()
    {
        var conversation = Conversation.Create("room-001", Guid.NewGuid(), Guid.NewGuid(), FixedNow);
        return (await _repository.CreateIfNotExistsAsync(conversation)).Conversation;
    }

    private async Task AppendAsync(Conversation conversation, Guid senderId, string clientMessageId, string content, long sequence)
    {
        var message = Message.Create(conversation.Id, senderId, clientMessageId, content, sequence, FixedNow.AddMinutes(sequence));
        conversation.UpdateLastMessage(message, FixedNow.AddMinutes(sequence));
        await _repository.AppendAsync(conversation, message);
    }
}
