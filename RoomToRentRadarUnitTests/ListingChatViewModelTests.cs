using System.Text;
using System.Text.Json;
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
    private static readonly Guid LandlordId = Guid.Parse("dddddddd-0000-0000-0000-000000000010");
    private static readonly Guid OtherLandlordId = Guid.Parse("eeeeeeee-0000-0000-0000-000000000010");

    [Test]
    public async Task Load_WithListingId_LoadsConversationMessagesAndJoinsSignalR()
    {
        var api = new FakeChatApiClient();
        var realtime = new FakeChatRealtimeClient();
        var auth = await CreateSignedInAuthServiceAsync(StudentId, AppUserRole.Student);
        var vm = CreateViewModel(api, realtime, auth);

        vm.ApplyQueryAttributes(new Dictionary<string, object> { ["listingId"] = ListingId.ToString() });
        await vm.LoadCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(vm.Conversation, Is.Not.Null);
            Assert.That(vm.IsLandlordView, Is.False);
            Assert.That(vm.ListingTitle, Is.EqualTo("Phòng trọ Bách Khoa"));
            Assert.That(vm.Messages, Has.Count.EqualTo(1));
            Assert.That(vm.Messages[0].IsAi, Is.True);
            Assert.That(vm.CanRequestHandoff, Is.True);
            Assert.That(realtime.JoinedConversationId, Is.EqualTo(ConversationId));
        });
    }

    [Test]
    public async Task Load_WhenLandlordChatsOnAnotherLandlordsListing_UsesStudentConversationRole()
    {
        var api = new FakeChatApiClient
        {
            ConversationStudentId = OtherLandlordId,
            ConversationLandlordId = LandlordId
        };
        var realtime = new FakeChatRealtimeClient();
        var auth = await CreateSignedInAuthServiceAsync(OtherLandlordId, AppUserRole.Landlord);
        var vm = CreateViewModel(api, realtime, auth);

        vm.ApplyQueryAttributes(new Dictionary<string, object> { ["listingId"] = ListingId.ToString() });
        await vm.LoadCommand.ExecuteAsync(null);

        vm.DraftMessage = "Phòng này còn trống không?";
        await vm.SendMessageCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(vm.IsLandlordView, Is.False);
            Assert.That(vm.CanRequestHandoff, Is.True);
            Assert.That(vm.ShowQuickPrompts, Is.True);
            Assert.That(vm.Messages[1].SenderRole, Is.EqualTo(ChatSenderRole.Student));
            Assert.That(vm.Messages[1].IsMine, Is.True);
            Assert.That(vm.Messages[2].IsAi, Is.True);
        });
    }

    [Test]
    public async Task Load_WhenLandlordOpensOwnedListingConversation_UsesLandlordConversationRole()
    {
        var api = new FakeChatApiClient
        {
            ConversationStudentId = StudentId,
            ConversationLandlordId = LandlordId,
            InitialStatus = ChatConversationStatus.HandoffPending,
            NextStatusAfterSend = ChatConversationStatus.LandlordActive,
            SendAsLandlord = true
        };
        var realtime = new FakeChatRealtimeClient();
        var auth = await CreateSignedInAuthServiceAsync(LandlordId, AppUserRole.Landlord);
        var vm = CreateViewModel(api, realtime, auth);

        vm.ApplyQueryAttributes(new Dictionary<string, object> { ["conversationId"] = ConversationId.ToString() });
        await vm.LoadCommand.ExecuteAsync(null);

        vm.DraftMessage = "Chào bạn, sáng mai qua xem nhé";
        await vm.SendMessageCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(vm.IsLandlordView, Is.True);
            Assert.That(vm.CanRequestHandoff, Is.False);
            Assert.That(vm.ShowQuickPrompts, Is.False);
            Assert.That(vm.Messages[^1].SenderRole, Is.EqualTo(ChatSenderRole.Landlord));
            Assert.That(vm.Messages[^1].IsMine, Is.True);
        });
    }

    [Test]
    public async Task LoadOlderMessages_WhenCursorExists_PrependsChronologicallyAndDeduplicates()
    {
        var m1 = new ChatMessageDto(Guid.NewGuid(), ConversationId, ChatSenderRole.Student, StudentId, "Minh", "Tin 1", false, DateTime.UtcNow.AddMinutes(-4));
        var m2 = new ChatMessageDto(Guid.NewGuid(), ConversationId, ChatSenderRole.AiAssistant, null, "AI", "Tin 2", false, DateTime.UtcNow.AddMinutes(-3));
        var m3 = new ChatMessageDto(Guid.NewGuid(), ConversationId, ChatSenderRole.Student, StudentId, "Minh", "Tin 3", false, DateTime.UtcNow.AddMinutes(-2));
        var m4 = new ChatMessageDto(Guid.NewGuid(), ConversationId, ChatSenderRole.AiAssistant, null, "AI", "Tin 4", false, DateTime.UtcNow.AddMinutes(-1));

        var api = new FakeChatApiClient();
        api.MessagePages[string.Empty] = new PagedResult<ChatMessageDto>([m3, m4], new PaginationInfo(2, "cursor-older", true));
        api.MessagePages["cursor-older"] = new PagedResult<ChatMessageDto>([m1, m2, m3], new PaginationInfo(2, null, false));

        var realtime = new FakeChatRealtimeClient();
        var auth = await CreateSignedInAuthServiceAsync(StudentId, AppUserRole.Student);
        var vm = CreateViewModel(api, realtime, auth);

        vm.ApplyQueryAttributes(new Dictionary<string, object> { ["conversationId"] = ConversationId.ToString() });
        await vm.LoadCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(vm.HasMoreMessages, Is.True);
            Assert.That(vm.Messages.Select(m => m.Content), Is.EqualTo(new[] { "Tin 3", "Tin 4" }));
        });

        await vm.LoadOlderMessagesCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(vm.HasMoreMessages, Is.False);
            Assert.That(vm.Messages.Select(m => m.Content), Is.EqualTo(new[] { "Tin 1", "Tin 2", "Tin 3", "Tin 4" }));
            Assert.That(api.RequestedMessageCursors, Is.EqualTo(new string?[] { null, "cursor-older" }));
        });
    }

    [Test]
    public async Task RealtimeReconnected_SyncsLatestMessagesWithoutDroppingOlderHistory()
    {
        var m1 = new ChatMessageDto(Guid.NewGuid(), ConversationId, ChatSenderRole.Student, StudentId, "Minh", "Tin cũ", false, DateTime.UtcNow.AddMinutes(-3));
        var m2 = new ChatMessageDto(Guid.NewGuid(), ConversationId, ChatSenderRole.AiAssistant, null, "AI", "Tin hiện tại", false, DateTime.UtcNow.AddMinutes(-2));
        var m3 = new ChatMessageDto(Guid.NewGuid(), ConversationId, ChatSenderRole.Landlord, LandlordId, "Chủ trọ", "Tin gửi lúc mất mạng", false, DateTime.UtcNow.AddMinutes(-1));

        var api = new FakeChatApiClient();
        api.MessagePages[string.Empty] = new PagedResult<ChatMessageDto>([m2], new PaginationInfo(1, "older", true));
        api.MessagePages["older"] = new PagedResult<ChatMessageDto>([m1], new PaginationInfo(1, null, false));

        var realtime = new FakeChatRealtimeClient();
        var auth = await CreateSignedInAuthServiceAsync(StudentId, AppUserRole.Student);
        var vm = CreateViewModel(api, realtime, auth);

        vm.ApplyQueryAttributes(new Dictionary<string, object> { ["conversationId"] = ConversationId.ToString() });
        await vm.LoadCommand.ExecuteAsync(null);
        await vm.LoadOlderMessagesCommand.ExecuteAsync(null);

        var synced = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        api.MessagePages[string.Empty] = new PagedResult<ChatMessageDto>([m2, m3], new PaginationInfo(2, "older", true));
        api.OnGetMessagesCompleted = () => synced.TrySetResult();

        realtime.EmitReconnected();
        await synced.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await Task.Yield();

        Assert.That(
            vm.Messages.Select(m => m.Content),
            Is.EqualTo(new[] { "Tin cũ", "Tin hiện tại", "Tin gửi lúc mất mạng" }));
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
        var auth = await CreateSignedInAuthServiceAsync(StudentId, AppUserRole.Student);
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
        var auth = await CreateSignedInAuthServiceAsync(StudentId, AppUserRole.Student);
        var vm = CreateViewModel(api, realtime, auth);

        vm.ApplyQueryAttributes(new Dictionary<string, object> { ["listingId"] = ListingId.ToString() });
        await vm.LoadCommand.ExecuteAsync(null);

        var incoming = new ChatMessageDto(
            Guid.NewGuid(),
            ConversationId,
            ChatSenderRole.Landlord,
            LandlordId,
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

    private static async Task<AuthService> CreateSignedInAuthServiceAsync(Guid userId, AppUserRole role)
    {
        var tokenStore = new InMemoryTokenStore();
        await tokenStore.SaveAsync(CreateJwtWithSubject(userId), DateTime.UtcNow.AddDays(1), role);
        var auth = new AuthService(new StubAuthApiClient(), tokenStore);
        await auth.EnsureSignedInAsync();
        return auth;
    }

    internal static string CreateJwtWithSubject(Guid userId)
    {
        var header = Base64UrlEncode("""{"alg":"HS256","typ":"JWT"}""");
        var payload = Base64UrlEncode(JsonSerializer.Serialize(new { sub = userId.ToString() }));
        return $"{header}.{payload}.signature";
    }

    private static string Base64UrlEncode(string json) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes(json))
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');

    private sealed class FakeChatApiClient : IChatApiClient
    {
        public Guid ConversationStudentId { get; set; } = StudentId;
        public Guid? ConversationLandlordId { get; set; } = LandlordId;
        public ChatConversationStatus InitialStatus { get; set; } = ChatConversationStatus.AiActive;
        public ChatConversationStatus NextStatusAfterSend { get; set; } = ChatConversationStatus.AiActive;
        public bool NextSuggestedHandoff { get; set; }
        public bool SendAsLandlord { get; set; }
        public Dictionary<string, PagedResult<ChatMessageDto>> MessagePages { get; } = [];
        public List<string?> RequestedMessageCursors { get; } = [];
        public Action? OnGetMessagesCompleted { get; set; }

        private ChatConversationDto Conversation(ChatConversationStatus status) => new(
            ConversationId,
            ListingId,
            "Phòng trọ Bách Khoa",
            3_500_000,
            "12 Tạ Quang Bửu",
            null,
            ConversationStudentId,
            "Minh",
            ConversationLandlordId,
            "Chủ trọ",
            status,
            null,
            null,
            DateTime.UtcNow,
            DateTime.UtcNow);

        public Task<ChatConversationDto> GetOrCreateListingConversationAsync(Guid listingId, CancellationToken cancellationToken = default)
            => Task.FromResult(Conversation(InitialStatus));

        public Task<ChatConversationDto> GetConversationAsync(Guid conversationId, CancellationToken cancellationToken = default)
            => Task.FromResult(Conversation(InitialStatus));

        public Task<PagedResult<ChatConversationSummaryDto>> GetConversationsAsync(
            bool asLandlord = false, ChatConversationStatus? status = null, Guid? listingId = null,
            string? cursor = null, int limit = ChatRules.DefaultPageSize, CancellationToken cancellationToken = default)
            => Task.FromResult(new PagedResult<ChatConversationSummaryDto>([], new PaginationInfo(limit, null, false)));

        public Task<PagedResult<ChatMessageDto>> GetMessagesAsync(
            Guid conversationId, string? cursor = null, int limit = ChatRules.DefaultPageSize, CancellationToken cancellationToken = default)
        {
            RequestedMessageCursors.Add(cursor);
            var key = cursor ?? string.Empty;
            var result = MessagePages.TryGetValue(key, out var page)
                ? page
                : new PagedResult<ChatMessageDto>(
                    [
                        new ChatMessageDto(Guid.NewGuid(), ConversationId, ChatSenderRole.AiAssistant, null, "Trợ lý AI RoomRadar", "Xin chào!", false, DateTime.UtcNow)
                    ],
                    new PaginationInfo(limit, null, false));
            OnGetMessagesCompleted?.Invoke();
            return Task.FromResult(result);
        }

        public Task<SendChatMessageResponse> SendMessageAsync(Guid conversationId, string content, CancellationToken cancellationToken = default)
        {
            var userMsg = new ChatMessageDto(
                Guid.NewGuid(),
                ConversationId,
                SendAsLandlord ? ChatSenderRole.Landlord : ChatSenderRole.Student,
                SendAsLandlord ? ConversationLandlordId : ConversationStudentId,
                SendAsLandlord ? "Chủ trọ" : "Minh",
                content,
                false,
                DateTime.UtcNow);
            var aiMsg = SendAsLandlord
                ? null
                : new ChatMessageDto(Guid.NewGuid(), ConversationId, ChatSenderRole.AiAssistant, null, "Trợ lý AI RoomRadar", "Phản hồi AI", NextSuggestedHandoff, DateTime.UtcNow);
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
        public event Action? Reconnected;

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
        public void EmitReconnected() => Reconnected?.Invoke();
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
