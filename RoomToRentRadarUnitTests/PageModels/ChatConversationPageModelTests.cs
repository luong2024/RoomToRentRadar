using System.Globalization;
using System.Net;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.PageModels.Base;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Chat;
using RoomToRentRadar.Ports.Contracts.Responses.Chat;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Chat.Core;
using RoomToRentRadar.Services.Navigation.Core;
using RoomToRentRadarUnitTests.Services.Chat;
using static RoomToRentRadarUnitTests.Services.Chat.ChatTestData;

namespace RoomToRentRadarUnitTests.PageModels;

[TestFixture]
public class ChatConversationPageModelTests
{
    private static readonly DateTime T0 = new(2026, 3, 10, 9, 0, 0, DateTimeKind.Utc);

    private IChatGateway _gateway = null!;
    private IChatRealtimeCoordinator _realtime = null!;
    private ChatUnreadState _unread = null!;
    private INavigationService _navigation = null!;
    private RecordingLogger<ChatConversationPageModel> _logger = null!;

    [SetUp]
    public void SetUp()
    {
        LocalizedStrings.Instance.SetCulture(CultureInfo.GetCultureInfo("en-US"));
        _gateway = Substitute.For<IChatGateway>();
        _realtime = Substitute.For<IChatRealtimeCoordinator>();
        _realtime.GetCurrentUserIdAsync(Arg.Any<CancellationToken>()).Returns(Me);
        _unread = new ChatUnreadState();
        _navigation = Substitute.For<INavigationService>();
        _logger = new RecordingLogger<ChatConversationPageModel>();

        _gateway.GetConversationAsync("conv-1", Arg.Any<CancellationToken>()).Returns(Conversation());
        _gateway.GetConversationMessagesAsync("conv-1", null, 30, Arg.Any<CancellationToken>())
            .Returns(new MessagePage([Message("m2", Me, T0.AddMinutes(1)), Message("m1", Other, T0)], null));
    }

    [TearDown]
    public void TearDown() => LocalizedStrings.Instance.SetCulture(CultureInfo.GetCultureInfo("en-US"));

    private ChatConversationPageModel NewVm(string? id = "conv-1", string? roomId = null) =>
        new(_gateway, _realtime, _unread, _navigation, _logger) { ConversationId = id ?? string.Empty, RoomId = roomId ?? string.Empty };

    private static Task<MessageDto> Echo(NSubstitute.Core.CallInfo call, string id = "srv-1")
    {
        var req = call.Arg<SendMessageRequest>();
        return Task.FromResult(Message(id, Me, DateTime.UtcNow, req.Body, clientId: req.ClientMessageId));
    }

    [Test]
    public async Task AppearAsync_ExistingConversation_LoadsHistoryOldestFirstAndMarksRead()
    {
        _unread.Set("conv-1", 4);
        var vm = NewVm();

        await vm.AppearAsync();

        var messages = vm.Items.Where(i => i.IsMessage).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(vm.State, Is.EqualTo(ViewState.Content));
            Assert.That(messages.Select(m => m.Key), Is.EqualTo(new[] { "m1", "m2" }), "API is newest-first, UI is oldest-first");
            Assert.That(vm.OtherPartyName, Is.EqualTo("Nguyễn Thị Hoa"));
            Assert.That(vm.ShowComposer, Is.True);
            Assert.That(_unread.TotalUnread, Is.Zero);
        });
        await _gateway.Received(1).MarkConversationReadAsync("conv-1", Arg.Any<CancellationToken>());
        Assert.That(_realtime.ActiveConversationId, Is.EqualTo("conv-1"));
    }

    [Test]
    public async Task AppearAsync_FromRoom_StartsOrReopensConversation()
    {
        _gateway.StartConversationAsync("room-9", Arg.Any<CancellationToken>()).Returns(Conversation("conv-1", roomId: "room-9"));
        var vm = NewVm(id: null, roomId: "room-9");

        await vm.AppearAsync();

        Assert.Multiple(() =>
        {
            Assert.That(vm.ConversationId, Is.EqualTo("conv-1"));
            Assert.That(vm.State, Is.EqualTo(ViewState.Content));
        });
        await _gateway.Received(1).StartConversationAsync("room-9", Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task AppearAsync_RoomNotAvailable409_ShowsErrorWithoutCrash()
    {
        _gateway.StartConversationAsync("room-9", Arg.Any<CancellationToken>())
            .Throws(new ApiException("gone", HttpStatusCode.Conflict, "LISTING_NOT_AVAILABLE"));
        var vm = NewVm(id: null, roomId: "room-9");

        await vm.AppearAsync();

        Assert.Multiple(() =>
        {
            Assert.That(vm.State, Is.EqualTo(ViewState.Error));
            Assert.That(vm.ErrorMessage, Is.Not.Empty);
        });
    }

    [Test]
    public async Task AppearAsync_ConversationNotMine404_ShowsError()
    {
        _gateway.GetConversationAsync("conv-x", Arg.Any<CancellationToken>())
            .Throws(new ApiException("nope", HttpStatusCode.NotFound, "NOT_FOUND"));
        var vm = NewVm(id: "conv-x");

        await vm.AppearAsync();

        Assert.That(vm.State, Is.EqualTo(ViewState.Error));
    }

    [Test]
    public async Task AppearAsync_NotSignedIn_ShowsErrorInsteadOfCallingApi()
    {
        _realtime.GetCurrentUserIdAsync(Arg.Any<CancellationToken>()).Returns((string?)null);
        var vm = NewVm();

        await vm.AppearAsync();

        Assert.That(vm.State, Is.EqualTo(ViewState.Error));
        await _gateway.DidNotReceiveWithAnyArgs().GetConversationAsync(default!);
    }

    [Test]
    public async Task Send_Success_ShowsSendingThenSentAndClearsDraft()
    {
        SendMessageRequest? sent = null;
        _gateway.SendMessageAsync("conv-1", Arg.Any<SendMessageRequest>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                sent = call.Arg<SendMessageRequest>();
                return Echo(call);
            });
        var vm = NewVm();
        await vm.AppearAsync();

        vm.DraftText = "  Is it still available?  ";
        await vm.SendCommand.ExecuteAsync(null);

        var mine = vm.Items.Last(i => i.IsMineMessage);
        Assert.Multiple(() =>
        {
            Assert.That(sent!.Body, Is.EqualTo("Is it still available?"));
            Assert.That(Guid.TryParse(sent.ClientMessageId, out _), Is.True);
            Assert.That(mine.Status, Is.EqualTo(ChatMessageStatus.Sent));
            Assert.That(mine.Key, Is.EqualTo("srv-1"));
            Assert.That(vm.DraftText, Is.Empty);
        });
    }

    [Test]
    public async Task Send_WhitespaceOnly_CannotExecute()
    {
        var vm = NewVm();
        await vm.AppearAsync();

        vm.DraftText = "   ";

        Assert.That(vm.SendCommand.CanExecute(null), Is.False);
    }

    [Test]
    public async Task Send_RaisesScrollToEndSoMyMessageIsVisible()
    {
        _gateway.SendMessageAsync("conv-1", Arg.Any<SendMessageRequest>(), Arg.Any<CancellationToken>()).Returns(c => Echo(c));
        var vm = NewVm();
        await vm.AppearAsync();
        bool? animate = null;
        vm.ScrollToEndRequested += a => animate = a;

        vm.DraftText = "Hi";
        await vm.SendCommand.ExecuteAsync(null);

        Assert.That(animate, Is.True);
    }

    [Test]
    public async Task Send_Offline_MarksNotSentAndRetryReusesTheSameClientMessageId()
    {
        var ids = new List<string>();
        var offline = true;
        _gateway.SendMessageAsync("conv-1", Arg.Any<SendMessageRequest>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                ids.Add(call.Arg<SendMessageRequest>().ClientMessageId);
                return offline
                    ? Task.FromException<MessageDto>(new ApiException("offline", 0, ApiErrorCodes.NetworkError))
                    : Echo(call);
            });
        var vm = NewVm();
        await vm.AppearAsync();

        vm.DraftText = "Hello";
        await vm.SendCommand.ExecuteAsync(null);
        var item = vm.Items.Last(i => i.IsMineMessage);
        Assert.Multiple(() =>
        {
            Assert.That(item.Status, Is.EqualTo(ChatMessageStatus.NotSent));
            Assert.That(vm.HasBanner, Is.False, "offline is explained by the bubble itself");
        });

        offline = false;
        await vm.RetrySendCommand.ExecuteAsync(item);

        Assert.Multiple(() =>
        {
            Assert.That(ids, Has.Count.EqualTo(2));
            Assert.That(ids[1], Is.EqualTo(ids[0]));
            Assert.That(item.Status, Is.EqualTo(ChatMessageStatus.Sent));
            Assert.That(vm.Items.Count(i => i.IsMineMessage), Is.EqualTo(2), "mine from history + the retried one");
        });
    }

    [Test]
    public async Task Send_RoomNoLongerAvailable409_ShowsBannerAndHidesComposer()
    {
        _gateway.SendMessageAsync("conv-1", Arg.Any<SendMessageRequest>(), Arg.Any<CancellationToken>())
            .Throws(new ApiException("closed", HttpStatusCode.Conflict, "LISTING_NOT_AVAILABLE"));
        var vm = NewVm();
        await vm.AppearAsync();

        vm.DraftText = "Hi";
        await vm.SendCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(vm.HasBanner, Is.True);
            Assert.That(vm.ShowComposer, Is.False);
            Assert.That(vm.ShowCannotSendNotice, Is.True);
        });
    }

    [Test]
    public async Task Send_RateLimited429_ShowsBannerAndKeepsMessageForRetry()
    {
        _gateway.SendMessageAsync("conv-1", Arg.Any<SendMessageRequest>(), Arg.Any<CancellationToken>())
            .Throws(new ApiException("slow down", HttpStatusCode.TooManyRequests, "RATE_LIMITED"));
        var vm = NewVm();
        await vm.AppearAsync();

        vm.DraftText = "Hi";
        await vm.SendCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(vm.HasBanner, Is.True);
            Assert.That(vm.Items.Last(i => i.IsMineMessage).Status, Is.EqualTo(ChatMessageStatus.NotSent));
            Assert.That(vm.ShowComposer, Is.True);
        });
    }

    [Test]
    public async Task AppearAsync_CannotSendConversation_HidesComposerButKeepsHistory()
    {
        _gateway.GetConversationAsync("conv-1", Arg.Any<CancellationToken>()).Returns(Conversation(canSend: false));
        var vm = NewVm();

        await vm.AppearAsync();

        Assert.Multiple(() =>
        {
            Assert.That(vm.ShowComposer, Is.False);
            Assert.That(vm.ShowCannotSendNotice, Is.True);
            Assert.That(vm.Items.Count(i => i.IsMessage), Is.EqualTo(2));
        });
    }

    [Test]
    public async Task RealtimeMessage_FromOther_AppendsAndMarksRead()
    {
        var vm = NewVm();
        await vm.AppearAsync();
        _gateway.ClearReceivedCalls();

        var msg = Message("m3", Other, T0.AddMinutes(5), "Yes, still free");
        _realtime.MessageReceived += Raise.Event<EventHandler<ChatMessageEvent>>(_realtime, new ChatMessageEvent(msg, false));

        Assert.That(vm.Items.Last().Key, Is.EqualTo("m3"));
        await _gateway.Received(1).MarkConversationReadAsync("conv-1", Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task RealtimeMessage_ForAnotherConversation_IsIgnored()
    {
        var vm = NewVm();
        await vm.AppearAsync();
        var before = vm.Items.Count;

        var msg = Message("x1", Other, T0.AddMinutes(5), conversationId: "conv-2");
        _realtime.MessageReceived += Raise.Event<EventHandler<ChatMessageEvent>>(_realtime, new ChatMessageEvent(msg, false));

        Assert.That(vm.Items, Has.Count.EqualTo(before));
    }

    [Test]
    public async Task RealtimeEchoOfMyOwnSend_DoesNotDuplicateTheBubble()
    {
        _gateway.SendMessageAsync("conv-1", Arg.Any<SendMessageRequest>(), Arg.Any<CancellationToken>()).Returns(c => Echo(c));
        var vm = NewVm();
        await vm.AppearAsync();
        vm.DraftText = "Hi";
        await vm.SendCommand.ExecuteAsync(null);
        var mine = vm.Items.Last(i => i.IsMineMessage);
        var count = vm.Items.Count;

        var echo = Message("srv-1", Me, DateTime.UtcNow, "Hi", clientId: mine.ClientMessageId);
        _realtime.MessageReceived += Raise.Event<EventHandler<ChatMessageEvent>>(_realtime, new ChatMessageEvent(echo, true));

        Assert.That(vm.Items, Has.Count.EqualTo(count));
    }

    [Test]
    public async Task ConversationRead_FromOtherParty_MarksMyMessagesRead()
    {
        var vm = NewVm();
        await vm.AppearAsync();

        _realtime.ConversationRead += Raise.Event<EventHandler<ConversationReadEvent>>(
            _realtime, new ConversationReadEvent("conv-1", "landlord-1", T0.AddHours(1)));

        Assert.That(vm.Items.Single(i => i.IsMineMessage).IsRead, Is.True);
    }

    [Test]
    public async Task LoadOlder_PrependsHistoryAndTellsThePageHowManyRowsWereAdded()
    {
        _gateway.GetConversationMessagesAsync("conv-1", null, 30, Arg.Any<CancellationToken>())
            .Returns(new MessagePage([Message("m2", Me, T0.AddDays(1))], "cursor-1"));
        _gateway.GetConversationMessagesAsync("conv-1", "cursor-1", 30, Arg.Any<CancellationToken>())
            .Returns(new MessagePage([Message("m1", Other, T0)], null));
        var vm = NewVm();
        await vm.AppearAsync();
        Assert.That(vm.HasMoreOlder, Is.True);
        var inserted = -1;
        vm.OlderRowsInserted += n => inserted = n;

        await vm.LoadOlderCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(vm.Items.Where(i => i.IsMessage).Select(i => i.Key), Is.EqualTo(new[] { "m1", "m2" }));
            Assert.That(vm.HasMoreOlder, Is.False);
            Assert.That(inserted, Is.EqualTo(2), "message + its day separator");
        });
    }

    [Test]
    public async Task LoadOlder_Failure_ShowsRetryAndDoesNotLoseRows()
    {
        _gateway.GetConversationMessagesAsync("conv-1", null, 30, Arg.Any<CancellationToken>())
            .Returns(new MessagePage([Message("m2", Me, T0)], "cursor-1"));
        _gateway.GetConversationMessagesAsync("conv-1", "cursor-1", 30, Arg.Any<CancellationToken>())
            .Throws(new ApiException("offline", 0, ApiErrorCodes.NetworkError));
        var vm = NewVm();
        await vm.AppearAsync();
        var before = vm.Items.Count;

        await vm.LoadOlderCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(vm.IsLoadOlderFailed, Is.True);
            Assert.That(vm.Items, Has.Count.EqualTo(before));
        });
    }

    [Test]
    public async Task Disappear_ReleasesActiveConversationAndStopsListening()
    {
        var vm = NewVm();
        await vm.AppearAsync();

        vm.Disappear();
        var msg = Message("m9", Other, T0.AddMinutes(9));
        _realtime.MessageReceived += Raise.Event<EventHandler<ChatMessageEvent>>(_realtime, new ChatMessageEvent(msg, false));

        Assert.Multiple(() =>
        {
            Assert.That(_realtime.ActiveConversationId, Is.Null);
            Assert.That(vm.Items.Any(i => i.Key == "m9"), Is.False);
        });
    }

    [Test]
    public async Task OpenRoom_NavigatesToRoomDetailOnce()
    {
        var vm = NewVm();
        await vm.AppearAsync();

        await vm.OpenRoomCommand.ExecuteAsync(null);
        await vm.OpenRoomCommand.ExecuteAsync(null);

        await _navigation.Received(1).GoToAsync("room/detail?roomId=room-1");
    }

    [Test]
    public async Task EmptyConversation_ShowsStartHint()
    {
        _gateway.GetConversationMessagesAsync("conv-1", null, 30, Arg.Any<CancellationToken>())
            .Returns(new MessagePage([], null));
        var vm = NewVm();

        await vm.AppearAsync();

        Assert.Multiple(() =>
        {
            Assert.That(vm.State, Is.EqualTo(ViewState.Content));
            Assert.That(vm.ShowEmptyHint, Is.True);
        });
    }

    [Test]
    public async Task SetCulture_LiveLanguageSwitch_RefreshesBannerRoleSubtitleAndTimeline()
    {
        _gateway.SendMessageAsync("conv-1", Arg.Any<SendMessageRequest>(), Arg.Any<CancellationToken>())
            .Throws(new ApiException("rate", HttpStatusCode.TooManyRequests, ProblemCodes.RateLimited));
        var vm = NewVm();
        await vm.AppearAsync();
        vm.DraftText = "Test";
        await vm.SendCommand.ExecuteAsync(null);

        var enBanner = vm.BannerMessage;
        var enRole = vm.RoleText;
        var enSubtitle = vm.RoomSubtitle;
        var enSeparator = vm.Items.First(i => i.IsSeparator).SeparatorText;
        var enSentMeta = vm.Items.First(i => i.IsMineMessage).MetaText;
        var enNotSentMeta = vm.Items.Last(i => i.IsMineMessage).MetaText;

        LocalizedStrings.Instance.SetCulture(CultureInfo.GetCultureInfo("vi-VN"));

        Assert.Multiple(() =>
        {
            Assert.That(vm.BannerMessage, Is.Not.EqualTo(enBanner));
            Assert.That(vm.BannerMessage, Is.EqualTo(AppResources.GetString("Error_RATE_LIMITED", CultureInfo.GetCultureInfo("vi-VN"))));
            Assert.That(vm.RoleText, Is.Not.EqualTo(enRole));
            Assert.That(vm.RoleText, Is.EqualTo(AppResources.GetString("Chat_Role_Landlord", CultureInfo.GetCultureInfo("vi-VN"))));
            Assert.That(vm.RoomSubtitle, Is.Not.EqualTo(enSubtitle));
            Assert.That(vm.Items.First(i => i.IsSeparator).SeparatorText, Is.Not.EqualTo(enSeparator));
            Assert.That(vm.Items.First(i => i.IsMineMessage).MetaText, Is.Not.EqualTo(enSentMeta));
            Assert.That(vm.Items.First(i => i.IsMineMessage).MetaText, Does.Contain(AppResources.GetString("Chat_Status_Sent", CultureInfo.GetCultureInfo("vi-VN"))));
            Assert.That(vm.Items.Last(i => i.IsMineMessage).MetaText, Is.Not.EqualTo(enNotSentMeta));
            Assert.That(vm.Items.Last(i => i.IsMineMessage).MetaText, Does.Contain(AppResources.GetString("Chat_Status_NotSent", CultureInfo.GetCultureInfo("vi-VN"))));
        });
    }

    #region Report User Entry Point (US18 / T18.2, UC-19, AC1-AC2, BR-RPT-06)

    [Test]
    public void CanReportUser_BeforeConversationLoads_IsFalse()
    {
        var vm = NewVm();

        Assert.That(vm.CanReportUser, Is.False);
    }

    [TestCase(UserRole.Landlord)]
    [TestCase(UserRole.Student)]
    public async Task ReportUserCommand_ForLandlordOrStudentOtherParty_NavigatesOnceToUserReportRoute(UserRole otherRole)
    {
        var conv = Conversation() with
        {
            OtherParty = new ConversationPartyDto("other-42", "Trần Minh", otherRole)
        };
        _gateway.GetConversationAsync("conv-1", Arg.Any<CancellationToken>()).Returns(conv);
        var vm = NewVm();
        await vm.AppearAsync();

        Assert.That(vm.CanReportUser, Is.True);

        await vm.ReportUserCommand.ExecuteAsync(null);
        await vm.ReportUserCommand.ExecuteAsync(null);

        var expectedRoute =
            $"{AppRoutes.UserReport}?targetType=User&userId=other-42&targetName={Uri.EscapeDataString("Trần Minh")}&targetRole={otherRole}&conversationId=conv-1";
        await _navigation.Received(1).GoToAsync(expectedRoute);
    }

    [Test]
    public async Task CanReportUser_WhenOtherPartyIsSelfOrAdmin_IsFalseAndCommandDoesNotNavigate()
    {
        var selfConv = Conversation() with
        {
            OtherParty = new ConversationPartyDto(Me, "Me", UserRole.Student)
        };
        _gateway.GetConversationAsync("conv-1", Arg.Any<CancellationToken>()).Returns(selfConv);
        var vmSelf = NewVm();
        await vmSelf.AppearAsync();
        await vmSelf.ReportUserCommand.ExecuteAsync(null);

        var adminConv = Conversation() with
        {
            OtherParty = new ConversationPartyDto("admin-1", "System Admin", UserRole.Admin)
        };
        _gateway.GetConversationAsync("conv-1", Arg.Any<CancellationToken>()).Returns(adminConv);
        var vmAdmin = NewVm();
        await vmAdmin.AppearAsync();
        await vmAdmin.ReportUserCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(vmSelf.CanReportUser, Is.False);
            Assert.That(vmAdmin.CanReportUser, Is.False);
        });
        await _navigation.DidNotReceiveWithAnyArgs().GoToAsync(default!);
    }

    [Test]
    public async Task SetCulture_LiveLanguageSwitch_RefreshesReportUserDescription()
    {
        var vm = NewVm();
        await vm.AppearAsync();
        Assert.That(vm.ReportUserDescription, Is.EqualTo("Report user"));

        LocalizedStrings.Instance.SetCulture(CultureInfo.GetCultureInfo("vi-VN"));

        Assert.That(vm.ReportUserDescription, Is.EqualTo("Báo cáo người dùng"));
    }

    #endregion

    [Test]
    public async Task Appear_MarkReadFailsUnexpectedly_LogsError()
    {
        var failure = new NullReferenceException("private read detail");
        _gateway.MarkConversationReadAsync("conv-1", Arg.Any<CancellationToken>()).Throws(failure);
        var vm = NewVm();

        await vm.AppearAsync();

        await _logger.AssertSingleSafeErrorAsync(nameof(ChatConversationPageModel.MarkReadAsync), failure);
        Assert.That(vm.State, Is.EqualTo(ViewState.Content));
        Assert.That(vm.Items.Count(i => i.IsMessage), Is.EqualTo(2));
    }

    [Test]
    public async Task MessageReceived_MarkReadFailsUnexpectedly_LogsError()
    {
        var vm = NewVm();
        await vm.AppearAsync();
        var failure = new NullReferenceException("private incoming detail");
        _gateway.MarkConversationReadAsync("conv-1", Arg.Any<CancellationToken>()).Throws(failure);
        var message = Message("m3", Other, T0.AddMinutes(5));

        _realtime.MessageReceived += Raise.Event<EventHandler<ChatMessageEvent>>(
            _realtime, new ChatMessageEvent(message, false));

        await _logger.AssertSingleSafeErrorAsync(nameof(ChatConversationPageModel.MarkReadAsync), failure);
        Assert.That(vm.Items.Last().Key, Is.EqualTo("m3"));
    }

    [Test]
    public async Task Reconnected_RefreshFailsUnexpectedly_LogsError()
    {
        var vm = NewVm();
        await vm.AppearAsync();
        var failure = new NullReferenceException("private refresh detail");
        _gateway.GetConversationMessagesAsync("conv-1", null, 30, Arg.Any<CancellationToken>()).Throws(failure);

        _realtime.Reconnected += Raise.Event<EventHandler>(_realtime, EventArgs.Empty);

        await _logger.AssertSingleSafeErrorAsync("RefreshNewestAsync", failure);
        Assert.That(vm.Items.Count(i => i.IsMessage), Is.EqualTo(2));
    }

    [Test]
    public async Task LoadOlder_WhenGatewayFailsWithApiException_LogsWarningAndSetsFailedFlag()
    {
        _gateway.GetConversationMessagesAsync("conv-1", null, 30, Arg.Any<CancellationToken>())
            .Returns(new MessagePage([Message("m2", Me, T0)], "cursor-1"));
        _gateway.GetConversationMessagesAsync("conv-1", "cursor-1", 30, Arg.Any<CancellationToken>())
            .Throws(new ApiException("offline", 0, ApiErrorCodes.NetworkError));
        var vm = NewVm();
        await vm.AppearAsync();

        await vm.LoadOlderCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(vm.IsLoadOlderFailed, Is.True);
            Assert.That(vm.IsLoadingOlder, Is.False);
            Assert.That(_logger.Warnings, Has.Count.EqualTo(1));
            Assert.That(_logger.Warnings[0].Exception, Is.InstanceOf<ApiException>());
        });
    }

    [Test]
    public async Task LoadOlder_WhenUnexpectedBugOccurs_PropagatesExceptionAndResetsLoadingFlag()
    {
        _gateway.GetConversationMessagesAsync("conv-1", null, 30, Arg.Any<CancellationToken>())
            .Returns(new MessagePage([Message("m2", Me, T0)], "cursor-1"));
        _gateway.GetConversationMessagesAsync("conv-1", "cursor-1", 30, Arg.Any<CancellationToken>())
            .Throws(new NullReferenceException("bug"));
        var vm = NewVm();
        await vm.AppearAsync();

        Assert.ThrowsAsync<NullReferenceException>(async () => await vm.LoadOlderCommand.ExecuteAsync(null));
        Assert.That(vm.IsLoadingOlder, Is.False);
    }

    [Test]
    public async Task RefreshNewest_WhenGatewayFailsWithHttpError_LogsWarningQuietly()
    {
        var vm = NewVm();
        await vm.AppearAsync();
        _gateway.GetConversationMessagesAsync("conv-1", null, 30, Arg.Any<CancellationToken>())
            .Throws(new HttpRequestException("offline"));

        await vm.AppearAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_logger.Warnings, Has.Count.EqualTo(1));
            Assert.That(_logger.Warnings[0].Exception, Is.InstanceOf<HttpRequestException>());
        });
    }

    [Test]
    public async Task RefreshNewest_WhenUnexpectedBugOccurs_PropagatesException()
    {
        var vm = NewVm();
        await vm.AppearAsync();
        _gateway.GetConversationMessagesAsync("conv-1", null, 30, Arg.Any<CancellationToken>())
            .Throws(new NullReferenceException("bug"));

        Assert.ThrowsAsync<NullReferenceException>(async () => await vm.AppearAsync());
    }

    [Test]
    public async Task MarkRead_WhenGatewayFailsWithApiException_LogsWarningQuietly()
    {
        var vm = NewVm();
        await vm.AppearAsync();
        _logger.Entries.Clear();
        _gateway.MarkConversationReadAsync("conv-1", Arg.Any<CancellationToken>())
            .Throws(new ApiException("offline", 0, ApiErrorCodes.NetworkError));

        await vm.MarkReadAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_logger.Warnings, Has.Count.EqualTo(1));
            Assert.That(_logger.Warnings[0].Exception, Is.InstanceOf<ApiException>());
        });
    }

    [Test]
    public async Task MarkRead_WhenUnexpectedBugOccurs_PropagatesException()
    {
        var vm = NewVm();
        await vm.AppearAsync();
        _gateway.MarkConversationReadAsync("conv-1", Arg.Any<CancellationToken>())
            .Throws(new NullReferenceException("bug"));

        Assert.ThrowsAsync<NullReferenceException>(async () => await vm.MarkReadAsync());
    }

    [Test]
    public async Task Send_WhenGatewayFailsWithApiException_LogsWarningAndMarksNotSent()
    {
        _gateway.SendMessageAsync("conv-1", Arg.Any<SendMessageRequest>(), Arg.Any<CancellationToken>())
            .Throws(new ApiException("offline", 0, ApiErrorCodes.NetworkError));
        var vm = NewVm();
        await vm.AppearAsync();
        _logger.Entries.Clear();

        vm.DraftText = "Hello";
        await vm.SendCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(vm.Items.Last(i => i.IsMineMessage).Status, Is.EqualTo(ChatMessageStatus.NotSent));
            Assert.That(_logger.Warnings, Has.Count.EqualTo(1));
            Assert.That(_logger.Warnings[0].Exception, Is.InstanceOf<ApiException>());
        });
    }

    [Test]
    public async Task Send_WhenUnexpectedBugOccurs_PropagatesException()
    {
        _gateway.SendMessageAsync("conv-1", Arg.Any<SendMessageRequest>(), Arg.Any<CancellationToken>())
            .Throws(new NullReferenceException("bug"));
        var vm = NewVm();
        await vm.AppearAsync();

        vm.DraftText = "Hello";
        Assert.ThrowsAsync<NullReferenceException>(async () => await vm.SendCommand.ExecuteAsync(null));
    }
}
