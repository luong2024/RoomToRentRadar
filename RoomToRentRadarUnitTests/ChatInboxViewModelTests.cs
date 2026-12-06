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
public sealed class ChatInboxViewModelTests
{
    private static readonly Guid StudentId = Guid.Parse("11111111-0000-0000-0000-000000000001");
    private static readonly Guid LandlordId = Guid.Parse("22222222-0000-0000-0000-000000000002");
    private static readonly Guid OtherLandlordId = Guid.Parse("33333333-0000-0000-0000-000000000003");

    [Test]
    public async Task LoadAndLoadMore_PaginatesConversationsUsingCursorWithoutDuplicates()
    {
        var c1 = Summary(Guid.NewGuid(), "Phòng 1", StudentId, LandlordId, "Tin 1");
        var c2 = Summary(Guid.NewGuid(), "Phòng 2", StudentId, LandlordId, "Tin 2");
        var c3 = Summary(Guid.NewGuid(), "Phòng 3", StudentId, LandlordId, "Tin 3");

        var api = new FakeInboxApiClient();
        api.Pages[(false, string.Empty)] = new PagedResult<ChatConversationSummaryDto>([c1, c2], new PaginationInfo(2, "cursor-2", true));
        api.Pages[(false, "cursor-2")] = new PagedResult<ChatConversationSummaryDto>([c2, c3], new PaginationInfo(2, null, false));

        var auth = await CreateSignedInAuthAsync(StudentId, AppUserRole.Student);
        var vm = new ChatInboxViewModel(api, new FakeRealtimeClient(), auth, new StubNavigationService(), new StubErrorHandler());

        await vm.LoadCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(vm.HasMoreConversations, Is.True);
            Assert.That(vm.Conversations.Select(c => c.ListingTitle), Is.EqualTo(new[] { "Phòng 1", "Phòng 2" }));
        });

        await vm.LoadMoreCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(vm.HasMoreConversations, Is.False);
            Assert.That(vm.Conversations.Select(c => c.ListingTitle), Is.EqualTo(new[] { "Phòng 1", "Phòng 2", "Phòng 3" }));
            Assert.That(api.RequestedCursors, Is.EqualTo(new string?[] { null, "cursor-2" }));
        });
    }

    [Test]
    public async Task LandlordInbox_CanSwitchToStudentInquiriesAndUsesConversationRoleForCounterpart()
    {
        var landlordConv = Summary(Guid.NewGuid(), "Phòng của tôi", StudentId, LandlordId, "Em hỏi giá", studentName: "Sinh viên A", landlordName: "Chủ nhà B");
        var studentSideConv = Summary(Guid.NewGuid(), "Phòng người khác", LandlordId, OtherLandlordId, "Mình hỏi phòng", studentName: "Chủ nhà B", landlordName: "Chủ nhà C");

        var api = new FakeInboxApiClient();
        api.Pages[(true, string.Empty)] = new PagedResult<ChatConversationSummaryDto>([landlordConv], new PaginationInfo(30, null, false));
        api.Pages[(false, string.Empty)] = new PagedResult<ChatConversationSummaryDto>([studentSideConv], new PaginationInfo(30, null, false));

        var auth = await CreateSignedInAuthAsync(LandlordId, AppUserRole.Landlord);
        var vm = new ChatInboxViewModel(api, new FakeRealtimeClient(), auth, new StubNavigationService(), new StubErrorHandler());

        await vm.LoadCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(vm.IsLandlordAccount, Is.True);
            Assert.That(vm.IsViewingLandlordInbox, Is.True);
            Assert.That(vm.ShowHandoffFilter, Is.True);
            Assert.That(vm.Conversations, Has.Count.EqualTo(1));
            Assert.That(vm.Conversations[0].CounterpartName, Is.EqualTo("Sinh viên A"));
        });

        await vm.SelectStudentInboxCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(vm.IsViewingLandlordInbox, Is.False);
            Assert.That(vm.ShowHandoffFilter, Is.False);
            Assert.That(vm.Conversations, Has.Count.EqualTo(1));
            Assert.That(vm.Conversations[0].CounterpartName, Is.EqualTo("Chủ nhà C"));
        });
    }

    [Test]
    public async Task ConversationUpdatedEvent_ReloadsInboxWithLatestPreview()
    {
        var convId = Guid.NewGuid();
        var api = new FakeInboxApiClient();
        api.Pages[(false, string.Empty)] = new PagedResult<ChatConversationSummaryDto>(
            [Summary(convId, "Phòng A", StudentId, LandlordId, "Tin cũ")],
            new PaginationInfo(30, null, false));

        var realtime = new FakeRealtimeClient();
        var auth = await CreateSignedInAuthAsync(StudentId, AppUserRole.Student);
        var vm = new ChatInboxViewModel(api, realtime, auth, new StubNavigationService(), new StubErrorHandler());

        await vm.LoadCommand.ExecuteAsync(null);
        Assert.That(vm.Conversations[0].LastMessagePreview, Is.EqualTo("Tin cũ"));

        var reloaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        api.Pages[(false, string.Empty)] = new PagedResult<ChatConversationSummaryDto>(
            [Summary(convId, "Phòng A", StudentId, LandlordId, "Tin thường vừa gửi")],
            new PaginationInfo(30, null, false));
        api.OnGetConversationsCompleted = () => reloaded.TrySetResult();

        realtime.EmitConversationUpdated(new ChatConversationDto(
            convId, Guid.NewGuid(), "Phòng A", 3_000_000, "Hà Nội", null,
            StudentId, "Sinh viên", LandlordId, "Chủ nhà",
            ChatConversationStatus.AiActive, null, null, DateTime.UtcNow, DateTime.UtcNow));

        await reloaded.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await Task.Yield();

        Assert.That(vm.Conversations[0].LastMessagePreview, Is.EqualTo("Tin thường vừa gửi"));
    }

    private static ChatConversationSummaryDto Summary(
        Guid id,
        string title,
        Guid studentId,
        Guid landlordId,
        string preview,
        string studentName = "Sinh viên",
        string landlordName = "Chủ nhà") =>
        new(
            id,
            Guid.NewGuid(),
            title,
            null,
            studentId,
            studentName,
            landlordId,
            landlordName,
            ChatConversationStatus.AiActive,
            null,
            null,
            preview,
            ChatSenderRole.Student,
            DateTime.UtcNow);

    private static async Task<AuthService> CreateSignedInAuthAsync(Guid userId, AppUserRole role)
    {
        var tokenStore = new InMemoryTokenStore();
        await tokenStore.SaveAsync(ListingChatViewModelTests.CreateJwtWithSubject(userId), DateTime.UtcNow.AddDays(1), role);
        var auth = new AuthService(new StubAuthApiClient(), tokenStore);
        await auth.EnsureSignedInAsync();
        return auth;
    }

    private sealed class FakeInboxApiClient : IChatApiClient
    {
        public Dictionary<(bool AsLandlord, string Cursor), PagedResult<ChatConversationSummaryDto>> Pages { get; } = [];
        public List<string?> RequestedCursors { get; } = [];
        public Action? OnGetConversationsCompleted { get; set; }

        public Task<ChatConversationDto> GetOrCreateListingConversationAsync(Guid listingId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<ChatConversationDto> GetConversationAsync(Guid conversationId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<PagedResult<ChatConversationSummaryDto>> GetConversationsAsync(
            bool asLandlord = false,
            ChatConversationStatus? status = null,
            Guid? listingId = null,
            string? cursor = null,
            int limit = ChatRules.DefaultPageSize,
            CancellationToken cancellationToken = default)
        {
            RequestedCursors.Add(cursor);
            var key = (asLandlord, cursor ?? string.Empty);
            var result = Pages.TryGetValue(key, out var page)
                ? page
                : new PagedResult<ChatConversationSummaryDto>([], new PaginationInfo(limit, null, false));
            OnGetConversationsCompleted?.Invoke();
            return Task.FromResult(result);
        }

        public Task<PagedResult<ChatMessageDto>> GetMessagesAsync(Guid conversationId, string? cursor = null, int limit = ChatRules.DefaultPageSize, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<SendChatMessageResponse> SendMessageAsync(Guid conversationId, string content, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<ChatConversationDto> RequestHandoffAsync(Guid conversationId, string? reason = null, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<ChatConversationDto> CloseConversationAsync(Guid conversationId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }

    private sealed class FakeRealtimeClient : IChatRealtimeClient
    {
        public event Action<ChatMessageDto>? MessageReceived;
        public event Action<ChatConversationDto>? ConversationUpdated;
        public event Action? Reconnected;

        public Task EnsureConnectedAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task JoinConversationAsync(Guid conversationId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task LeaveConversationAsync(Guid conversationId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task DisconnectAsync() => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        public void EmitConversationUpdated(ChatConversationDto dto) => ConversationUpdated?.Invoke(dto);
        public void EmitReconnected() => Reconnected?.Invoke();
        public void EmitMessage(ChatMessageDto dto) => MessageReceived?.Invoke(dto);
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
        public Task<RegisterChallengeResponse> BeginRegistrationAsync(RegisterRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<LoginResponse> VerifyRegistrationAsync(VerifyRegistrationRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task LogoutAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class StubNavigationService : INavigationService
    {
        public Task GoToRoomDetailAsync(Guid listingId) => Task.CompletedTask;
        public Task GoToLoginAsync() => Task.CompletedTask;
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
