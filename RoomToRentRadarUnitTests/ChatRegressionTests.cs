using System.Net;
using System.Text;
using Moq;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Core.Models.Authentication;
using RoomToRentRadar.Infrastructure.Api;
using RoomToRentRadar.Models.Chat;
using RoomToRentRadar.Services.Chat;
using RoomToRentRadar.Shared.Services;
using RoomToRentRadar.ViewModels.Chat;

namespace RoomToRentRadarUnitTests.Chat;

[TestFixture]
public sealed class ChatRegressionTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 30, 10, 0, 0, TimeSpan.Zero);
    private const string ConversationId = "conversation";
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _landlordId = Guid.NewGuid();
    private Mock<IConversationService> _conversations = null!;
    private Mock<IMessageService> _messages = null!;
    private Mock<IConversationMetadataResolver> _metadata = null!;
    private Mock<IChatRealtimeClient> _realtime = null!;
    private Mock<IAuthenticationSessionService> _session = null!;

    [SetUp]
    public void SetUp()
    {
        _conversations = new Mock<IConversationService>();
        _messages = new Mock<IMessageService>();
        _metadata = new Mock<IConversationMetadataResolver>();
        _realtime = new Mock<IChatRealtimeClient>();
        _session = new Mock<IAuthenticationSessionService>();
        _session.SetupGet(session => session.IsAuthenticated).Returns(true);
        _session.SetupGet(session => session.CurrentUser)
            .Returns(new AuthUser(_tenantId, "tenant@example.com", UserRoleConstants.Student, "local", true) { IsVerified = true });
        _metadata.Setup(service => service.ResolveAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ConversationRoomMetadata("room", "Room", null, null, null));
        _conversations.Setup(service => service.GetConversationDetailAsync(ConversationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ChatResult<ConversationDetailModel>.Success(Detail()));
        _conversations.Setup(service => service.MarkAsReadAsync(ConversationId, It.IsAny<long>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ChatResult<ConversationDetailModel>.Success(Detail()));
    }

    [Test]
    public void DraftChanges_NotifySendCommandWhenTypingAndClearing()
    {
        var viewModel = CreateConversation();
        var command = viewModel.SendCommand;
        var states = new List<bool>();
        command.CanExecuteChanged += (_, _) => states.Add(command.CanExecute(null));

        Assert.That(command.CanExecute(null), Is.False);
        viewModel.Draft = "Hello";
        viewModel.Draft = " ";

        Assert.That(states, Is.EqualTo(new[] { true, false }));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task ChatHttpServices_ReturnTimeoutFailureAndPropagateCallerCancellation(bool testMessages)
    {
        using var http = new HttpClient(new ChatHandler((_, token) => Task.FromCanceled<HttpResponseMessage>(
            token.IsCancellationRequested ? token : new CancellationToken(canceled: true))))
        {
            BaseAddress = new Uri("https://example.test/")
        };
        var api = new ApiClient(http);

        async Task<string?> LoadAsync(CancellationToken token) => testMessages
            ? (await new MessageService(api).GetMessagesAsync(ConversationId, cancellationToken: token)).ErrorMessage
            : (await new ConversationService(api, api, api).GetConversationsAsync(cancellationToken: token)).ErrorMessage;

        Assert.That(await LoadAsync(CancellationToken.None), Does.Contain("timed out"));
        Assert.CatchAsync<OperationCanceledException>(async () => await LoadAsync(new CancellationToken(canceled: true)));
    }

    [Test]
    public async Task PollingMessageTimeout_ReportsErrorAndReleasesBusyState()
    {
        var requestCount = 0;
        using var http = new HttpClient(new ChatHandler((_, _) =>
            ++requestCount == 1
                ? JsonAsync("""{"items":[],"hasMore":false}""")
                : Task.FromCanceled<HttpResponseMessage>(new CancellationToken(canceled: true))))
        {
            BaseAddress = new Uri("https://example.test/")
        };
        var viewModel = CreateConversation(new MessageService(new ApiClient(http)));
        await viewModel.ActivateAsync();

        Tick();

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.ErrorMessage, Does.Contain("timed out"));
            Assert.That(viewModel.IsBusy, Is.False);
        });
        await viewModel.DeactivateAsync();
    }

    [Test]
    public async Task InboxLoadMore_NotifiesAfterBusyAndPollingKeepsRowsAndCursor()
    {
        var first = Summary("first", 4);
        var second = Summary("second", 3);
        var third = Summary("third", 2);
        var newest = Summary("newest", 6);
        var updatedSecond = Summary("second", 5) with { UnreadCount = 2 };
        _conversations.SetupSequence(service => service.GetConversationsAsync(20, null, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(InboxPage([first], first))
            .ReturnsAsync(InboxPage([newest, updatedSecond, updatedSecond], updatedSecond));
        _conversations.Setup(service => service.GetConversationsAsync(20, first.UpdatedAt, first.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(InboxPage([second], second));
        _conversations.Setup(service => service.GetConversationsAsync(20, updatedSecond.UpdatedAt, updatedSecond.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(InboxPage([second, third, first]));
        _conversations.Setup(service => service.GetConversationsAsync(20, second.UpdatedAt, second.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(InboxPage([second, third, first]));
        var viewModel = new ConversationsViewModel(_conversations.Object, _metadata.Object, _realtime.Object,
            _session.Object, Mock.Of<INavigationService>());
        var states = new List<bool>();
        viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(viewModel.CanLoadMore))
            {
                states.Add(viewModel.CanLoadMore);
            }
        };

        await viewModel.ActivateAsync();
        Assert.That(states, Is.EqualTo(new[] { false, false, true }));
        await viewModel.LoadMoreAsync();
        Tick();
        Assert.That(viewModel.Conversations.Select(row => row.ConversationId), Is.EqualTo(new[] { newest.Id, second.Id, first.Id }));
        Assert.That(viewModel.Conversations[1].UnreadCount, Is.EqualTo(2));
        await viewModel.LoadMoreAsync();
        Assert.Multiple(() =>
        {
            Assert.That(viewModel.Conversations.Select(row => row.ConversationId), Is.EqualTo(new[] { newest.Id, second.Id, first.Id, third.Id }));
            Assert.That(viewModel.CanLoadMore, Is.False);
        });
        await viewModel.DeactivateAsync();
    }

    [Test]
    public async Task InboxPolling_UpdatesPaginationCursorWhenNewHeadPageHasMoreRows()
    {
        var initial = Summary("initial", 1);
        var head = Summary("head", 5);
        _conversations.SetupSequence(service => service.GetConversationsAsync(20, null, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(InboxPage([initial]))
            .ReturnsAsync(InboxPage([head], head));
        _conversations.Setup(service => service.GetConversationsAsync(20, head.UpdatedAt, head.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(InboxPage([initial]));
        var viewModel = new ConversationsViewModel(_conversations.Object, _metadata.Object, _realtime.Object,
            _session.Object, Mock.Of<INavigationService>());

        await viewModel.ActivateAsync();
        Tick();
        await viewModel.LoadMoreAsync();

        Assert.That(viewModel.Conversations.Select(row => row.ConversationId), Is.EqualTo(new[] { "head", "initial" }));
        await viewModel.DeactivateAsync();
    }

    [Test]
    public async Task InboxPolling_AfterLoadingTwoPagesKeepsCursorForThirdPage()
    {
        var firstPage = Enumerable.Range(0, 20).Select(index => Summary($"first-{index}", 100 - index)).ToArray();
        var secondPage = Enumerable.Range(0, 20).Select(index => Summary($"second-{index}", 80 - index)).ToArray();
        var thirdPage = Enumerable.Range(0, 20).Select(index => Summary($"third-{index}", 60 - index)).ToArray();
        var firstCursor = firstPage[^1];
        var secondCursor = secondPage[^1];
        _conversations.SetupSequence(service => service.GetConversationsAsync(20, null, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(InboxPage(firstPage, firstCursor))
            .ReturnsAsync(InboxPage(firstPage, firstCursor));
        _conversations.Setup(service => service.GetConversationsAsync(20, firstCursor.UpdatedAt, firstCursor.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(InboxPage(secondPage, secondCursor));
        _conversations.Setup(service => service.GetConversationsAsync(20, secondCursor.UpdatedAt, secondCursor.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(InboxPage(thirdPage));
        var viewModel = new ConversationsViewModel(_conversations.Object, _metadata.Object, _realtime.Object,
            _session.Object, Mock.Of<INavigationService>());

        await viewModel.ActivateAsync();
        await viewModel.LoadMoreAsync();
        Tick();
        while (viewModel.IsBusy)
        {
            await Task.Delay(1);
        }
        await viewModel.LoadMoreAsync();

        Assert.That(viewModel.Conversations, Has.Count.EqualTo(60));
        Assert.That(viewModel.Conversations.Select(row => row.ConversationId), Does.Contain(thirdPage[0].Id));
        await viewModel.DeactivateAsync();
    }

    [Test]
    public async Task InboxPolling_MergesNewConversationsBeyondPageSize()
    {
        var existing = Summary("existing", 1);
        var headPage = Enumerable.Range(0, 20).Select(index => Summary($"new-{index}", 100 - index)).ToArray();
        var overflow = Enumerable.Range(0, 5).Select(index => Summary($"overflow-{index}", 50 - index)).ToArray();
        var headCursor = headPage[^1];
        var overflowPage = overflow.Append(existing).ToArray();
        _conversations.SetupSequence(service => service.GetConversationsAsync(20, null, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(InboxPage([existing]))
            .ReturnsAsync(InboxPage(headPage, headCursor));
        _conversations.Setup(service => service.GetConversationsAsync(20, headCursor.UpdatedAt, headCursor.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(InboxPage(overflowPage));
        var viewModel = new ConversationsViewModel(_conversations.Object, _metadata.Object, _realtime.Object,
            _session.Object, Mock.Of<INavigationService>());

        await viewModel.ActivateAsync();
        Tick();
        while (viewModel.IsBusy)
        {
            await Task.Delay(1);
        }

        Assert.That(viewModel.Conversations, Has.Count.EqualTo(26));
        Assert.That(viewModel.HasMore, Is.True);
        await viewModel.LoadMoreAsync();

        Assert.That(viewModel.Conversations, Has.Count.EqualTo(26));
        Assert.That(viewModel.HasMore, Is.False);
        await viewModel.DeactivateAsync();
    }

    [Test]
    public async Task TimelinePolling_RemovesMessagesDeletedFromServerSnapshot()
    {
        _messages.SetupSequence(service => service.GetMessagesAsync(ConversationId, 30, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(MessagePage([Message(2), Message(1)]))
            .ReturnsAsync(MessagePage([Message(2)]));
        var viewModel = CreateConversation();

        await viewModel.ActivateAsync();
        Tick();

        Assert.That(viewModel.Messages.Select(message => message.Sequence), Is.EqualTo(new long[] { 2 }));
        await viewModel.DeactivateAsync();
    }

    [Test]
    public async Task TimelinePolling_WhenConversationWasDeleted_ClearsLoadedHistory()
    {
        _messages.Setup(service => service.GetMessagesAsync(ConversationId, 30, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(MessagePage([Message(1)]));
        _conversations.SetupSequence(service => service.GetConversationDetailAsync(ConversationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ChatResult<ConversationDetailModel>.Success(Detail()))
            .ReturnsAsync(ChatResult<ConversationDetailModel>.Failure("Not found", isNotFound: true));
        var viewModel = CreateConversation();

        await viewModel.ActivateAsync();
        Tick();

        Assert.That(viewModel.Messages, Is.Empty);
        await viewModel.DeactivateAsync();
    }

    [Test]
    public async Task TimelinePolling_WithThirtyOneMessagesPreservesSnapshotAndLoadedOlderPage()
    {
        var newestPage = Enumerable.Range(2, 30).Reverse().Select(sequence => Message(sequence)).ToArray();
        _messages.Setup(service => service.GetMessagesAsync(ConversationId, 30, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(MessagePage(newestPage, 2));
        _messages.Setup(service => service.GetMessagesAsync(ConversationId, 30, 2, It.IsAny<CancellationToken>()))
            .ReturnsAsync(MessagePage([Message(1)]));
        var viewModel = CreateConversation();

        await viewModel.ActivateAsync();
        await TickAndWaitAsync(viewModel);
        await TickAndWaitAsync(viewModel);
        Assert.That(viewModel.Messages.Select(message => message.Sequence), Is.EqualTo(Enumerable.Range(2, 30)));

        await viewModel.LoadOlderAsync();
        await TickAndWaitAsync(viewModel);

        Assert.That(viewModel.Messages.Select(message => message.Sequence), Is.EqualTo(Enumerable.Range(1, 31)));
        await viewModel.DeactivateAsync();
    }

    [Test]
    public async Task TimelinePolling_PreservesOlderPagesAndMarksReadOnlyAfterSequenceAdvances()
    {
        _messages.SetupSequence(service => service.GetMessagesAsync(ConversationId, 30, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(MessagePage([Message(4), Message(3)], 3))
            .ReturnsAsync(MessagePage([Message(4), Message(3)], 3))
            .ReturnsAsync(MessagePage([Message(5), Message(4), Message(4)], 4))
            .ReturnsAsync(MessagePage([Message(5), Message(4)], 4));
        _messages.Setup(service => service.GetMessagesAsync(ConversationId, 30, 3, It.IsAny<CancellationToken>()))
            .ReturnsAsync(MessagePage([Message(2)], 2));
        _messages.Setup(service => service.GetMessagesAsync(ConversationId, 30, 4, It.IsAny<CancellationToken>()))
            .ReturnsAsync(MessagePage([Message(3)], 3));
        _messages.Setup(service => service.GetMessagesAsync(ConversationId, 30, 2, It.IsAny<CancellationToken>()))
            .ReturnsAsync(MessagePage([Message(1)]));
        var viewModel = CreateConversation();

        await viewModel.ActivateAsync();
        await viewModel.LoadOlderAsync();
        await TickAndWaitAsync(viewModel);
        await TickAndWaitAsync(viewModel);
        await TickAndWaitAsync(viewModel);
        Assert.That(viewModel.Messages.Select(message => message.Sequence), Is.EqualTo(new long[] { 2, 3, 4, 5 }));
        _messages.Verify(service => service.GetMessagesAsync(ConversationId, 30, 2, It.IsAny<CancellationToken>()), Times.Never);
        await viewModel.LoadOlderAsync();
        Assert.That(viewModel.Messages.Select(message => message.Sequence), Is.EqualTo(new long[] { 1, 2, 3, 4, 5 }));
        _conversations.Verify(service => service.MarkAsReadAsync(ConversationId, 4, It.IsAny<CancellationToken>()), Times.Once);
        _conversations.Verify(service => service.MarkAsReadAsync(ConversationId, 5, It.IsAny<CancellationToken>()), Times.Once);
        _conversations.Verify(service => service.MarkAsReadAsync(ConversationId, It.IsAny<long>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
        await viewModel.DeactivateAsync();
    }

    [Test]
    public async Task TimelinePolling_WhenNewMessagesSpanPages_LoadsTheGapBeforeMarkingRead()
    {
        _messages.SetupSequence(service => service.GetMessagesAsync(ConversationId, 30, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(MessagePage([Message(3), Message(2)], 2))
            .ReturnsAsync(MessagePage([Message(7), Message(6)], 6));
        _messages.Setup(service => service.GetMessagesAsync(ConversationId, 30, 6, It.IsAny<CancellationToken>()))
            .ReturnsAsync(MessagePage([Message(5), Message(4)], 4));
        _messages.Setup(service => service.GetMessagesAsync(ConversationId, 30, 4, It.IsAny<CancellationToken>()))
            .ReturnsAsync(MessagePage([Message(3), Message(2)]));
        _messages.Setup(service => service.GetMessagesAsync(ConversationId, 30, 2, It.IsAny<CancellationToken>()))
            .ReturnsAsync(MessagePage([Message(1)]));
        var viewModel = CreateConversation();

        await viewModel.ActivateAsync();
        await TickAndWaitAsync(viewModel);

        Assert.That(viewModel.Messages.Select(message => message.Sequence), Is.EqualTo(new long[] { 2, 3, 4, 5, 6, 7 }));
        _messages.Verify(service => service.GetMessagesAsync(ConversationId, 30, 2, It.IsAny<CancellationToken>()), Times.Never);
        _conversations.Verify(service => service.MarkAsReadAsync(ConversationId, 7, It.IsAny<CancellationToken>()), Times.Once);
        await viewModel.LoadOlderAsync();
        Assert.That(viewModel.Messages[0].Sequence, Is.EqualTo(1));
        await viewModel.DeactivateAsync();
    }

    [Test]
    public async Task TimelinePolling_WhenReadUpdateFails_RetriesUntilServerAcknowledges()
    {
        _messages.Setup(service => service.GetMessagesAsync(ConversationId, 30, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(MessagePage([Message(1)]));
        _conversations.SetupSequence(service => service.MarkAsReadAsync(ConversationId, 1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ChatResult<ConversationDetailModel>.Failure("The chat request timed out."))
            .ReturnsAsync(ChatResult<ConversationDetailModel>.Success(Detail()));
        var viewModel = CreateConversation();

        await viewModel.ActivateAsync();
        Tick();
        Tick();

        _conversations.Verify(service => service.MarkAsReadAsync(ConversationId, 1, It.IsAny<CancellationToken>()), Times.Exactly(2));
        await viewModel.DeactivateAsync();
    }

    [Test]
    public async Task PollingAfterLostSendResponse_ReconcilesOnlyMatchingSenderAndClientId()
    {
        string? clientId = null;
        _messages.Setup(service => service.SendMessageAsync(ConversationId, It.IsAny<string>(), "Hello", It.IsAny<CancellationToken>()))
            .ReturnsAsync((string _, string id, string _, CancellationToken _) =>
            {
                clientId = id;
                return ChatResult<ChatMessageModel>.Failure("The chat request timed out.");
            });

        using var http = new HttpClient(new ChatHandler((_, _) => JsonAsync(clientId is null
            ? """{"items":[],"hasMore":false}"""
            : System.Text.Json.JsonSerializer.Serialize(new
            {
                items = new[]
                {
                    Message(2) with { ClientMessageId = clientId },
                    Message(1) with { ClientMessageId = clientId, SenderId = _tenantId, Content = "Hello" }
                },
                hasMore = false
            }, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)))))
        {
            BaseAddress = new Uri("https://example.test/")
        };
        var service = new MessageService(new ApiClient(http));
        _messages.Setup(mock => mock.GetMessagesAsync(ConversationId, 30, null, It.IsAny<CancellationToken>()))
            .Returns((string id, int limit, long? before, CancellationToken token) => service.GetMessagesAsync(id, limit, before, token));
        var viewModel = CreateConversation();

        await viewModel.ActivateAsync();
        viewModel.Draft = "Hello";
        await viewModel.SendCommand.ExecuteAsync(null);
        var optimistic = viewModel.Messages.Single();
        Assert.That(optimistic.IsFailed, Is.True);

        Tick();
        Tick();

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.Messages.Select(message => message.Id), Is.EqualTo(new[] { "message-1", "message-2" }));
            Assert.That(viewModel.Messages[0], Is.SameAs(optimistic));
            Assert.That(optimistic.DeliveryStatus, Is.EqualTo(ChatMessageDeliveryStatus.Sent));
        });
        await viewModel.DeactivateAsync();
    }

    [Test]
    public async Task RetrySend_ReusesClientIdAndConfirmsTheExistingBubble()
    {
        var attempts = new List<string>();
        _messages.Setup(service => service.SendMessageAsync(ConversationId, It.IsAny<string>(), "Hello", It.IsAny<CancellationToken>()))
            .ReturnsAsync((string _, string id, string _, CancellationToken _) =>
            {
                attempts.Add(id);
                return attempts.Count == 1
                    ? ChatResult<ChatMessageModel>.Failure("The chat request timed out.")
                    : ChatResult<ChatMessageModel>.Success(Message(1) with { SenderId = _tenantId, Content = "Hello" });
            });
        var viewModel = CreateConversation();
        viewModel.Draft = "Hello";
        await viewModel.SendCommand.ExecuteAsync(null);
        var optimistic = viewModel.Messages.Single();

        await viewModel.RetrySendCommand.ExecuteAsync(optimistic);

        Assert.Multiple(() =>
        {
            Assert.That(attempts, Is.EqualTo(new[] { optimistic.ClientMessageId, optimistic.ClientMessageId }));
            Assert.That(viewModel.Messages.Single(), Is.SameAs(optimistic));
            Assert.That(optimistic.Id, Is.EqualTo("message-1"));
            Assert.That(optimistic.DeliveryStatus, Is.EqualTo(ChatMessageDeliveryStatus.Sent));
        });
    }

    private ConversationViewModel CreateConversation(IMessageService? messageService = null) =>
        new(_conversations.Object, messageService ?? _messages.Object, _metadata.Object, _realtime.Object, _session.Object)
        {
            ConversationId = ConversationId
        };

    private void Tick() => _realtime.Raise(client => client.SyncTickReceived += null, EventArgs.Empty);

    private async Task TickAndWaitAsync(ConversationViewModel viewModel)
    {
        Tick();
        while (viewModel.IsBusy)
        {
            await Task.Delay(1);
        }
    }

    private ConversationDetailModel Detail() =>
        new(ConversationId, "room", _tenantId, _landlordId, null, null, null, 0, 0, 0, Now, Now);

    private ConversationSummaryModel Summary(string id, int time) =>
        new(id, "room", _tenantId, _landlordId, id, Now.AddMinutes(time), 1, 0, Now.AddMinutes(time));

    private ChatMessageModel Message(long sequence) =>
        new($"message-{sequence}", ConversationId, _landlordId, "Message", sequence, Now.AddMinutes(sequence));

    private static ChatResult<PagedConversationsResult> InboxPage(
        IReadOnlyList<ConversationSummaryModel> rows, ConversationSummaryModel? cursor = null) =>
        ChatResult<PagedConversationsResult>.Success(new(rows, cursor is not null, cursor?.UpdatedAt, cursor?.Id));

    private static ChatResult<PagedMessagesResult> MessagePage(IReadOnlyList<ChatMessageModel> rows, long? cursor = null) =>
        ChatResult<PagedMessagesResult>.Success(new(rows, cursor.HasValue, cursor));

    private static Task<HttpResponseMessage> JsonAsync(string json) =>
        Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        });

    private sealed class ChatHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            send(request, cancellationToken);
    }
}
