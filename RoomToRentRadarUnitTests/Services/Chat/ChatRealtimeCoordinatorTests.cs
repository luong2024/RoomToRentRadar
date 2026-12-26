using Microsoft.Extensions.Logging;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Responses.Auth;
using RoomToRentRadar.Ports.Contracts.Responses.Chat;
using RoomToRentRadar.Services.Chat.Core;
using RoomToRentRadar.Services.Favourites.Core;
using RoomToRentRadar.Services.Navigation.Core;
using static RoomToRentRadarUnitTests.Services.Chat.ChatTestData;

namespace RoomToRentRadarUnitTests.Services.Chat;

[TestFixture]
public class ChatRealtimeCoordinatorTests
{
    private IChatRealtimeConnection _connection = null!;
    private IAppSession _session = null!;
    private ISessionStore _store = null!;
    private IChatGateway _gateway = null!;
    private ChatUnreadState _unread = null!;
    private IDelayProvider _delay = null!;
    private RecordingLogger<ChatRealtimeCoordinator> _logger = null!;
    private ChatRealtimeCoordinator _sut = null!;
    private ChatConnectionState _state;

    private sealed class InlineDispatcher : IUiDispatcher
    {
        public void Post(Action action) => action();
    }

    [SetUp]
    public void SetUp()
    {
        _state = ChatConnectionState.Disconnected;
        _connection = Substitute.For<IChatRealtimeConnection>();
        _connection.State.Returns(_ => _state);
        _connection.StartAsync(Arg.Any<CancellationToken>()).Returns(_ =>
        {
            _state = ChatConnectionState.Connected;
            return Task.CompletedTask;
        });
        _connection.StopAsync(Arg.Any<CancellationToken>()).Returns(_ =>
        {
            _state = ChatConnectionState.Disconnected;
            return Task.CompletedTask;
        });

        _session = Substitute.For<IAppSession>();
        _session.CurrentRole.Returns("Student");
        _store = Substitute.For<ISessionStore>();
        _store.GetCachedUserProfileAsync(Arg.Any<CancellationToken>())
            .Returns(new UserProfileDto(Me, "me@x.vn", "Me", "Student", "Local", null, null, false, DateTime.UtcNow));
        _gateway = Substitute.For<IChatGateway>();
        _unread = new ChatUnreadState();
        _delay = Substitute.For<IDelayProvider>();
        _delay.DelayAsync(Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        _logger = new RecordingLogger<ChatRealtimeCoordinator>();

        _sut = new ChatRealtimeCoordinator(_connection, _session, _store, _gateway, _unread, new InlineDispatcher(), _delay, _logger);
    }

    [TearDown]
    public async Task TearDownAsync()
    {
        _sut.Dispose();
        await _connection.DisposeAsync();
    }

    [Test]
    public async Task Start_DelayedUnexpectedFailure_LogsOnceAndCanRestart()
    {
        var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var failure = new NullReferenceException("private startup detail");
        _connection.StartAsync(Arg.Any<CancellationToken>()).Returns(
            _ => pending.Task,
            _ =>
            {
                _state = ChatConnectionState.Connected;
                return Task.CompletedTask;
            });

        _sut.Start();
        await _connection.Received(1).StartAsync(Arg.Any<CancellationToken>());
        Assert.That(_logger.Entries, Is.Empty);
        pending.SetException(failure);

        await _logger.AssertSingleSafeErrorAsync(nameof(ChatRealtimeCoordinator.ReconcileAsync), failure);
        _sut.Start();
        await _connection.Received(2).StartAsync(Arg.Any<CancellationToken>());
        Assert.That(_state, Is.EqualTo(ChatConnectionState.Connected));
        Assert.That(_logger.Entries, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task Start_RetryFailsUnexpectedly_LogsErrorAfterWarning()
    {
        var failure = new NullReferenceException("private retry detail");
        _connection.StartAsync(Arg.Any<CancellationToken>()).Returns(
            Task.FromException(new HttpRequestException("offline")),
            Task.FromException(failure),
            Task.CompletedTask);

        _sut.Start();

        await _logger.AssertSingleSafeErrorAsync("RetryLoopAsync", failure);
        Assert.That(_logger.Entries.Select(e => e.Level), Is.EqualTo(new[] { LogLevel.Warning, LogLevel.Error }));
        await _connection.Received(2).StartAsync(Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Connected_UnreadRefreshFailsUnexpectedly_LogsError()
    {
        var failure = new NullReferenceException("private unread detail");
        _unread.Set("a", 2);
        _gateway.ListMyConversationsAsync(1, 50, Arg.Any<CancellationToken>()).Throws(failure);

        _connection.StateChanged += Raise.Event<EventHandler<ChatConnectionState>>(_connection, ChatConnectionState.Connected);

        await _logger.AssertSingleSafeErrorAsync(nameof(ChatRealtimeCoordinator.RefreshUnreadAsync), failure);
        Assert.That(_unread.TotalUnread, Is.EqualTo(2));
    }

    [Test]
    public async Task Reconcile_SignedInAndForeground_StartsConnection()
    {
        await _sut.ReconcileAsync();

        await _connection.Received(1).StartAsync(Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Reconcile_Guest_DoesNotConnect()
    {
        _session.CurrentRole.Returns((string?)null);

        await _sut.ReconcileAsync();

        await _connection.DidNotReceive().StartAsync(Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task SetForegroundFalse_DisconnectsAndTrueReconnects()
    {
        await _sut.ReconcileAsync();

        _sut.SetForeground(false);
        await _sut.ReconcileAsync();
        await _connection.Received(1).StopAsync(Arg.Any<CancellationToken>());

        _sut.SetForeground(true);
        await _sut.ReconcileAsync();
        await _connection.Received(2).StartAsync(Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Reconcile_AfterSignOut_StopsAndClearsUnread()
    {
        await _sut.ReconcileAsync();
        _unread.Set("conv-1", 3);

        _session.CurrentRole.Returns((string?)null);
        await _sut.ReconcileAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_unread.TotalUnread, Is.Zero);
            Assert.That(_state, Is.EqualTo(ChatConnectionState.Disconnected));
        });
    }

    [Test]
    public async Task Reconcile_StartFails_RetriesWithBackOffUntilConnected()
    {
        var attempts = 0;
        _connection.StartAsync(Arg.Any<CancellationToken>()).Returns(_ =>
        {
            attempts++;
            if (attempts < 3)
            {
                return Task.FromException(new InvalidOperationException("down"));
            }

            _state = ChatConnectionState.Connected;
            return Task.CompletedTask;
        });

        await _sut.ReconcileAsync();
        await WaitUntilAsync(() => attempts >= 3);

        Assert.That(attempts, Is.EqualTo(3));
    }

    [Test]
    public async Task HubMessageFromOther_IncrementsUnreadUnlessConversationIsOpen()
    {
        await _sut.ReconcileAsync();
        ChatMessageEvent? seen = null;
        _sut.MessageReceived += (_, e) => seen = e;

        _connection.MessageReceived += Raise.Event<EventHandler<MessageDto>>(
            _connection, Message("m1", Other, DateTime.UtcNow, conversationId: "conv-1"));
        Assert.That(_unread.TotalUnread, Is.EqualTo(1));
        Assert.That(seen!.IsMine, Is.False);

        _sut.ActiveConversationId = "conv-1";
        _connection.MessageReceived += Raise.Event<EventHandler<MessageDto>>(
            _connection, Message("m2", Other, DateTime.UtcNow, conversationId: "conv-1"));
        Assert.That(_unread.TotalUnread, Is.EqualTo(1), "open conversation does not count");
    }

    [Test]
    public async Task HubMessageFromMe_IsFlaggedAsMineAndNotCounted()
    {
        await _sut.ReconcileAsync();
        ChatMessageEvent? seen = null;
        _sut.MessageReceived += (_, e) => seen = e;

        _connection.MessageReceived += Raise.Event<EventHandler<MessageDto>>(
            _connection, Message("m1", Me, DateTime.UtcNow));

        Assert.Multiple(() =>
        {
            Assert.That(seen!.IsMine, Is.True);
            Assert.That(_unread.TotalUnread, Is.Zero);
        });
    }

    [Test]
    public async Task ReconnectedAfterDrop_RaisesReconnectedAndRefreshesUnread()
    {
        await _sut.ReconcileAsync();
        _gateway.ListMyConversationsAsync(1, 50, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<ConversationDto>([Conversation("a", unread: 4)], 1, 1, 50));
        var reconnected = 0;
        _sut.Reconnected += (_, _) => reconnected++;

        _connection.StateChanged += Raise.Event<EventHandler<ChatConnectionState>>(_connection, ChatConnectionState.Reconnecting);
        _connection.StateChanged += Raise.Event<EventHandler<ChatConnectionState>>(_connection, ChatConnectionState.Connected);
        await WaitUntilAsync(() => _unread.TotalUnread == 4);

        Assert.Multiple(() =>
        {
            Assert.That(reconnected, Is.EqualTo(1));
            Assert.That(_unread.TotalUnread, Is.EqualTo(4));
        });
    }

    [Test]
    public async Task RefreshUnread_WhenGatewayFails_KeepsLastKnownBadge()
    {
        _unread.Set("a", 2);
        _gateway.ListMyConversationsAsync(1, 50, Arg.Any<CancellationToken>())
            .Throws(new HttpRequestException("offline"));

        await _sut.RefreshUnreadAsync();

        Assert.That(_unread.TotalUnread, Is.EqualTo(2));
    }

    [Test]
    public async Task GetCurrentUserId_ReturnsCachedProfileIdOrNullForGuest()
    {
        Assert.That(await _sut.GetCurrentUserIdAsync(), Is.EqualTo(Me));

        _session.CurrentRole.Returns((string?)null);
        Assert.That(await _sut.GetCurrentUserIdAsync(), Is.Null);
    }

    [Test]
    public async Task RefreshUnread_WhenGatewayFailsWithHttpError_LogsWarningAndKeepsBadge()
    {
        _unread.Set("a", 2);
        _gateway.ListMyConversationsAsync(1, 50, Arg.Any<CancellationToken>())
            .Throws(new HttpRequestException("offline"));

        await _sut.RefreshUnreadAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_unread.TotalUnread, Is.EqualTo(2));
            Assert.That(_logger.Warnings, Has.Count.EqualTo(1));
            Assert.That(_logger.Warnings[0].Exception, Is.InstanceOf<HttpRequestException>());
        });
    }

    [Test]
    public async Task RefreshUnread_WhenCallerCancels_RethrowsWithoutLogging()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        _gateway.ListMyConversationsAsync(1, 50, Arg.Any<CancellationToken>())
            .Throws(new OperationCanceledException(cts.Token));

        Assert.ThrowsAsync<OperationCanceledException>(async () => await _sut.RefreshUnreadAsync(cts.Token));
        await _gateway.Received(1).ListMyConversationsAsync(1, 50, cts.Token);
        Assert.That(_logger.Entries, Is.Empty);
    }

    [Test]
    public async Task RefreshUnread_WhenUnexpectedBugOccurs_PropagatesException()
    {
        _gateway.ListMyConversationsAsync(1, 50, Arg.Any<CancellationToken>())
            .Throws(new NullReferenceException("bug"));

        Assert.ThrowsAsync<NullReferenceException>(async () => await _sut.RefreshUnreadAsync());
        await _gateway.Received(1).ListMyConversationsAsync(1, 50, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Reconcile_WhenStartFailsTwiceWithExpectedErrors_LogsEachWarningAndRetriesUntilConnected()
    {
        var attempts = 0;
        _connection.StartAsync(Arg.Any<CancellationToken>()).Returns(_ =>
        {
            attempts++;
            if (attempts == 1)
            {
                return Task.FromException(new HttpRequestException("negotiate failed"));
            }

            if (attempts == 2)
            {
                return Task.FromException(new IOException("transport dropped"));
            }

            _state = ChatConnectionState.Connected;
            return Task.CompletedTask;
        });

        await _sut.ReconcileAsync();
        await WaitUntilAsync(() => attempts >= 3);

        Assert.Multiple(() =>
        {
            Assert.That(attempts, Is.EqualTo(3));
            Assert.That(_logger.Entries, Has.Count.EqualTo(2));
            Assert.That(_logger.Warnings, Has.Count.EqualTo(2));
            Assert.That(_logger.Warnings[0].Exception, Is.InstanceOf<HttpRequestException>());
            Assert.That(_logger.Warnings[1].Exception, Is.InstanceOf<IOException>());
        });
    }

    [Test]
    public async Task Reconcile_WhenUnexpectedBugOccurs_PropagatesExceptionAndReleasesLock()
    {
        var failFirst = true;
        _connection.StartAsync(Arg.Any<CancellationToken>()).Returns(_ =>
        {
            if (failFirst)
            {
                failFirst = false;
                return Task.FromException(new NullReferenceException("bug"));
            }

            _state = ChatConnectionState.Connected;
            return Task.CompletedTask;
        });

        Assert.ThrowsAsync<NullReferenceException>(async () => await _sut.ReconcileAsync());

        await _sut.ReconcileAsync();
        Assert.That(_state, Is.EqualTo(ChatConnectionState.Connected));
    }

    [Test]
    public async Task Reconcile_WhenStopFailsWithExpectedConnectionError_LogsWarningWithoutThrowing()
    {
        await _sut.ReconcileAsync();
        _connection.StopAsync(Arg.Any<CancellationToken>())
            .Throws(new IOException("socket closed"));

        _session.CurrentRole.Returns((string?)null);
        await _sut.ReconcileAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_logger.Warnings, Has.Count.EqualTo(1));
            Assert.That(_logger.Warnings[0].Exception, Is.InstanceOf<IOException>());
        });
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++)
        {
            await Task.Delay(20);
        }
    }
}
