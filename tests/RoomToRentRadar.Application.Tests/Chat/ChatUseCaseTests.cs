using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Application.UseCases.Chat;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Application.Tests.Chat;

[TestFixture]
public sealed class ChatUseCaseTests
{
    private readonly DateTimeOffset _now = new(2026, 11, 30, 10, 0, 0, TimeSpan.Zero);
    private FakeChatRepository _repository = null!;
    private FakeRoomReader _roomReader = null!;
    private RecordingRealtimeService _realtime = null!;
    private FakeTimeProvider _timeProvider = null!;

    [SetUp]
    public void SetUp()
    {
        _repository = new FakeChatRepository();
        _roomReader = new FakeRoomReader();
        _realtime = new RecordingRealtimeService();
        _timeProvider = new FakeTimeProvider(_now);
    }

    [Test]
    public async Task CreateConversation_WhenRoomIsAvailable_ShouldUseRoomLandlordAndReturnExistingConversationOnReplay()
    {
        var tenantId = Guid.NewGuid();
        var landlordId = Guid.NewGuid();
        _roomReader.Room = CreateRoom("room-001", landlordId, RoomStatus.Available, isVerified: true);
        var useCase = new CreateConversationUseCase(_repository, _roomReader, _realtime, _timeProvider);

        var created = await useCase.ExecuteAsync(tenantId, "room-001");
        _timeProvider.Advance(TimeSpan.FromMinutes(1));
        var replay = await useCase.ExecuteAsync(tenantId, "room-001");

        Assert.Multiple(() =>
        {
            Assert.That(created.TenantId, Is.EqualTo(tenantId));
            Assert.That(created.LandlordId, Is.EqualTo(landlordId));
            Assert.That(replay.Id, Is.EqualTo(created.Id));
            Assert.That(_repository.Conversations, Has.Count.EqualTo(1));
            Assert.That(_realtime.CreatedConversations, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public void CreateConversation_WhenRoomIsUnavailable_ShouldRejectNewConversation()
    {
        _roomReader.Room = CreateRoom("room-001", Guid.NewGuid(), RoomStatus.Rented, isVerified: true);
        var useCase = new CreateConversationUseCase(_repository, _roomReader, _realtime, _timeProvider);

        Assert.ThrowsAsync<ConcurrencyConflictException>(() => useCase.ExecuteAsync(Guid.NewGuid(), "room-001"));
    }

    [Test]
    public async Task SendMessage_WhenClientRetriesSameId_ShouldReturnExistingMessageAndNotifyOnlyOnFirstPersist()
    {
        var conversation = await SeedConversationAsync();
        var useCase = new SendMessageUseCase(_repository, _repository, _realtime, _timeProvider);

        var first = await useCase.ExecuteAsync(conversation.TenantId, conversation.Id, "client-001", "Hello");
        var replay = await useCase.ExecuteAsync(conversation.TenantId, conversation.Id, "client-001", "Hello");

        Assert.Multiple(() =>
        {
            Assert.That(replay.Id, Is.EqualTo(first.Id));
            Assert.That(_repository.Messages[conversation.Id], Has.Count.EqualTo(1));
            Assert.That(_realtime.Messages, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task SendMessage_WhenConcurrentRequestsShareClientId_ShouldPersistAndNotifyOnce()
    {
        var conversation = await SeedConversationAsync();
        _repository.SynchronizeDuplicateChecks = true;
        var useCase = new SendMessageUseCase(_repository, _repository, _realtime, _timeProvider);
        var results = await Task.WhenAll(
            useCase.ExecuteAsync(conversation.TenantId, conversation.Id, "same-id", "Hello"),
            useCase.ExecuteAsync(conversation.TenantId, conversation.Id, "same-id", "Hello"));
        Assert.Multiple(() =>
        {
            Assert.That(results[0].Id, Is.EqualTo(results[1].Id));
            Assert.That(_repository.Messages[conversation.Id], Has.Count.EqualTo(1));
            Assert.That(_realtime.Messages, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task GetUnreadCount_WhenMoreThanThousandConversations_ShouldIncludeLastPage()
    {
        var tenant = Guid.NewGuid();
        var landlord = Guid.NewGuid();
        for (var i = 0; i < 1001; i++)
        {
            var conversation = Conversation.Create($"room-{i}", tenant, landlord, _now);
            await _repository.CreateIfNotExistsAsync(conversation);
        }
        var last = _repository.Conversations.Values.OrderBy(c => c.Id, StringComparer.Ordinal).First();
        var message = Message.Create(last.Id, landlord, "unread", "hello", 1, _now);
        last.UpdateLastMessage(message, _now);
        _repository.Messages[last.Id].Add(message);
        var response = await new GetUnreadCountUseCase(_repository, _repository).ExecuteAsync(tenant);
        Assert.That(response.Count, Is.EqualTo(1));
    }

    [Test]
    public async Task FakeRepository_WhenSnapshotIsMutated_ShouldNotPersistUntilAppend()
    {
        var conversation = await SeedConversationAsync();
        var message = Message.Create(conversation.Id, conversation.TenantId, " snapshot ", "one", 1, _now);
        conversation.UpdateLastMessage(message, _now);
        Assert.That((await _repository.GetByIdAsync(conversation.Id))!.LastSequence, Is.Zero);
        await _repository.AppendAsync(conversation, message);
        Assert.That((await _repository.FindByClientMessageIdAsync(conversation.Id, conversation.TenantId, " snapshot "))!.Id, Is.EqualTo(message.Id));
        Assert.That((await _repository.GetByIdAsync(conversation.Id))!.LastSequence, Is.EqualTo(1));
    }

    [Test]
    public async Task GetMessagesAndMarkAsRead_WhenUserIsParticipant_ShouldUseCursorAndPublishReadPosition()
    {
        var conversation = await SeedConversationAsync();
        await AppendAsync(conversation, conversation.TenantId, "client-1", "one", 1);
        await AppendAsync(conversation, conversation.LandlordId, "client-2", "two", 2);
        await AppendAsync(conversation, conversation.TenantId, "client-3", "three", 3);
        var getMessages = new GetMessagesUseCase(_repository, _repository);
        var markRead = new MarkConversationAsReadUseCase(_repository, _realtime, _timeProvider);

        var page = await getMessages.ExecuteAsync(conversation.LandlordId, conversation.Id, 2, beforeSequence: 3);
        var updated = await markRead.ExecuteAsync(conversation.LandlordId, conversation.Id, 3);

        Assert.Multiple(() =>
        {
            Assert.That(page.Items.Select(message => message.Sequence), Is.EqualTo(new long[] { 2, 1 }));
            Assert.That(updated.LandlordLastReadSequence, Is.EqualTo(3));
            Assert.That(_realtime.ReadEvents, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task GetConversationDetail_WhenUserIsNotParticipant_ShouldDenyAccess()
    {
        var conversation = await SeedConversationAsync();
        var useCase = new GetConversationDetailUseCase(_repository);

        Assert.ThrowsAsync<ConversationAccessDeniedException>(() => useCase.ExecuteAsync(Guid.NewGuid(), conversation.Id));
    }

    [Test]
    public async Task MarkAsRead_WhenSequenceIsEqualOrOlder_ShouldKeepTimestampAndPublishOnlyOnce()
    {
        var conversation = await SeedConversationAsync();
        await AppendAsync(conversation, conversation.TenantId, "first", "Hello", 1);
        var markRead = new MarkConversationAsReadUseCase(_repository, _realtime, _timeProvider);
        _timeProvider.Advance(TimeSpan.FromMinutes(1));
        var firstRead = await markRead.ExecuteAsync(conversation.LandlordId, conversation.Id, 1);
        _timeProvider.Advance(TimeSpan.FromMinutes(1));

        var replay = await markRead.ExecuteAsync(conversation.LandlordId, conversation.Id, 1);
        var stale = await markRead.ExecuteAsync(conversation.LandlordId, conversation.Id, 0);

        Assert.Multiple(() =>
        {
            Assert.That(replay, Is.EqualTo(firstRead));
            Assert.That(stale, Is.EqualTo(firstRead));
            Assert.That(_realtime.ReadEvents, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task DeleteConversation_WhenUserIsNotParticipant_ShouldDenyAccess()
    {
        var conversation = await SeedConversationAsync();
        var delete = new DeleteConversationUseCase(_repository);

        Assert.ThrowsAsync<ConversationAccessDeniedException>(
            () => delete.ExecuteAsync(Guid.NewGuid(), conversation.Id, CancellationToken.None));
        Assert.That((await _repository.GetByParticipantAsync(conversation.TenantId, 10, null)), Has.Count.EqualTo(1));
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task DeleteConversation_HidesOnlyTheReadersHistoryAndReappearsWithNewMessage(bool tenantDeletes)
    {
        var conversation = await SeedConversationAsync();
        var readerId = tenantDeletes ? conversation.TenantId : conversation.LandlordId;
        var otherId = conversation.GetOtherParticipant(readerId);
        var delete = new DeleteConversationUseCase(_repository);
        var inbox = new GetConversationsUseCase(_repository, _repository);
        var timeline = new GetMessagesUseCase(_repository, _repository);
        var detail = new GetConversationDetailUseCase(_repository);
        var send = new SendMessageUseCase(_repository, _repository, _realtime, _timeProvider);
        var first = await send.ExecuteAsync(otherId, conversation.Id, "first", "Before deletion");

        await delete.ExecuteAsync(readerId, conversation.Id, CancellationToken.None);

        Assert.That((await inbox.ExecuteAsync(readerId, 10, null, null)).Items, Is.Empty);
        Assert.That((await inbox.ExecuteAsync(otherId, 10, null, null)).Items, Has.Count.EqualTo(1));
        Assert.That((await timeline.ExecuteAsync(readerId, conversation.Id, 10, null)).Items, Is.Empty);
        Assert.That((await timeline.ExecuteAsync(otherId, conversation.Id, 10, null)).Items.Single(), Is.EqualTo(first));
        Assert.That((await detail.ExecuteAsync(readerId, conversation.Id)).LastMessageContent, Is.Null);

        var second = await send.ExecuteAsync(otherId, conversation.Id, "second", "After deletion");

        var restored = (await inbox.ExecuteAsync(readerId, 10, null, null)).Items.Single();
        Assert.That(restored.Id, Is.EqualTo(conversation.Id));
        Assert.That(restored.UnreadCount, Is.EqualTo(1));
        Assert.That((await timeline.ExecuteAsync(readerId, conversation.Id, 10, null)).Items, Is.EqualTo(new[] { second }));
        Assert.That((await timeline.ExecuteAsync(otherId, conversation.Id, 10, null)).Items, Is.EqualTo(new[] { second, first }));
        Assert.That(second.ClientMessageId, Is.EqualTo("second"));
    }

    private async Task<Conversation> SeedConversationAsync()
    {
        var conversation = Conversation.Create("room-001", Guid.NewGuid(), Guid.NewGuid(), _timeProvider.GetUtcNow());
        return (await _repository.CreateIfNotExistsAsync(conversation)).Conversation;
    }

    private async Task AppendAsync(Conversation conversation, Guid senderId, string clientMessageId, string content, long sequence)
    {
        var message = Message.Create(conversation.Id, senderId, clientMessageId, content, sequence, _timeProvider.GetUtcNow());
        conversation.UpdateLastMessage(message, _timeProvider.GetUtcNow());
        await _repository.AppendAsync(conversation, message);
    }

    private static Room CreateRoom(string id, Guid landlordId, RoomStatus status, bool isVerified) => new()
    {
        Id = id,
        LandlordId = landlordId,
        Status = status,
        IsVerified = isVerified
    };

    private sealed class FakeTimeProvider(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan interval) => _now = _now.Add(interval);
    }

    private sealed class FakeRoomReader : IRoomReader
    {
        public Room? Room { get; set; }
        public Task<Room?> GetByIdAsync(string id, CancellationToken cancellationToken = default) =>
            Task.FromResult(Room?.Id == id ? Room : null);
    }

    private sealed class RecordingRealtimeService : IChatRealtimeService
    {
        public List<MessageResponse> Messages { get; } = [];
        public List<ConversationResponse> CreatedConversations { get; } = [];
        public List<(string ConversationId, Guid ReaderId, long Sequence)> ReadEvents { get; } = [];

        public Task NotifyConversationCreatedAsync(Guid tenantId, Guid landlordId, ConversationResponse conversation, CancellationToken cancellationToken = default)
        {
            CreatedConversations.Add(conversation);
            return Task.CompletedTask;
        }

        public Task NotifyMessageReceivedAsync(Guid tenantId, Guid landlordId, MessageResponse message, CancellationToken cancellationToken = default)
        {
            lock (Messages) Messages.Add(message);
            return Task.CompletedTask;
        }

        public Task NotifyMessagesReadAsync(Guid tenantId, Guid landlordId, string conversationId, Guid readerId, long lastReadSequence, CancellationToken cancellationToken = default)
        {
            ReadEvents.Add((conversationId, readerId, lastReadSequence));
            return Task.CompletedTask;
        }
    }

    private sealed class FakeChatRepository : IConversationRepository, IMessageRepository
    {
        private readonly TaskCompletionSource _duplicateChecksReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _duplicateCheckCount;
        public bool SynchronizeDuplicateChecks { get; set; }
        public Dictionary<string, Conversation> Conversations { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, List<Message>> Messages { get; } = new(StringComparer.Ordinal);

        public Task<Conversation?> GetByIdAsync(string conversationId, CancellationToken cancellationToken = default)
        {
            lock (Conversations)
                return Task.FromResult(Conversations.TryGetValue(conversationId, out var value) ? Copy(value) : null);
        }

        public Task<Conversation?> FindAsync(string roomId, Guid tenantId, Guid landlordId, CancellationToken cancellationToken = default) =>
            GetByIdAsync(Conversation.BuildId(roomId, tenantId, landlordId), cancellationToken);

        public Task<ConversationCreateResult> CreateIfNotExistsAsync(Conversation conversation, CancellationToken cancellationToken = default)
        {
            lock (Conversations)
            {
                var wasCreated = false;
                if (!Conversations.TryGetValue(conversation.Id, out var existing))
                {
                    Conversations.Add(conversation.Id, Copy(conversation));
                    Messages.Add(conversation.Id, []);
                    existing = conversation;
                    wasCreated = true;
                }

                return Task.FromResult(new ConversationCreateResult(Copy(existing), wasCreated));
            }
        }

        public Task<IReadOnlyList<Conversation>> GetByParticipantAsync(Guid userId, int limit, ConversationCursor? cursor, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Conversation>>(Conversations.Values
                .Where(conversation => conversation.IsParticipant(userId) &&
                    (conversation.GetDeletedThrough(userId) is not long deletedThrough || conversation.LastSequence > deletedThrough))
                .Where(conversation => cursor is null || conversation.UpdatedAt < cursor.UpdatedAt || (conversation.UpdatedAt == cursor.UpdatedAt && string.CompareOrdinal(conversation.Id, cursor.Id) < 0))
                .OrderByDescending(conversation => conversation.UpdatedAt)
                .ThenByDescending(conversation => conversation.Id, StringComparer.Ordinal)
                .Take(limit)
                .Select(Copy)
                .ToList());

        public Task DeleteForParticipantAsync(string conversationId, Guid userId, long sequence, CancellationToken cancellationToken = default)
        {
            lock (Conversations)
                Conversations[conversationId].DeleteFor(userId, sequence);
            return Task.CompletedTask;
        }

        public Task<ConversationReadUpdateResult> UpdateReadPositionAsync(string conversationId, Guid userId, long sequence, DateTimeOffset utcNow, CancellationToken cancellationToken = default)
        {
            lock (Conversations)
            {
                var conversation = Conversations[conversationId];
                var wasAdvanced = conversation.MarkAsRead(userId, sequence, utcNow);
                return Task.FromResult(new ConversationReadUpdateResult(Copy(conversation), wasAdvanced));
            }
        }

        public async Task<Message?> FindByClientMessageIdAsync(string conversationId, Guid senderId, string clientMessageId, CancellationToken cancellationToken = default)
        {
            Message? result;
            lock (Conversations)
                result = Messages.GetValueOrDefault(conversationId)?.SingleOrDefault(message => message.SenderId == senderId && message.ClientMessageId == clientMessageId.Trim());
            var check = SynchronizeDuplicateChecks ? Interlocked.Increment(ref _duplicateCheckCount) : 0;
            if (check is > 0 and <= 2)
            {
                if (check == 2) _duplicateChecksReady.TrySetResult();
                await _duplicateChecksReady.Task.WaitAsync(cancellationToken);
            }
            return result;
        }

        public Task<MessageAppendResult> AppendAsync(Conversation updatedConversation, Message message, CancellationToken cancellationToken = default)
        {
            lock (Conversations)
            {
                var messages = Messages[message.ConversationId];
                var existing = messages.SingleOrDefault(item => item.SenderId == message.SenderId && item.ClientMessageId == message.ClientMessageId);
                if (existing is not null)
                {
                    return Task.FromResult(new MessageAppendResult(existing, false));
                }

                var current = Conversations[message.ConversationId];
                if (current.LastSequence != message.Sequence - 1)
                    throw new ConcurrencyConflictException("The conversation changed while appending the message.");
                current.UpdateLastMessage(message, updatedConversation.UpdatedAt);
                messages.Add(message);
                return Task.FromResult(new MessageAppendResult(message, true));
            }
        }

        private static Conversation Copy(Conversation c) => Conversation.Reconstitute(c.Id, c.RoomId, c.TenantId, c.LandlordId,
            c.LastMessageId, c.LastMessageContent, c.LastMessageAt, c.LastSequence, c.TenantLastReadSequence,
            c.LandlordLastReadSequence, c.CreatedAt, c.UpdatedAt, c.TenantDeletedThrough, c.LandlordDeletedThrough);

        public Task<IReadOnlyList<Message>> GetByConversationAsync(string conversationId, int limit, long? beforeSequence, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Message>>(Messages.GetValueOrDefault(conversationId, [])
                .Where(message => beforeSequence is null || message.Sequence < beforeSequence.Value)
                .OrderByDescending(message => message.Sequence)
                .Take(limit)
                .ToList());

        public Task<int> CountUnreadAsync(string conversationId, Guid userId, long lastReadSequence, CancellationToken cancellationToken = default) =>
            Task.FromResult(Messages.GetValueOrDefault(conversationId, []).Count(message => message.Sequence > lastReadSequence && message.SenderId != userId));
    }
}

