using System.Globalization;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.PageModels.Base;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Responses.Chat;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Chat.Core;
using RoomToRentRadar.Services.Navigation.Core;
using static RoomToRentRadarUnitTests.Services.Chat.ChatTestData;

namespace RoomToRentRadarUnitTests.PageModels;

/// <summary>SCR-CHAT-01 — US14 AC3 / UC-17 / BR-AUTH-07.</summary>
[TestFixture]
public class MessagesPageModelTests
{
    private static readonly DateTime Now = new(2026, 3, 10, 12, 0, 0, DateTimeKind.Utc);

    private IAppSession _session = null!;
    private INavigationService _navigation = null!;
    private IChatGateway _gateway = null!;
    private IChatRealtimeCoordinator _realtime = null!;
    private ChatUnreadState _unread = null!;

    [SetUp]
    public void SetUp()
    {
        LocalizedStrings.Instance.SetCulture(CultureInfo.GetCultureInfo("en-US"));
        _session = Substitute.For<IAppSession>();
        _session.CurrentRole.Returns("Student");
        _navigation = Substitute.For<INavigationService>();
        _gateway = Substitute.For<IChatGateway>();
        _realtime = Substitute.For<IChatRealtimeCoordinator>();
        _unread = new ChatUnreadState();
    }

    [TearDown]
    public void TearDown() => LocalizedStrings.Instance.SetCulture(CultureInfo.GetCultureInfo("en-US"));

    private MessagesPageModel NewVm() => new(_session, _navigation, _gateway, _realtime, _unread);

    private void GivenPage(int page, int total, params ConversationDto[] items) =>
        _gateway.ListMyConversationsAsync(page, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<ConversationDto>(items, total, page, 20));

    [Test]
    public async Task AppearAsync_Guest_ShowsInvitationAndNeverCallsApi()
    {
        _session.CurrentRole.Returns((string?)null);
        var vm = NewVm();

        await vm.AppearAsync();

        Assert.Multiple(() =>
        {
            Assert.That(vm.IsPromptVisible, Is.True);
            Assert.That(vm.IsListVisible, Is.False);
        });
        await _gateway.DidNotReceiveWithAnyArgs().ListMyConversationsAsync();
    }

    [Test]
    public async Task DismissPrompt_Guest_ShowsExplanationInsteadOfBlankPage()
    {
        _session.CurrentRole.Returns((string?)null);
        var vm = NewVm();
        await vm.AppearAsync();

        vm.DismissPromptCommand.Execute(null);

        Assert.Multiple(() =>
        {
            Assert.That(vm.IsPromptVisible, Is.False);
            Assert.That(vm.IsGuestDismissed, Is.True);
        });
    }

    [Test]
    public async Task AppearAsync_SignedIn_ShowsRowsNewestFirstAndFeedsUnreadState()
    {
        GivenPage(1, 2,
            Conversation("old", lastAtUtc: Now.AddDays(-2), unread: 0),
            Conversation("new", lastAtUtc: Now, unread: 3));
        var vm = NewVm();

        await vm.AppearAsync();

        Assert.Multiple(() =>
        {
            Assert.That(vm.State, Is.EqualTo(ViewState.Content));
            Assert.That(vm.Conversations.Select(c => c.Id), Is.EqualTo(new[] { "new", "old" }));
            Assert.That(_unread.TotalUnread, Is.EqualTo(3));
        });
    }

    [Test]
    public async Task AppearAsync_NoConversations_ShowsEmptyState()
    {
        GivenPage(1, 0);
        var vm = NewVm();

        await vm.AppearAsync();

        Assert.That(vm.State, Is.EqualTo(ViewState.Empty));
    }

    [Test]
    public async Task AppearAsync_NetworkFailureOnFirstLoad_ShowsErrorWithRetry()
    {
        _gateway.ListMyConversationsAsync(1, 20, Arg.Any<CancellationToken>())
            .Throws(new ApiException("offline", 0, ApiErrorCodes.NetworkError));
        var vm = NewVm();

        await vm.AppearAsync();

        Assert.Multiple(() =>
        {
            Assert.That(vm.State, Is.EqualTo(ViewState.Error));
            Assert.That(vm.ErrorMessage, Is.Not.Empty);
        });
    }

    [Test]
    public async Task AppearAsync_ReturningWithRefreshFailure_KeepsExistingRows()
    {
        GivenPage(1, 1, Conversation("a", lastAtUtc: Now));
        var vm = NewVm();
        await vm.AppearAsync();

        _gateway.ListMyConversationsAsync(1, 20, Arg.Any<CancellationToken>())
            .Throws(new ApiException("boom", System.Net.HttpStatusCode.InternalServerError, "INTERNAL_ERROR"));
        await vm.AppearAsync();

        Assert.Multiple(() =>
        {
            Assert.That(vm.Conversations, Has.Count.EqualTo(1));
            Assert.That(vm.State, Is.EqualTo(ViewState.Content));
        });
    }

    [Test]
    public async Task LoadMore_AppendsNextPageOnce()
    {
        _gateway.ListMyConversationsAsync(1, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<ConversationDto>([Conversation("a", lastAtUtc: Now)], 40, 1, 20));
        _gateway.ListMyConversationsAsync(2, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<ConversationDto>([Conversation("b", lastAtUtc: Now.AddDays(-1))], 40, 2, 20));
        var vm = NewVm();
        await vm.AppearAsync();

        await vm.LoadMoreCommand.ExecuteAsync(null);
        await vm.LoadMoreCommand.ExecuteAsync(null);

        Assert.That(vm.Conversations.Select(c => c.Id), Is.EqualTo(new[] { "a", "b" }));
        await _gateway.Received(1).ListMyConversationsAsync(2, 20, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task OpenConversation_NavigatesWithEscapedIdAndIgnoresDoubleTap()
    {
        GivenPage(1, 1, Conversation("conv 1", lastAtUtc: Now));
        var vm = NewVm();
        await vm.AppearAsync();
        var row = vm.Conversations[0];

        await vm.OpenConversationCommand.ExecuteAsync(row);
        await vm.OpenConversationCommand.ExecuteAsync(row);

        await _navigation.Received(1).GoToAsync("chat/conversation?id=conv%201");
    }

    [Test]
    public async Task RealtimeMessage_ForListedConversation_UpdatesPreviewBadgeAndMovesRowToTop()
    {
        GivenPage(1, 2,
            Conversation("a", preview: "old a", lastAtUtc: Now),
            Conversation("b", preview: "old b", lastAtUtc: Now.AddHours(-1)));
        var vm = NewVm();
        await vm.AppearAsync();

        var msg = Message("m1", Other, Now.AddMinutes(5), "Is it still free?", conversationId: "b");
        _realtime.MessageReceived += Raise.Event<EventHandler<ChatMessageEvent>>(_realtime, new ChatMessageEvent(msg, false));

        var top = vm.Conversations[0];
        Assert.Multiple(() =>
        {
            Assert.That(top.Id, Is.EqualTo("b"));
            Assert.That(top.PreviewText, Is.EqualTo("Is it still free?"));
            Assert.That(top.UnreadCount, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task RealtimeMessage_WhileThatConversationIsOpen_DoesNotCountAsUnread()
    {
        GivenPage(1, 1, Conversation("a", lastAtUtc: Now));
        _realtime.ActiveConversationId.Returns("a");
        var vm = NewVm();
        await vm.AppearAsync();

        var msg = Message("m1", Other, Now.AddMinutes(1), conversationId: "a");
        _realtime.MessageReceived += Raise.Event<EventHandler<ChatMessageEvent>>(_realtime, new ChatMessageEvent(msg, false));

        Assert.That(vm.Conversations[0].UnreadCount, Is.Zero);
    }

    [Test]
    public async Task Disappear_StopsListeningToRealtimeEvents()
    {
        GivenPage(1, 1, Conversation("a", preview: "keep", lastAtUtc: Now));
        var vm = NewVm();
        await vm.AppearAsync();
        vm.Disappear();

        var msg = Message("m1", Other, Now.AddMinutes(1), "ignored", conversationId: "a");
        _realtime.MessageReceived += Raise.Event<EventHandler<ChatMessageEvent>>(_realtime, new ChatMessageEvent(msg, false));

        Assert.That(vm.Conversations[0].PreviewText, Is.EqualTo("keep"));
    }

    [Test]
    public async Task Reconnected_RefetchesTheList()
    {
        GivenPage(1, 1, Conversation("a", lastAtUtc: Now));
        var vm = NewVm();
        await vm.AppearAsync();
        _gateway.ClearReceivedCalls();

        _realtime.Reconnected += Raise.Event<EventHandler>(_realtime, EventArgs.Empty);
        await Task.Delay(50);

        await _gateway.Received(1).ListMyConversationsAsync(1, 20, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task AppearAsync_ReturningWithRefreshFailure_SyncsRowUnreadWithChatUnreadState()
    {
        GivenPage(1, 1, Conversation("a", lastAtUtc: Now, unread: 3));
        var vm = NewVm();
        await vm.AppearAsync();
        Assert.That(vm.Conversations[0].UnreadCount, Is.EqualTo(3));

        _unread.MarkRead("a");
        _gateway.ListMyConversationsAsync(1, 20, Arg.Any<CancellationToken>())
            .Throws(new ApiException("boom", System.Net.HttpStatusCode.InternalServerError, "INTERNAL_ERROR"));

        await vm.AppearAsync();

        Assert.Multiple(() =>
        {
            Assert.That(vm.Conversations[0].UnreadCount, Is.Zero);
            Assert.That(vm.Conversations[0].HasUnread, Is.False);
        });
    }

    [Test]
    public async Task SetCulture_LiveLanguageSwitch_RefreshesPageAndItemLocalizedText()
    {
        GivenPage(1, 1, Conversation("a", preview: null, lastAtUtc: Now.AddDays(-2), unread: 2));
        var vm = NewVm();
        await vm.AppearAsync();

        var enTitle = vm.PageTitle;
        var enPreview = vm.Conversations[0].PreviewText;

        LocalizedStrings.Instance.SetCulture(CultureInfo.GetCultureInfo("vi-VN"));

        Assert.Multiple(() =>
        {
            Assert.That(vm.PageTitle, Is.Not.EqualTo(enTitle));
            Assert.That(vm.PageTitle, Is.EqualTo(AppResources.GetString("Messages_Title", CultureInfo.GetCultureInfo("vi-VN"))));
            Assert.That(vm.Conversations[0].PreviewText, Is.Not.EqualTo(enPreview));
            Assert.That(vm.Conversations[0].PreviewText, Is.EqualTo(AppResources.GetString("Chat_NoMessagesYet", CultureInfo.GetCultureInfo("vi-VN"))));
        });
    }

    [Test]
    public async Task LoadMoreAsync_SubsequentRefreshFailure_PreservesPageTwoUnreadCount()
    {
        _gateway.ListMyConversationsAsync(1, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<ConversationDto>([Conversation("a", lastAtUtc: Now, unread: 1)], 40, 1, 20));
        _gateway.ListMyConversationsAsync(2, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<ConversationDto>([Conversation("b", lastAtUtc: Now.AddMinutes(-10), unread: 2)], 40, 2, 20));

        var vm = NewVm();
        await vm.AppearAsync();
        await vm.LoadMoreCommand.ExecuteAsync(null);

        _gateway.ListMyConversationsAsync(1, 20, Arg.Any<CancellationToken>())
            .Throws(new ApiException("boom", System.Net.HttpStatusCode.InternalServerError, "INTERNAL_ERROR"));

        await vm.AppearAsync();

        var pageTwoRow = vm.Conversations.Single(c => c.Id == "b");
        Assert.Multiple(() =>
        {
            Assert.That(pageTwoRow.UnreadCount, Is.EqualTo(2));
            Assert.That(pageTwoRow.HasUnread, Is.True);
            Assert.That(_unread.TotalUnread, Is.EqualTo(3));
        });
    }
}
