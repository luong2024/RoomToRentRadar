using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Context;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;
using Moq;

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
            Assert.That(replay.Message.Id, Is.EqualTo(first.Message.Id));
            Assert.That(first.WasCreated, Is.True);
            Assert.That(replay.WasCreated, Is.False);
            Assert.That(messages, Has.Count.EqualTo(1));
            Assert.That(storedConversation?.LastMessageId, Is.EqualTo(message.Id));
            Assert.That(storedConversation?.LastSequence, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task AppendAsync_WhenReadPositionsChangeAfterSnapshot_ShouldPreserveBothPositions()
    {
        var conversation = await CreateConversationAsync();
        await AppendAsync(conversation, conversation.TenantId, "first", "one", 1);
        var staleSnapshot = await _repository.GetByIdAsync(conversation.Id);
        var message = Message.Create(conversation.Id, conversation.LandlordId, "second", "two", 2, FixedNow.AddMinutes(3));
        staleSnapshot!.UpdateLastMessage(message, FixedNow.AddMinutes(3));

        await _repository.UpdateReadPositionAsync(conversation.Id, conversation.TenantId, 1, FixedNow.AddMinutes(2));
        await _repository.UpdateReadPositionAsync(conversation.Id, conversation.LandlordId, 1, FixedNow.AddMinutes(2));
        await _repository.AppendAsync(staleSnapshot, message);
        var stored = await _repository.GetByIdAsync(conversation.Id);

        Assert.Multiple(() =>
        {
            Assert.That(stored!.TenantLastReadSequence, Is.EqualTo(1));
            Assert.That(stored.LandlordLastReadSequence, Is.EqualTo(1));
            Assert.That(stored.LastSequence, Is.EqualTo(2));
            Assert.That(stored.LastMessageId, Is.EqualTo(message.Id));
        });
    }

    [Test]
    public async Task UpdateReadPositionAsync_WhenAlreadyRead_ShouldNotReplaceCosmosDocument()
    {
        var conversation = Conversation.Create("room-001", Guid.NewGuid(), Guid.NewGuid(), FixedNow);
        var message = Message.Create(conversation.Id, conversation.TenantId, "first", "Hello", 1, FixedNow);
        conversation.UpdateLastMessage(message, FixedNow);
        conversation.MarkAsRead(conversation.LandlordId, 1, FixedNow);
        var container = new Mock<ICosmosContainer<ChatDocument>>(MockBehavior.Strict);
        container.Setup(c => c.ReadItemAsync(conversation.Id, conversation.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ChatDocument.FromConversation(conversation));
        var context = new Mock<ICosmosDbContext>();
        context.SetupGet(c => c.Chat).Returns(container.Object);
        context.Setup(c => c.EnsureChatContainerAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        var repository = new CosmosChatRepository(context.Object);

        var result = await repository.UpdateReadPositionAsync(
            conversation.Id, conversation.LandlordId, 1, FixedNow.AddMinutes(1));

        Assert.Multiple(() =>
        {
            Assert.That(result.WasAdvanced, Is.False);
            Assert.That(result.Conversation.UpdatedAt, Is.EqualTo(FixedNow));
        });
    }

    [Test]
    public async Task DeleteForParticipantAsync_ShouldHideHistoryForOneParticipantUntilANewMessageArrives()
    {
        var conversation = await CreateConversationAsync();
        var id = conversation.Id;
        await AppendAsync(conversation, conversation.TenantId, "first", "before deletion", 1);
        await _repository.DeleteForParticipantAsync(id, conversation.TenantId, 1);

        Assert.That(await _repository.GetByParticipantAsync(conversation.TenantId, 10, null), Is.Empty);
        Assert.That(await _repository.GetByParticipantAsync(conversation.LandlordId, 10, null), Has.Count.EqualTo(1));
        var messages = new RoomToRentRadar.Application.UseCases.Chat.GetMessagesUseCase(_repository, _repository);
        Assert.That((await messages.ExecuteAsync(conversation.TenantId, id, 10, null)).Items, Is.Empty);
        Assert.That((await messages.ExecuteAsync(conversation.LandlordId, id, 10, null)).Items, Has.Count.EqualTo(1));

        await AppendAsync(conversation, conversation.LandlordId, "second", "after deletion", 2);
        await _repository.DeleteForParticipantAsync(id, conversation.TenantId, 1);
        Assert.That(await _repository.GetByParticipantAsync(conversation.TenantId, 10, null), Has.Count.EqualTo(1));
        var visible = await messages.ExecuteAsync(conversation.TenantId, id, 10, null);
        Assert.That(visible.Items.Select(message => message.Content), Is.EqualTo(new[] { "after deletion" }));
    }

    [Test]
    public async Task GetByConversationAsync_ShouldSendBoundedPartitionQuery()
    {
        CosmosReadQuery<ChatDocument>? captured = null;
        var container = new Mock<ICosmosContainer<ChatDocument>>();
        container.Setup(c => c.QueryAsync(It.IsAny<CosmosReadQuery<ChatDocument>>(), It.IsAny<CancellationToken>()))
            .Callback<CosmosReadQuery<ChatDocument>, CancellationToken>((query, _) => captured = query)
            .ReturnsAsync(Array.Empty<ChatDocument>());
        var context = new Mock<ICosmosDbContext>();
        context.SetupGet(c => c.Chat).Returns(container.Object);
        context.Setup(c => c.EnsureChatContainerAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        var repository = new CosmosChatRepository(context.Object);
        await repository.GetByConversationAsync("conversation", 3, 10);
        context.Verify(c => c.EnsureChatContainerAsync(It.IsAny<CancellationToken>()), Times.Once);
        context.Verify(c => c.EnsureDatabaseAndContainersAsync(It.IsAny<CancellationToken>()), Times.Never);
        Assert.Multiple(() =>
        {
            Assert.That(captured!.PartitionKey, Is.EqualTo("conversation"));
            Assert.That(captured.Definition.QueryText, Does.Contain("TOP @limit").And.Contain("c.sequence < @beforeSequence").And.Contain("ORDER BY c.sequence DESC"));
            Assert.That(captured.Definition.GetQueryParameters().Single(p => p.Name == "@limit").Value, Is.EqualTo(3));
        });
    }

    [Test]
    public async Task GetByParticipantAsync_WhenTimestampsMatch_ShouldReturnEveryConversationOnce()
    {
        var tenant = Guid.NewGuid();
        var landlord = Guid.NewGuid();
        for (var i = 0; i < 5; i++)
            await _repository.CreateIfNotExistsAsync(Conversation.Create($"room-{i}", tenant, landlord, FixedNow));
        var ids = new List<string>();
        ConversationCursor? cursor = null;
        IReadOnlyList<Conversation> page;
        do
        {
            page = await _repository.GetByParticipantAsync(tenant, 2, cursor);
            ids.AddRange(page.Select(c => c.Id));
            if (page.Count != 0) cursor = new ConversationCursor(page[^1].UpdatedAt, page[^1].Id);
        } while (page.Count == 2);
        Assert.That(ids, Has.Count.EqualTo(5));
        Assert.That(ids.Distinct().Count(), Is.EqualTo(5));
        Assert.That(ids, Is.EqualTo(ids.OrderByDescending(id => id, StringComparer.Ordinal)));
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
