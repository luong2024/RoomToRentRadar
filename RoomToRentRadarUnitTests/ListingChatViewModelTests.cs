using RoomToRentRadar.Models;
using RoomToRentRadar.Services.Api;
using RoomToRentRadar.Services.Auth;
using RoomToRentRadar.Services.Chat;
using RoomToRentRadar.Services.ErrorHandling;
using RoomToRentRadar.Services.Navigation;
using RoomToRentRadar.Shared.Auth;
using RoomToRentRadar.Shared.Chat;
using RoomToRentRadar.Shared.Pagination;
using RoomToRentRadar.ViewModels;

namespace RoomToRentRadarUnitTests;

[TestFixture]
public sealed class ListingChatViewModelTests
{
    private static readonly Guid ListingId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000010");
    private static readonly Guid ConversationId = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000010");
    private static readonly Guid StudentId = Guid.Parse("cccccccc-0000-0000-0000-000000000010");

    [Test]
    public async Task Load_WithListingId_LoadsConversationMessagesAndJoinsSignalR()
    {
        var api = new FakeChatApiClient();
        var realtime = new FakeChatRealtimeClient();
        var auth = await CreateSignedInAuthServiceAsync();
        var vm = CreateViewModel(api, realtime, auth);

        vm.ApplyQueryAttributes(new Dictionary<string, object> { ["listingId"] = ListingId.ToString() });
        await vm.LoadCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(vm.Conversation, Is.Not.Null);
            Assert.That(vm.ListingTitle, Is.EqualTo("Phòng trọ Bách Khoa"));
            Assert.That(vm.Messages, Has.Count.EqualTo(1));
            Assert.That(vm.Messages[0].IsAi, Is.True);
            Assert.That(vm.CanRequestHandoff, Is.True);
            Assert.That(realtime.JoinedConversationId, Is.EqualTo(ConversationId));
        });
    }

    [Test]
    public async Task SendMessage_AppendsStudentAndAiReplyAndUpdatesHandoffStatus()
    {
        var api = new FakeChatApiClient
        {
            NextStatusAfterSend = ChatConversationStatus.HandoffPending,
            NextSuggestedHandoff = true
        };
        var realtime = new FakeChatRealtimeClient();
        var auth = await CreateSignedInAuthServiceAsync();
        var vm = CreateViewModel(api, realtime, auth);

        vm.ApplyQueryAttributes(new Dictionary<string, object> { ["listingId"] = ListingId.ToString() });
        await vm.LoadCommand.ExecuteAsync(null);

        vm.DraftMessage = "Cho mình hẹn xem phòng";
        await vm.SendMessageCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(vm.DraftMessage, Is.Empty);
            Assert.That(vm.Messages, Has.Count.EqualTo(3));
            Assert.That(vm.Messages[1].IsMine, Is.True);
            Assert.That(vm.Messages[2].IsAi, Is.True);
            Assert.That(vm.Messages[2].SuggestedHandoff, Is.True);
            Assert.That(vm.Conversation!.Status, Is.EqualTo(ChatConversationStatus.HandoffPending));
            Assert.That(vm.CanRequestHandoff, Is.False);
        });
    }

    [Test]
    public async Task RealtimeMessageReceived_AppendsMessageWithoutDuplicates()
    {
        var api = new FakeChatApiClient();
        var realtime = new FakeChatRealtimeClient();
        var auth = await CreateSignedInAuthServiceAsync();
        var vm = CreateViewModel(api, realtime, auth);

        vm.ApplyQueryAttributes(new Dictionary<string, object> { ["listingId"] = ListingId.ToString() });
        await vm.LoadCommand.ExecuteAsync(null);

        var incoming = new ChatMessageDto(
            Guid.NewGuid(),
            ConversationId,
            ChatSenderRole.Landlord,
            Guid.NewGuid(),
            "Chủ trọ",
            "Sáng mai 9h bạn qua nhé",
            false,
            DateTime.UtcNow);

        realtime.EmitMessage(incoming);
        realtime.EmitMessage(incoming);

        Assert.Multiple(() =>
        {
            Assert.That(vm.Messages, Has.Count.EqualTo(2));
            Assert.That(vm.Messages[1].IsLandlord, Is.True);
            Assert.That(vm.Messages[1].Content, Is.EqualTo("Sáng mai 9h bạn qua nhé"));
        });
    }

    [Test]
    public async Task Load_WhenSignedOut_ShowsInlineSignInPromptWithoutAutoRedirect()
    {
        var api = new FakeChatApiClient();
        var realtime = new FakeChatRealtimeClient();
        var auth = new AuthService(new StubAuthApiClient(), new InMemoryTokenStore());
        var nav = new StubNavigationService();
        var vm = new ListingChatViewModel(api, realtime, auth, nav, new StubErrorHandler());

        vm.ApplyQueryAttributes(new Dictionary<string, object> { ["listingId"] = ListingId.ToString() });
        await vm.LoadCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(vm.IsSignInRequired, Is.True);
            Assert.That(vm.IsChatVisible, Is.False);
            Assert.That(nav.LoginNavigationCount, Is.EqualTo(0));
        });
    }

    private static ListingChatViewModel CreateViewModel(
        FakeChatApiClient api,
        FakeChatRealtimeClient realtime,
        AuthService auth) =>
        new(api, realtime, auth, new StubNavigationService(), new StubErrorHandler());

    private static async Task<AuthService> CreateSignedInAuthServiceAsync()
    {
        var tokenStore = new InMemoryTokenStore();
        await tokenStore.SaveAsync("token-123", DateTime.UtcNow.AddDays(1), AppUserRole.Student);
        var auth = new AuthService(new StubAuthApiClient(), tokenStore);
        await auth.EnsureSignedInAsync();
        return auth;
    }

    private sealed class FakeChatApiClient : IChatApiClient
    {
        public ChatConversationStatus NextStatusAfterSend { get; set; } = ChatConversationStatus.AiActive;
        public bool NextSuggestedHandoff { get; set; }

        private ChatConversationDto Conversation(ChatConversationStatus status) => new(
            ConversationId,
            ListingId,
            "Phòng trọ Bách Khoa",
            3_500_000,
            "12 Tạ Quang Bửu",
            null,
            StudentId,
            "Minh",
            Guid.NewGuid(),
            "Chủ trọ",
            status,
            null,
            null,
            DateTime.UtcNow,
            DateTime.UtcNow);

        public Task<ChatConversationDto> GetOrCreateListingConversationAsync(Guid listingId, CancellationToken cancellationToken = default)
            => Task.FromResult(Conversation(ChatConversationStatus.AiActive));

        public Task<ChatConversationDto> GetConversationAsync(Guid conversationId, CancellationToken cancellationToken = default)
            => Task.FromResult(Conversation(ChatConversationStatus.AiActive));

        public Task<PagedResult<ChatConversationSummaryDto>> GetConversationsAsync(
            bool asLandlord = false, ChatConversationStatus? status = null, Guid? listingId = null,
            string? cursor = null, int limit = ChatRules.DefaultPageSize, CancellationToken cancellationToken = default)
            => Task.FromResult(new PagedResult<ChatConversationSummaryDto>([], new PaginationInfo(limit, null, false)));

        public Task<PagedResult<ChatMessageDto>> GetMessagesAsync(
            Guid conversationId, string? cursor = null, int limit = ChatRules.DefaultPageSize, CancellationToken cancellationToken = default)
            => Task.FromResult(new PagedResult<ChatMessageDto>(
                [
                    new ChatMessageDto(Guid.NewGuid(), ConversationId, ChatSenderRole.AiAssistant, null, "Trợ lý AI RoomRadar", "Xin chào!", false, DateTime.UtcNow)
                ],
                new PaginationInfo(limit, null, false)));

        public Task<SendChatMessageResponse> SendMessageAsync(Guid conversationId, string content, CancellationToken cancellationToken = default)
        {
            var userMsg = new ChatMessageDto(Guid.NewGuid(), ConversationId, ChatSenderRole.Student, StudentId, "Minh", content, false, DateTime.UtcNow);
            var aiMsg = new ChatMessageDto(Guid.NewGuid(), ConversationId, ChatSenderRole.AiAssistant, null, "Trợ lý AI RoomRadar", "Phản hồi AI", NextSuggestedHandoff, DateTime.UtcNow);
            return Task.FromResult(new SendChatMessageResponse(Conversation(NextStatusAfterSend), userMsg, aiMsg));
        }

        public Task<ChatConversationDto> RequestHandoffAsync(Guid conversationId, string? reason = null, CancellationToken cancellationToken = default)
            => Task.FromResult(Conversation(ChatConversationStatus.HandoffPending));

        public Task<ChatConversationDto> CloseConversationAsync(Guid conversationId, CancellationToken cancellationToken = default)
            => Task.FromResult(Conversation(ChatConversationStatus.Closed));
    }

    private sealed class FakeChatRealtimeClient : IChatRealtimeClient
    {
        public Guid? JoinedConversationId { get; private set; }
        public event Action<ChatMessageDto>? MessageReceived;
        public event Action<ChatConversationDto>? ConversationUpdated;

        public Task EnsureConnectedAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task JoinConversationAsync(Guid conversationId, CancellationToken cancellationToken = default)
        {
            JoinedConversationId = conversationId;
            return Task.CompletedTask;
        }
        public Task LeaveConversationAsync(Guid conversationId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task DisconnectAsync() => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        public void EmitMessage(ChatMessageDto message) => MessageReceived?.Invoke(message);
        public void EmitConversationUpdated(ChatConversationDto conv) => ConversationUpdated?.Invoke(conv);
    }

    private sealed class InMemoryTokenStore : ITokenStore
    {
        private string? _token;
        private AppUserRole? _role;

        public Task<string?> GetAccessTokenAsync(CancellationToken cancellationToken = default) => Task.FromResult(_token);
        public Task<AppUserRole?> GetRoleAsync(CancellationToken cancellationToken = default) => Task.FromResult(_role);
        public Task SaveAsync(string accessToken, DateTime expiresAt, AppUserRole role, CancellationToken cancellationToken = default)
        {
            _token = accessToken;
            _role = role;
            return Task.CompletedTask;
        }
        public Task ClearAsync(CancellationToken cancellationToken = default)
        {
            _token = null;
            _role = null;
            return Task.CompletedTask;
        }
    }

    private sealed class StubAuthApiClient : IAuthApiClient
    {
        public Task<LoginResponse?> LoginAsync(LoginRequest request, CancellationToken cancellationToken = default) => Task.FromResult<LoginResponse?>(null);
        public Task<LoginResponse?> DemoLoginAsync(CancellationToken cancellationToken = default) => Task.FromResult<LoginResponse?>(null);
        public Task<RegisterChallengeResponse> BeginRegistrationAsync(RegisterRequest request, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<LoginResponse> VerifyRegistrationAsync(VerifyRegistrationRequest request, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task LogoutAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class StubNavigationService : INavigationService
    {
        public int LoginNavigationCount { get; private set; }
        public Task GoToRoomDetailAsync(Guid listingId) => Task.CompletedTask;
        public Task GoToLoginAsync()
        {
            LoginNavigationCount++;
            return Task.CompletedTask;
        }
        public Task GoToRegisterAsync() => Task.CompletedTask;
        public Task GoToRoleRootAsync(AppUserRole? role) => Task.CompletedTask;
        public Task GoToListingEditorAsync(Guid? listingId = null) => Task.CompletedTask;
        public Task GoToDirectionsAsync(double destinationLat, double destinationLng, double? originLat, double? originLng) => Task.CompletedTask;
        public Task GoToComparisonAsync() => Task.CompletedTask;
        public Task GoBackAsync() => Task.CompletedTask;
    }

    private sealed class StubErrorHandler : IErrorHandler
    {
        public void HandleError(Exception ex) { }
    }
}
