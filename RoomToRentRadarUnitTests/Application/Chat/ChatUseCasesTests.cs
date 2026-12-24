using NSubstitute;
using RoomToRentRadar.Application.UseCases.Chat;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Chat;
using RoomToRentRadar.Ports.Contracts.Responses.Chat;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadar.Ports.Outbound.Transactions;

namespace RoomToRentRadarUnitTests.Application.Chat;

/// <summary>
/// US14 / T14.1: unit tests for all 6 chat use cases covering UC-17 main, alternate, and error flows
/// (<c>BR-CHT-01..07</c>, anti-IDOR, idempotency, cursor paging, and 30-day unavailability window).
/// </summary>
[TestFixture]
public class ChatUseCasesTests
{
    private static readonly DateTime FixedNow = new(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);

    private IRoomRepository _roomRepository = null!;
    private IUserRepository _userRepository = null!;
    private IConversationRepository _conversationRepository = null!;
    private IMessageRepository _messageRepository = null!;
    private IRealtimeNotifierPort _realtimeNotifier = null!;
    private IPushNotificationPort _pushNotifier = null!;
    private IDeviceRegistrationRepository _deviceRegistrationRepository = null!;
    private INotificationRepository _notificationRepository = null!;
    private IPhotoStoragePort _photoStorage = null!;
    private IUnitOfWork _unitOfWork = null!;
    private IClock _clock = null!;

    [SetUp]
    public void SetUp()
    {
        _roomRepository = Substitute.For<IRoomRepository>();
        _userRepository = Substitute.For<IUserRepository>();
        _conversationRepository = Substitute.For<IConversationRepository>();
        _messageRepository = Substitute.For<IMessageRepository>();
        _realtimeNotifier = Substitute.For<IRealtimeNotifierPort>();
        _pushNotifier = Substitute.For<IPushNotificationPort>();
        _pushNotifier
            .SendAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<PushMessage>(), Arg.Any<CancellationToken>())
            .Returns(new PushSendResult(1, Array.Empty<string>(), false));
        _deviceRegistrationRepository = Substitute.For<IDeviceRegistrationRepository>();
        _deviceRegistrationRepository
            .ListByUserIdAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Array.Empty<DeviceRegistration>());
        _notificationRepository = Substitute.For<INotificationRepository>();
        _photoStorage = new FakePhotoStorage();
        _unitOfWork = new InlineUnitOfWork();
        _clock = Substitute.For<IClock>();
        _clock.UtcNow.Returns(FixedNow);
    }

    private StartConversationUseCase CreateStartUseCase() =>
        new(_roomRepository, _userRepository, _conversationRepository, _photoStorage, _clock);

    private ListMyConversationsUseCase CreateListUseCase() =>
        new(_conversationRepository, _photoStorage, _clock);

    private GetConversationUseCase CreateGetUseCase() =>
        new(_conversationRepository, _photoStorage, _clock);

    private GetConversationMessagesUseCase CreateMessagesUseCase() =>
        new(_conversationRepository, _messageRepository);

    private SendMessageUseCase CreateSendUseCase() =>
        new(
            _conversationRepository,
            _roomRepository,
            _userRepository,
            _messageRepository,
            _realtimeNotifier,
            _pushNotifier,
            _deviceRegistrationRepository,
            _notificationRepository,
            _unitOfWork,
            _clock);

    private MarkConversationReadUseCase CreateMarkReadUseCase() =>
        new(_conversationRepository, _realtimeNotifier, _clock);

    // ----------------------------------------------------------------- StartConversationUseCase

    [Test]
    public async Task StartConversation_StudentOnAvailableRoom_CreatesAndReturnsPinnedRoomDto()
    {
        var student = MakeUser("student-1", UserRole.Student, "Sinh Viên A");
        var room = AppTestData.NewRoom(id: "room-1", landlordId: "landlord-1", status: ListingStatus.Available);
        _userRepository.GetByIdAsync("student-1", Arg.Any<CancellationToken>()).Returns(student);
        _roomRepository.GetByIdAsync("room-1", Arg.Any<CancellationToken>()).Returns(room);

        _conversationRepository
            .GetOrCreateAsync(Arg.Any<Conversation>(), Arg.Any<CancellationToken>())
            .Returns(ci => new ConversationStartResult(ci.Arg<Conversation>(), true));

        _conversationRepository
            .GetSummaryForParticipantAsync(Arg.Any<string>(), "student-1", Arg.Any<CancellationToken>())
            .Returns(ci => MakeSummary(ci.ArgAt<string>(0), "room-1", ListingStatus.Available, FixedNow, "landlord-1", "Chủ Trọ A", UserRole.Landlord, "rooms/1/thumb.jpg"));

        var result = await CreateStartUseCase().ExecuteAsync("student-1", "room-1");

        Assert.Multiple(() =>
        {
            Assert.That(result.Created, Is.True);
            Assert.That(result.Conversation.Room.Id, Is.EqualTo("room-1"));
            Assert.That(result.Conversation.Room.CoverThumbUrl, Is.EqualTo("https://media.test/rooms/1/thumb.jpg"));
            Assert.That(result.Conversation.OtherParty.Id, Is.EqualTo("landlord-1"));
            Assert.That(result.Conversation.CanSend, Is.True);
        });
    }

    [Test]
    public async Task StartConversation_NonStudentRole_ThrowsForbiddenRoleException()
    {
        var admin = MakeUser("admin-1", UserRole.Admin, "Admin");
        _userRepository.GetByIdAsync("admin-1", Arg.Any<CancellationToken>()).Returns(admin);

        Assert.ThrowsAsync<ForbiddenRoleException>(
            async () => await CreateStartUseCase().ExecuteAsync("admin-1", "room-1"));

        await _roomRepository.DidNotReceiveWithAnyArgs().GetByIdAsync(default!, default);
    }

    [TestCase(ListingStatus.PendingReview)]
    [TestCase(ListingStatus.Rejected)]
    [TestCase(ListingStatus.Suspended)]
    public async Task StartConversation_HiddenRoom_ThrowsRoomNotFoundAntiIdor(ListingStatus hiddenStatus)
    {
        _userRepository.GetByIdAsync("student-1", Arg.Any<CancellationToken>()).Returns(MakeUser("student-1", UserRole.Student));
        _roomRepository.GetByIdAsync("room-1", Arg.Any<CancellationToken>())
            .Returns(AppTestData.NewRoom(id: "room-1", status: hiddenStatus));

        var ex = Assert.ThrowsAsync<EntityNotFoundException>(
            async () => await CreateStartUseCase().ExecuteAsync("student-1", "room-1"));

        Assert.That(ex!.ErrorCode, Is.EqualTo(ProblemCodes.RoomNotFound));
    }

    [TestCase(ListingStatus.Rented)]
    [TestCase(ListingStatus.Unpublished)]
    public async Task StartConversation_UnavailablePublicRoom_ThrowsListingNotAvailable(ListingStatus status)
    {
        _userRepository.GetByIdAsync("student-1", Arg.Any<CancellationToken>()).Returns(MakeUser("student-1", UserRole.Student));
        _roomRepository.GetByIdAsync("room-1", Arg.Any<CancellationToken>())
            .Returns(AppTestData.NewRoom(id: "room-1", status: status));

        var ex = Assert.ThrowsAsync<InvalidStateTransitionException>(
            async () => await CreateStartUseCase().ExecuteAsync("student-1", "room-1"));

        Assert.That(ex!.ErrorCode, Is.EqualTo(ProblemCodes.ListingNotAvailable));
    }

    // ----------------------------------------------------------------- Anti-IDOR on Get / Messages / Read

    [Test]
    public async Task GetConversation_NonParticipant_ThrowsEntityNotFoundWithNotFoundCode()
    {
        _conversationRepository.GetSummaryForParticipantAsync("conv-1", "stranger", Arg.Any<CancellationToken>())
            .Returns((ConversationSummaryRow?)null);

        var ex = Assert.ThrowsAsync<EntityNotFoundException>(
            async () => await CreateGetUseCase().ExecuteAsync("stranger", "conv-1"));

        Assert.That(ex!.ErrorCode, Is.EqualTo(ProblemCodes.NotFound));
    }

    [Test]
    public async Task GetConversationMessages_InvalidCursorOrLimit_ThrowsDomainValidation()
    {
        _conversationRepository.GetByIdForParticipantAsync("conv-1", "student-1", Arg.Any<CancellationToken>())
            .Returns(Conversation.Reconstitute("conv-1", "room-1", "student-1", "landlord-1", FixedNow));

        Assert.ThrowsAsync<DomainValidationException>(
            async () => await CreateMessagesUseCase().ExecuteAsync("student-1", "conv-1", before: "not-valid-base64!", limit: 30));

        Assert.ThrowsAsync<DomainValidationException>(
            async () => await CreateMessagesUseCase().ExecuteAsync("student-1", "conv-1", before: null, limit: 51));
    }

    [Test]
    public async Task GetConversationMessages_MoreRowsThanLimit_ReturnsLimitItemsAndNextBeforeCursor()
    {
        _conversationRepository.GetByIdForParticipantAsync("conv-1", "student-1", Arg.Any<CancellationToken>())
            .Returns(Conversation.Reconstitute("conv-1", "room-1", "student-1", "landlord-1", FixedNow));

        var m3 = Message.Reconstitute("m3", "conv-1", "landlord-1", Guid.NewGuid().ToString("D"), "3", FixedNow.AddSeconds(3));
        var m2 = Message.Reconstitute("m2", "conv-1", "student-1", Guid.NewGuid().ToString("D"), "2", FixedNow.AddSeconds(2));
        var m1 = Message.Reconstitute("m1", "conv-1", "landlord-1", Guid.NewGuid().ToString("D"), "1", FixedNow.AddSeconds(1));

        _messageRepository.ListPageAsync("conv-1", null, null, 3, Arg.Any<CancellationToken>())
            .Returns(new[] { m3, m2, m1 });

        var page = await CreateMessagesUseCase().ExecuteAsync("student-1", "conv-1", before: null, limit: 2);

        Assert.Multiple(() =>
        {
            Assert.That(page.Items, Has.Count.EqualTo(2));
            Assert.That(page.Items[0].Id, Is.EqualTo("m3"));
            Assert.That(page.Items[1].Id, Is.EqualTo("m2"));
            Assert.That(page.NextBefore, Is.Not.Null.And.Not.Empty);
        });

        // Passing NextBefore decodes cleanly back to m2's timestamp & id
        _messageRepository.ListPageAsync("conv-1", m2.SentAtUtc, m2.Id, 3, Arg.Any<CancellationToken>())
            .Returns(new[] { m1 });

        var page2 = await CreateMessagesUseCase().ExecuteAsync("student-1", "conv-1", before: page.NextBefore, limit: 2);
        Assert.Multiple(() =>
        {
            Assert.That(page2.Items, Has.Count.EqualTo(1));
            Assert.That(page2.Items[0].Id, Is.EqualTo("m1"));
            Assert.That(page2.NextBefore, Is.Null);
        });
    }

    // ----------------------------------------------------------------- SendMessageUseCase

    [Test]
    public async Task SendMessage_NewMessage_PersistsUpdatesMetadataAndNotifiesRecipient()
    {
        var conv = Conversation.Reconstitute("conv-1", "room-1", "student-1", "landlord-1", FixedNow);
        var room = AppTestData.NewRoom("room-1", "landlord-1", ListingStatus.Available);
        var sender = MakeUser("student-1", UserRole.Student, "Sinh Viên A");
        var recipient = MakeUser("landlord-1", UserRole.Landlord, "Chủ Trọ A", preferredLanguage: "vi");
        var clientMsgId = Guid.NewGuid().ToString("D");
        var device = DeviceRegistration.Create(Guid.NewGuid(), "landlord-1", "fcm-token-1", DevicePlatform.Android, FixedNow);

        _conversationRepository.GetByIdForParticipantAsync("conv-1", "student-1", Arg.Any<CancellationToken>()).Returns(conv);
        _roomRepository.GetByIdAsync("room-1", Arg.Any<CancellationToken>()).Returns(room);
        _userRepository.GetByIdAsync("student-1", Arg.Any<CancellationToken>()).Returns(sender);
        _userRepository.GetByIdAsync("landlord-1", Arg.Any<CancellationToken>()).Returns(recipient);
        _deviceRegistrationRepository.ListByUserIdAsync("landlord-1", Arg.Any<CancellationToken>()).Returns(new[] { device });
        _pushNotifier
            .SendAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<PushMessage>(), Arg.Any<CancellationToken>())
            .Returns(new PushSendResult(0, new[] { "fcm-token-1" }, false));
        _messageRepository.AddIdempotentAsync(Arg.Any<Message>(), Arg.Any<CancellationToken>())
            .Returns(ci => new MessageInsertResult(ci.Arg<Message>(), Inserted: true));

        var dto = await CreateSendUseCase().ExecuteAsync(
            "student-1",
            "conv-1",
            new SendMessageRequest(clientMsgId, "  Em muốn xem phòng tối nay ạ  "));

        Assert.Multiple(() =>
        {
            Assert.That(dto.ConversationId, Is.EqualTo("conv-1"));
            Assert.That(dto.SenderId, Is.EqualTo("student-1"));
            Assert.That(dto.ClientMessageId, Is.EqualTo(clientMsgId));
            Assert.That(dto.Body, Is.EqualTo("Em muốn xem phòng tối nay ạ"));
            Assert.That(dto.SentAtUtc, Is.EqualTo(FixedNow));
        });

        await _conversationRepository.Received(1).UpdateLastMessageAsync("conv-1", "Em muốn xem phòng tối nay ạ", FixedNow, Arg.Any<CancellationToken>());
        await _conversationRepository.Received(1).UpsertLastReadAtAsync("conv-1", "student-1", FixedNow, Arg.Any<CancellationToken>());
        await _realtimeNotifier.Received(1).NotifyMessageReceivedAsync("landlord-1", Arg.Is<MessageDto>(m => m.Id == dto.Id), Arg.Any<CancellationToken>());
        await _pushNotifier.Received(1).SendAsync(
            Arg.Is<IReadOnlyList<string>>(tokens => tokens.SequenceEqual(new[] { "fcm-token-1" })),
            Arg.Is<PushMessage>(m =>
                m.Title == "Tin nhắn mới từ Sinh Viên A" &&
                m.Body == "Em muốn xem phòng tối nay ạ" &&
                m.Type == NotificationType.NewMessage &&
                m.TargetType == NotificationTargetType.Conversation &&
                m.TargetId == "conv-1"),
            Arg.Any<CancellationToken>());
        await _deviceRegistrationRepository.Received(1).DeleteByPushTokensAsync(
            Arg.Is<IReadOnlyCollection<string>>(invalid => invalid.SequenceEqual(new[] { "fcm-token-1" })),
            Arg.Any<CancellationToken>());
        await _notificationRepository.Received(1).AddAsync(
            Arg.Is<Notification>(n =>
                n.UserId == "landlord-1" &&
                n.Type == NotificationType.NewMessage &&
                n.Title == "Tin nhắn mới từ Sinh Viên A" &&
                n.Body == "Em muốn xem phòng tối nay ạ" &&
                n.TargetType == NotificationTargetType.Conversation &&
                n.TargetId == "conv-1" &&
                n.IsRead == false &&
                n.CreatedAtUtc == FixedNow),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task SendMessage_RecipientHasNoRegisteredDevices_WritesInboxNotificationOnly()
    {
        var conv = Conversation.Reconstitute("conv-1", "room-1", "student-1", "landlord-1", FixedNow);
        var room = AppTestData.NewRoom("room-1", "landlord-1", ListingStatus.Available);
        var clientMsgId = Guid.NewGuid().ToString("D");

        _conversationRepository.GetByIdForParticipantAsync("conv-1", "student-1", Arg.Any<CancellationToken>()).Returns(conv);
        _roomRepository.GetByIdAsync("room-1", Arg.Any<CancellationToken>()).Returns(room);
        _messageRepository.AddIdempotentAsync(Arg.Any<Message>(), Arg.Any<CancellationToken>())
            .Returns(ci => new MessageInsertResult(ci.Arg<Message>(), Inserted: true));

        await CreateSendUseCase().ExecuteAsync("student-1", "conv-1", new SendMessageRequest(clientMsgId, "Alo"));

        await _realtimeNotifier.Received(1).NotifyMessageReceivedAsync("landlord-1", Arg.Any<MessageDto>(), Arg.Any<CancellationToken>());
        await _pushNotifier.DidNotReceiveWithAnyArgs().SendAsync(default!, default!, default);
        await _notificationRepository.Received(1).AddAsync(
            Arg.Is<Notification>(n =>
                n.UserId == "landlord-1" &&
                n.Type == NotificationType.NewMessage &&
                n.TargetType == NotificationTargetType.Conversation &&
                n.TargetId == "conv-1"),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task SendMessage_RecipientOnline_SkipsPushSendAndDeviceLookup()
    {
        var conv = Conversation.Reconstitute("conv-1", "room-1", "student-1", "landlord-1", FixedNow);
        var room = AppTestData.NewRoom("room-1", "landlord-1", ListingStatus.Available);
        var student = MakeUser("student-1", UserRole.Student, "Sinh Viên A");
        var landlord = MakeUser("landlord-1", UserRole.Landlord, "Chủ Trọ A", preferredLanguage: "vi");
        var clientMsgId = Guid.NewGuid().ToString("D");

        _conversationRepository.GetByIdForParticipantAsync("conv-1", "student-1", Arg.Any<CancellationToken>()).Returns(conv);
        _roomRepository.GetByIdAsync("room-1", Arg.Any<CancellationToken>()).Returns(room);
        _userRepository.GetByIdAsync("student-1", Arg.Any<CancellationToken>()).Returns(student);
        _userRepository.GetByIdAsync("landlord-1", Arg.Any<CancellationToken>()).Returns(landlord);
        _messageRepository.AddIdempotentAsync(Arg.Any<Message>(), Arg.Any<CancellationToken>())
            .Returns(ci => new MessageInsertResult(ci.Arg<Message>(), Inserted: true));
        _realtimeNotifier.NotifyMessageReceivedAsync("landlord-1", Arg.Any<MessageDto>(), Arg.Any<CancellationToken>())
            .Returns(true);
        _deviceRegistrationRepository.ListByUserIdAsync("landlord-1", Arg.Any<CancellationToken>())
            .Returns([DeviceRegistration.Create(Guid.NewGuid(), "landlord-1", "fcm-token-1", DevicePlatform.Android, FixedNow)]);

        await CreateSendUseCase().ExecuteAsync("student-1", "conv-1", new SendMessageRequest(clientMsgId, "Em đến xem phòng nhé"));

        await _realtimeNotifier.Received(1).NotifyMessageReceivedAsync("landlord-1", Arg.Any<MessageDto>(), Arg.Any<CancellationToken>());
        await _deviceRegistrationRepository.DidNotReceiveWithAnyArgs().ListByUserIdAsync(default!, default);
        await _pushNotifier.DidNotReceiveWithAnyArgs().SendAsync(default!, default!, default);
        await _notificationRepository.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    [Test]
    public async Task SendMessage_RealtimeNotifierThrows_FallsBackToPushSend()
    {
        var conv = Conversation.Reconstitute("conv-1", "room-1", "student-1", "landlord-1", FixedNow);
        var room = AppTestData.NewRoom("room-1", "landlord-1", ListingStatus.Available);
        var student = MakeUser("student-1", UserRole.Student, "Sinh Viên A");
        var landlord = MakeUser("landlord-1", UserRole.Landlord, "Chủ Trọ A", preferredLanguage: "vi");
        var clientMsgId = Guid.NewGuid().ToString("D");

        _conversationRepository.GetByIdForParticipantAsync("conv-1", "student-1", Arg.Any<CancellationToken>()).Returns(conv);
        _roomRepository.GetByIdAsync("room-1", Arg.Any<CancellationToken>()).Returns(room);
        _userRepository.GetByIdAsync("student-1", Arg.Any<CancellationToken>()).Returns(student);
        _userRepository.GetByIdAsync("landlord-1", Arg.Any<CancellationToken>()).Returns(landlord);
        _messageRepository.AddIdempotentAsync(Arg.Any<Message>(), Arg.Any<CancellationToken>())
            .Returns(ci => new MessageInsertResult(ci.Arg<Message>(), Inserted: true));
        _realtimeNotifier.NotifyMessageReceivedAsync("landlord-1", Arg.Any<MessageDto>(), Arg.Any<CancellationToken>())
            .Returns<bool>(_ => throw new InvalidOperationException("SignalR transient error"));
        _deviceRegistrationRepository.ListByUserIdAsync("landlord-1", Arg.Any<CancellationToken>())
            .Returns([DeviceRegistration.Create(Guid.NewGuid(), "landlord-1", "fcm-token-1", DevicePlatform.Android, FixedNow)]);

        await CreateSendUseCase().ExecuteAsync("student-1", "conv-1", new SendMessageRequest(clientMsgId, "Alo"));

        await _pushNotifier.Received(1).SendAsync(
            Arg.Is<IReadOnlyList<string>>(tokens => tokens.SequenceEqual(new[] { "fcm-token-1" })),
            Arg.Is<PushMessage>(m => m.Type == NotificationType.NewMessage && m.TargetId == "conv-1"),
            Arg.Any<CancellationToken>());
        await _notificationRepository.Received(1).AddAsync(
            Arg.Is<Notification>(n =>
                n.UserId == "landlord-1" &&
                n.Type == NotificationType.NewMessage &&
                n.TargetId == "conv-1"),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task SendMessage_IdempotentReplay_ReturnsStoredMessageWithoutRenotifying()
    {
        var conv = Conversation.Reconstitute("conv-1", "room-1", "student-1", "landlord-1", FixedNow);
        var room = AppTestData.NewRoom("room-1", "landlord-1", ListingStatus.Available);
        var clientMsgId = Guid.NewGuid().ToString("D");
        var stored = Message.Reconstitute("msg-old", "conv-1", "student-1", clientMsgId, "Tin cũ", FixedNow.AddMinutes(-2));

        _conversationRepository.GetByIdForParticipantAsync("conv-1", "student-1", Arg.Any<CancellationToken>()).Returns(conv);
        _roomRepository.GetByIdAsync("room-1", Arg.Any<CancellationToken>()).Returns(room);
        _messageRepository.AddIdempotentAsync(Arg.Any<Message>(), Arg.Any<CancellationToken>())
            .Returns(new MessageInsertResult(stored, Inserted: false));

        var dto = await CreateSendUseCase().ExecuteAsync("student-1", "conv-1", new SendMessageRequest(clientMsgId, "Tin cũ"));

        Assert.That(dto.Id, Is.EqualTo("msg-old"));
        await _conversationRepository.DidNotReceiveWithAnyArgs().UpdateLastMessageAsync(default!, default!, default, default);
        await _realtimeNotifier.DidNotReceiveWithAnyArgs().NotifyMessageReceivedAsync(default!, default!, default);
        await _deviceRegistrationRepository.DidNotReceiveWithAnyArgs().ListByUserIdAsync(default!, default);
        await _pushNotifier.DidNotReceiveWithAnyArgs().SendAsync(default!, default!, default);
        await _notificationRepository.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    [Test]
    public async Task SendMessage_ClientMessageIdReusedInAnotherConversation_ThrowsValidationFailed()
    {
        var conv = Conversation.Reconstitute("conv-2", "room-2", "student-1", "landlord-1", FixedNow);
        var room = AppTestData.NewRoom("room-2", "landlord-1", ListingStatus.Available);
        var clientMsgId = Guid.NewGuid().ToString("D");
        var fromOtherConv = Message.Reconstitute("msg-1", "conv-1", "student-1", clientMsgId, "Hello", FixedNow.AddMinutes(-5));

        _conversationRepository.GetByIdForParticipantAsync("conv-2", "student-1", Arg.Any<CancellationToken>()).Returns(conv);
        _roomRepository.GetByIdAsync("room-2", Arg.Any<CancellationToken>()).Returns(room);
        _messageRepository.AddIdempotentAsync(Arg.Any<Message>(), Arg.Any<CancellationToken>())
            .Returns(new MessageInsertResult(fromOtherConv, Inserted: false));

        var ex = Assert.ThrowsAsync<DomainValidationException>(
            async () => await CreateSendUseCase().ExecuteAsync("student-1", "conv-2", new SendMessageRequest(clientMsgId, "Hello")));

        Assert.That(ex!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
    }

    [Test]
    public async Task SendMessage_UnavailableMoreThan30Days_ThrowsListingNotAvailable()
    {
        var conv = Conversation.Reconstitute("conv-1", "room-1", "student-1", "landlord-1", FixedNow.AddDays(-40));
        var room = AppTestData.NewRoom("room-1", "landlord-1", ListingStatus.Rented, lastUpdatedAtUtc: FixedNow.AddDays(-31));

        _conversationRepository.GetByIdForParticipantAsync("conv-1", "student-1", Arg.Any<CancellationToken>()).Returns(conv);
        _roomRepository.GetByIdAsync("room-1", Arg.Any<CancellationToken>()).Returns(room);

        var ex = Assert.ThrowsAsync<InvalidStateTransitionException>(
            async () => await CreateSendUseCase().ExecuteAsync("student-1", "conv-1", new SendMessageRequest(Guid.NewGuid().ToString("D"), "Alo")));

        Assert.That(ex!.ErrorCode, Is.EqualTo(ProblemCodes.ListingNotAvailable));
        await _messageRepository.DidNotReceiveWithAnyArgs().AddIdempotentAsync(default!, default);
    }

    [Test]
    public async Task ListMyConversations_ComputesCanSendFalseAfter30DaysUnavailable()
    {
        var oldRow = MakeSummary("conv-old", "room-1", ListingStatus.Rented, FixedNow.AddDays(-31), "landlord-1", "Chủ Trọ", UserRole.Landlord, null);
        var activeRow = MakeSummary("conv-ok", "room-2", ListingStatus.Rented, FixedNow.AddDays(-5), "landlord-1", "Chủ Trọ", UserRole.Landlord, null);
        _conversationRepository.ListByParticipantAsync("student-1", 1, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<ConversationSummaryRow>(new[] { activeRow, oldRow }, 2, 1, 20));

        var result = await CreateListUseCase().ExecuteAsync("student-1");

        Assert.Multiple(() =>
        {
            Assert.That(result.Items[0].CanSend, Is.True);
            Assert.That(result.Items[1].CanSend, Is.False);
        });
    }

    [Test]
    public async Task MarkConversationRead_Participant_UpdatesReadStateAndNotifiesOtherParty()
    {
        var conv = Conversation.Reconstitute("conv-1", "room-1", "student-1", "landlord-1", FixedNow);
        _conversationRepository.GetByIdForParticipantAsync("conv-1", "landlord-1", Arg.Any<CancellationToken>()).Returns(conv);
        _conversationRepository.UpsertLastReadAtAsync("conv-1", "landlord-1", FixedNow, Arg.Any<CancellationToken>()).Returns(FixedNow);

        await CreateMarkReadUseCase().ExecuteAsync("landlord-1", "conv-1");

        await _realtimeNotifier.Received(1).NotifyConversationReadAsync("student-1", "conv-1", "landlord-1", FixedNow, Arg.Any<CancellationToken>());
    }

    private static User MakeUser(
        string id,
        UserRole role,
        string fullName = "Test User",
        string preferredLanguage = User.DefaultPreferredLanguage) =>
        User.Reconstitute(
            id: id,
            email: $"{id}@example.com",
            fullName: fullName,
            passwordHash: "hash",
            role: role,
            authProvider: AuthProvider.Local,
            ssoSubjectId: null,
            phoneNumber: role == UserRole.Landlord ? "0912345678" : null,
            studentCode: role == UserRole.Student ? "DTC123" : null,
            isVerified: true,
            failedLoginCount: 0,
            lockoutEndUtc: null,
            createdAtUtc: FixedNow,
            updatedAtUtc: FixedNow,
            preferredLanguage: preferredLanguage);

    private static ConversationSummaryRow MakeSummary(
        string convId,
        string roomId,
        ListingStatus status,
        DateTime roomLastUpdatedAtUtc,
        string otherId,
        string otherName,
        UserRole otherRole,
        string? coverThumbPath) =>
        new(
            ConversationId: convId,
            CreatedAtUtc: FixedNow,
            LastMessageAtUtc: null,
            LastMessagePreview: null,
            UnreadCount: 0,
            RoomId: roomId,
            RoomTitle: "Phòng đẹp gần ICTU",
            RoomCoverThumbPath: coverThumbPath,
            RoomMonthlyRentVnd: 1_800_000,
            RoomStatus: status,
            RoomLastUpdatedAtUtc: roomLastUpdatedAtUtc,
            OtherPartyId: otherId,
            OtherPartyDisplayName: otherName,
            OtherPartyRole: otherRole);
}
