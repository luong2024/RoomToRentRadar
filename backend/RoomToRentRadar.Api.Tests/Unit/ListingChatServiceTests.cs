using Microsoft.Extensions.Options;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Ports.Models.Chat;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadar.Ports.Outbound.Services;
using RoomToRentRadar.Shared.Chat;
using RoomToRentRadar.Shared.Listings;
using RoomToRentRadar.Shared.Pagination;
using RoomToRentRadar.UseCases.Chat;

namespace RoomToRentRadar.Api.Tests.Unit;

[TestFixture]
public sealed class ListingChatServiceTests
{
    private static readonly Guid ListingId = Guid.Parse("10000000-0000-0000-0000-000000000001");
    private static readonly Guid StudentId = Guid.Parse("20000000-0000-0000-0000-000000000001");
    private static readonly Guid LandlordId = Guid.Parse("30000000-0000-0000-0000-000000000001");
    private static readonly Guid OutsiderId = Guid.Parse("40000000-0000-0000-0000-000000000001");

    [Test]
    public async Task GetOrCreateListingConversation_WhenListingMissing_ReturnsListingNotFound()
    {
        var repo = new FakeChatRepository();
        var service = CreateService(repo, out _, out _, out _);

        var result = await service.GetOrCreateListingConversationAsync(ListingId, StudentId, "Minh", CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.Error!.Code, Is.EqualTo(ChatErrorCodes.ListingNotFound));
        });
    }

    [Test]
    public async Task GetOrCreateListingConversation_WhenOwnerStartsChat_ReturnsCannotChatOwnListing()
    {
        var repo = new FakeChatRepository { Listing = CreateListing() };
        var service = CreateService(repo, out _, out _, out _);

        var result = await service.GetOrCreateListingConversationAsync(ListingId, LandlordId, "Chủ nhà", CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.Error!.Code, Is.EqualTo(ChatErrorCodes.CannotChatOwnListing));
        });
    }

    [Test]
    public async Task GetOrCreateListingConversation_WhenListingNotPublished_ReturnsListingUnavailable()
    {
        var repo = new FakeChatRepository { Listing = CreateListing(ListingStatus.Hidden) };
        var service = CreateService(repo, out _, out _, out _);

        var result = await service.GetOrCreateListingConversationAsync(ListingId, StudentId, "Minh", CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.Error!.Code, Is.EqualTo(ChatErrorCodes.ListingUnavailable));
        });
    }

    [Test]
    public async Task GetOrCreateListingConversation_WhenUniqueIndexRaceOccurs_ReloadsExistingWithoutDuplicateNotification()
    {
        var winningConversation = CreateConversation();
        var repo = new FakeChatRepository
        {
            Listing = CreateListing(),
            SimulateCreateRaceWith = winningConversation
        };
        var service = CreateService(repo, out _, out _, out var notifier);

        var result = await service.GetOrCreateListingConversationAsync(ListingId, StudentId, "Minh", CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.True);
            Assert.That(result.Value!.Id, Is.EqualTo(winningConversation.Id));
            Assert.That(notifier.ConversationUpdates, Is.Empty);
        });
    }

    [Test]
    public async Task GetOrCreateListingConversation_WithVeryLongListingMetadata_ClampsWelcomeMessageToMaxLength()
    {
        var listing = CreateListing();
        listing.Title = new string('T', 600);
        listing.Address = new string('A', 600);
        var repo = new FakeChatRepository { Listing = listing };
        var service = CreateService(repo, out _, out _, out var notifier);

        var result = await service.GetOrCreateListingConversationAsync(
            ListingId,
            StudentId,
            new string('N', 200),
            CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.True);
            Assert.That(repo.AddedMessages, Has.Count.EqualTo(1));
            Assert.That(repo.AddedMessages[0].Content.Length, Is.InRange(1, ChatRules.MaxMessageLength));
            Assert.That(notifier.ConversationUpdates, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task GetConversation_WhenUserIsNotParticipant_ReturnsForbidden()
    {
        var conversation = CreateConversation();
        var repo = new FakeChatRepository { ConversationById = conversation };
        var service = CreateService(repo, out _, out _, out _);

        var result = await service.GetConversationAsync(conversation.Id, OutsiderId, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.Error!.Code, Is.EqualTo(ChatErrorCodes.ConversationForbidden));
        });
    }

    [Test]
    public async Task GetMessages_ClampsLimitAndChecksParticipant()
    {
        var conversation = CreateConversation();
        var repo = new FakeChatRepository { ConversationById = conversation };
        var service = CreateService(repo, out _, out _, out _);

        var forbidden = await service.GetMessagesAsync(conversation.Id, OutsiderId, null, 20, CancellationToken.None);
        var clamped = await service.GetMessagesAsync(conversation.Id, StudentId, "c1", 999, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(forbidden.IsSuccess, Is.False);
            Assert.That(forbidden.Error!.Code, Is.EqualTo(ChatErrorCodes.ConversationForbidden));
            Assert.That(clamped.IsSuccess, Is.True);
            Assert.That(repo.LastMessagesLimit, Is.EqualTo(ChatRules.MaxPageSize));
            Assert.That(repo.LastMessagesCursor, Is.EqualTo("c1"));
        });
    }

    [Test]
    public async Task SendMessage_EmptyOrTooLong_ReturnsInvalidMessage()
    {
        var conversation = CreateConversation();
        var repo = new FakeChatRepository { ConversationById = conversation };
        var service = CreateService(repo, out _, out _, out _);

        var emptyResult = await service.SendMessageAsync(conversation.Id, StudentId, "Minh", "   ", CancellationToken.None);
        var tooLongResult = await service.SendMessageAsync(
            conversation.Id,
            StudentId,
            "Minh",
            new string('x', ChatRules.MaxMessageLength + 1),
            CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(emptyResult.IsSuccess, Is.False);
            Assert.That(emptyResult.Error!.Code, Is.EqualTo(ChatErrorCodes.InvalidMessage));
            Assert.That(tooLongResult.IsSuccess, Is.False);
            Assert.That(tooLongResult.Error!.Code, Is.EqualTo(ChatErrorCodes.InvalidMessage));
        });
    }

    [Test]
    public async Task SendMessage_NormalMessageWithoutStatusChange_AlwaysNotifiesConversationUpdatedForInbox()
    {
        var conversation = CreateConversation(ChatConversationStatus.AiActive);
        var repo = new FakeChatRepository
        {
            ConversationById = conversation,
            Listing = CreateListing()
        };
        var service = CreateService(repo, out var uow, out var ai, out var notifier);
        ai.NextReply = new AiChatReply("Giá phòng là 3.5 triệu.", SuggestHandoff: false);

        var result = await service.SendMessageAsync(conversation.Id, StudentId, "Minh", "Giá bao nhiêu?", CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.True);
            Assert.That(result.Value!.Conversation.Status, Is.EqualTo(ChatConversationStatus.AiActive));
            Assert.That(uow.SaveCalls, Is.EqualTo(1));
            Assert.That(notifier.Messages, Has.Count.EqualTo(2));
            Assert.That(notifier.ConversationUpdates, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task SendMessage_LandlordReplyWhileAlreadyLandlordActive_NotifiesConversationUpdatedAndSkipsAi()
    {
        var conversation = CreateConversation(ChatConversationStatus.LandlordActive);
        var repo = new FakeChatRepository
        {
            ConversationById = conversation,
            Listing = CreateListing()
        };
        var service = CreateService(repo, out _, out var ai, out var notifier);

        var result = await service.SendMessageAsync(conversation.Id, LandlordId, "Chủ trọ", "Chiều nay 5h nhé", CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.True);
            Assert.That(result.Value!.AiReply, Is.Null);
            Assert.That(ai.CallCount, Is.Zero);
            Assert.That(notifier.Messages, Has.Count.EqualTo(1));
            Assert.That(notifier.ConversationUpdates, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task SendMessage_AiReturnsOverlongContentAndHandoffReason_ClampsToDbConstraintLimits()
    {
        var conversation = CreateConversation(ChatConversationStatus.AiActive);
        var repo = new FakeChatRepository
        {
            ConversationById = conversation,
            Listing = CreateListing()
        };
        var service = CreateService(repo, out _, out var ai, out _);
        var emojiBoundaryReply = new string('a', ChatRules.MaxMessageLength - 2) + "🏠" + new string('b', 500);
        var overlongReason = new string('r', ChatRules.MaxHandoffReasonLength + 200);
        ai.NextReply = new AiChatReply(emojiBoundaryReply, SuggestHandoff: true, HandoffReason: overlongReason);

        var result = await service.SendMessageAsync(conversation.Id, StudentId, "Minh", "Cho mình xem phòng", CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.True);
            Assert.That(result.Value!.AiReply, Is.Not.Null);
            Assert.That(result.Value.AiReply!.Content.Length, Is.InRange(1, ChatRules.MaxMessageLength));
            Assert.That(char.IsHighSurrogate(result.Value.AiReply.Content[^1]), Is.False);
            Assert.That(result.Value.Conversation.Status, Is.EqualTo(ChatConversationStatus.HandoffPending));
            Assert.That(result.Value.Conversation.HandoffReason, Is.Not.Null);
            Assert.That(result.Value.Conversation.HandoffReason!.Length, Is.InRange(1, ChatRules.MaxHandoffReasonLength));
        });
    }

    [Test]
    public async Task SendMessage_AiReturnsBlankContent_UsesFallbackContent()
    {
        var conversation = CreateConversation(ChatConversationStatus.AiActive);
        var repo = new FakeChatRepository
        {
            ConversationById = conversation,
            Listing = CreateListing()
        };
        var service = CreateService(repo, out _, out var ai, out _);
        ai.NextReply = new AiChatReply("   ", SuggestHandoff: false);

        var result = await service.SendMessageAsync(conversation.Id, StudentId, "Minh", "Hỏi chút", CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.True);
            Assert.That(result.Value!.AiReply!.Content, Is.EqualTo(ChatTextSanitizer.DefaultAiReplyFallback));
        });
    }

    [Test]
    public async Task SendMessage_WhenClosed_ReturnsConversationClosed()
    {
        var conversation = CreateConversation(ChatConversationStatus.Closed);
        var repo = new FakeChatRepository { ConversationById = conversation };
        var service = CreateService(repo, out _, out _, out _);

        var result = await service.SendMessageAsync(conversation.Id, StudentId, "Minh", "Alo", CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.Error!.Code, Is.EqualTo(ChatErrorCodes.ConversationClosed));
        });
    }

    [Test]
    public async Task RequestHandoff_WhenCalledByLandlordOrReasonTooLong_ReturnsExpectedErrors()
    {
        var conversation = CreateConversation(ChatConversationStatus.AiActive);
        var repo = new FakeChatRepository { ConversationById = conversation };
        var service = CreateService(repo, out _, out _, out _);

        var landlordResult = await service.RequestHandoffAsync(conversation.Id, LandlordId, "Lý do", CancellationToken.None);
        var tooLongResult = await service.RequestHandoffAsync(
            conversation.Id,
            StudentId,
            new string('z', ChatRules.MaxHandoffReasonLength + 1),
            CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(landlordResult.IsSuccess, Is.False);
            Assert.That(landlordResult.Error!.Code, Is.EqualTo(ChatErrorCodes.ConversationForbidden));
            Assert.That(tooLongResult.IsSuccess, Is.False);
            Assert.That(tooLongResult.Error!.Code, Is.EqualTo(ChatErrorCodes.InvalidHandoffReason));
        });
    }

    [Test]
    public async Task CloseConversation_WhenParticipant_TransitionsToClosedAndNotifies()
    {
        var conversation = CreateConversation(ChatConversationStatus.LandlordActive);
        var repo = new FakeChatRepository { ConversationById = conversation };
        var service = CreateService(repo, out var uow, out _, out var notifier);

        var result = await service.CloseConversationAsync(conversation.Id, LandlordId, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.True);
            Assert.That(result.Value!.Status, Is.EqualTo(ChatConversationStatus.Closed));
            Assert.That(uow.SaveCalls, Is.EqualTo(1));
            Assert.That(notifier.Messages, Has.Count.EqualTo(1));
            Assert.That(notifier.Messages[0].SenderRole, Is.EqualTo(ChatSenderRole.System));
            Assert.That(notifier.ConversationUpdates, Has.Count.EqualTo(1));
        });
    }

    private static ListingChatService CreateService(
        FakeChatRepository repo,
        out FakeUnitOfWork unitOfWork,
        out FakeAiResponder aiResponder,
        out FakeRealtimeNotifier notifier)
    {
        unitOfWork = new FakeUnitOfWork();
        aiResponder = new FakeAiResponder();
        notifier = new FakeRealtimeNotifier();
        var options = Options.Create(new ChatAiOptions());
        var queryService = new ListingChatQueryService(repo);
        var orchestrator = new ListingChatAiOrchestrator(repo, aiResponder, options);
        return new ListingChatService(repo, unitOfWork, queryService, orchestrator, notifier);
    }

    private static Listing CreateListing(ListingStatus status = ListingStatus.Published) =>
        new()
        {
            Id = ListingId,
            OwnerId = LandlordId,
            Title = "Phòng trọ Bách Khoa",
            Description = "Phòng đẹp",
            Price = 3_500_000,
            Deposit = 3_500_000,
            AreaM2 = 20,
            RoomType = RoomType.SingleRoom,
            Bedrooms = 1,
            Address = "12 Tạ Quang Bửu",
            Status = status,
            LandlordName = "Anh Chủ Trọ"
        };

    private static ChatConversation CreateConversation(ChatConversationStatus status = ChatConversationStatus.AiActive) =>
        new()
        {
            Id = Guid.NewGuid(),
            ListingId = ListingId,
            Listing = CreateListing(),
            StudentId = StudentId,
            Student = new User { Id = StudentId, DisplayName = "Minh Sinh Viên" },
            LandlordId = LandlordId,
            Landlord = new User { Id = LandlordId, DisplayName = "Anh Chủ Trọ" },
            Status = status,
            LastMessageAt = DateTime.UtcNow,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

    private sealed class FakeChatRepository : IChatRepository
    {
        public Listing? Listing { get; set; }
        public ChatConversation? ConversationById { get; set; }
        public ChatConversation? ConversationByPair { get; set; }
        public ChatConversation? SimulateCreateRaceWith { get; set; }
        public List<ChatMessage> AddedMessages { get; } = [];
        public int? LastMessagesLimit { get; private set; }
        public string? LastMessagesCursor { get; private set; }

        public Task<ChatConversation?> GetConversationByIdAsync(Guid conversationId, CancellationToken cancellationToken)
            => Task.FromResult(ConversationById?.Id == conversationId ? ConversationById : null);

        public Task<ChatConversation?> GetConversationByListingAndStudentAsync(Guid listingId, Guid studentId, CancellationToken cancellationToken)
            => Task.FromResult(ConversationByPair is { } c && c.ListingId == listingId && c.StudentId == studentId ? c : null);

        public Task<Listing?> GetListingForChatAsync(Guid listingId, CancellationToken cancellationToken)
            => Task.FromResult(Listing?.Id == listingId ? Listing : null);

        public Task<PagedResult<ChatConversationSummaryDto>> GetConversationsForUserAsync(
            Guid userId, bool asLandlord, ChatConversationStatus? status, Guid? listingId,
            string? cursor, int limit, CancellationToken cancellationToken)
            => Task.FromResult(new PagedResult<ChatConversationSummaryDto>([], new PaginationInfo(limit, null, false)));

        public Task<PagedResult<ChatMessageDto>> GetMessagesAsync(
            Guid conversationId, string? cursor, int limit, CancellationToken cancellationToken)
        {
            LastMessagesCursor = cursor;
            LastMessagesLimit = limit;
            return Task.FromResult(new PagedResult<ChatMessageDto>([], new PaginationInfo(limit, null, false)));
        }

        public Task<IReadOnlyList<ChatMessage>> GetRecentMessagesAsync(
            Guid conversationId, int limit, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<ChatMessage>>(AddedMessages.TakeLast(limit).ToList());

        public Task<bool> TryCreateConversationAsync(
            ChatConversation conversation,
            ChatMessage welcomeMessage,
            CancellationToken cancellationToken)
        {
            if (SimulateCreateRaceWith is not null)
            {
                ConversationByPair = SimulateCreateRaceWith;
                ConversationById = SimulateCreateRaceWith;
                return Task.FromResult(false);
            }

            conversation.Listing = Listing;
            ConversationById = conversation;
            ConversationByPair = conversation;
            AddedMessages.Add(welcomeMessage);
            return Task.FromResult(true);
        }

        public void AddMessage(ChatMessage message) => AddedMessages.Add(message);
    }

    private sealed class FakeUnitOfWork : IUnitOfWork
    {
        public int SaveCalls { get; private set; }

        public Task SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            SaveCalls++;
            return Task.CompletedTask;
        }

        public Task<IUnitOfWorkTransaction> BeginTransactionAsync(CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }

    private sealed class FakeAiResponder : IListingChatAiResponder
    {
        public int CallCount { get; private set; }
        public AiChatReply NextReply { get; set; } = new("Phản hồi AI", false);

        public Task<AiChatReply> GenerateReplyAsync(
            ListingChatContext context,
            string userMessage,
            CancellationToken cancellationToken)
        {
            CallCount++;
            return Task.FromResult(NextReply);
        }
    }

    private sealed class FakeRealtimeNotifier : IChatRealtimeNotifier
    {
        public List<ChatMessageDto> Messages { get; } = [];
        public List<ChatConversationDto> ConversationUpdates { get; } = [];

        public Task NotifyMessageAsync(ChatConversationDto conversation, ChatMessageDto message, CancellationToken cancellationToken)
        {
            Messages.Add(message);
            return Task.CompletedTask;
        }

        public Task NotifyConversationUpdatedAsync(ChatConversationDto conversation, CancellationToken cancellationToken)
        {
            ConversationUpdates.Add(conversation);
            return Task.CompletedTask;
        }
    }
}
