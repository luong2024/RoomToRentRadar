using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RoomToRentRadar.Api.Tests.Infrastructure;
using RoomToRentRadar.Ports.Models.Chat;
using RoomToRentRadar.Ports.Outbound.Services;
using RoomToRentRadar.Shared.Auth;
using RoomToRentRadar.Shared.Chat;
using RoomToRentRadar.Shared.Listings;
using RoomToRentRadar.Shared.Pagination;
using RoomToRentRadar.Shared.Serialization;
using RoomToRentRadar.SqliteDataAccess;

namespace RoomToRentRadar.Api.Tests.Integration;

[TestFixture]
public sealed class ChatEndpointTests
{
    private const string StudentEmail = "chat-student@example.test";
    private const string LandlordEmail = "chat-landlord@example.test";
    private const string OutsiderEmail = "chat-outsider@example.test";
    private const string OtherLandlordEmail = "chat-other-landlord@example.test";

    private static readonly Guid StudentId = new("cccccccc-0000-0000-0000-000000000001");
    private static readonly Guid LandlordId = new("cccccccc-0000-0000-0000-000000000002");
    private static readonly Guid OutsiderId = new("cccccccc-0000-0000-0000-000000000003");
    private static readonly Guid OtherLandlordId = new("cccccccc-0000-0000-0000-000000000004");

    private ListingsApiFactory _factory = null!;
    private HttpClient _client = null!;
    private Guid _publishedListingId;
    private Guid _unpublishedListingId;
    private List<Guid> _publishedListingIds = [];

    [OneTimeSetUp]
    public async Task OneTimeSetUp()
    {
        _factory = new ListingsApiFactory();
        await _factory.InitializeDatabaseAsync();
        _client = _factory.CreateClient();
    }

    [SetUp]
    public async Task SetUp()
    {
        await _factory.ResetDataAsync();
        await using var scope = _factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        await TestUsersSeed.SeedAdditionalAsync(
            dbContext, StudentId, StudentEmail, UserRole.Student, "Minh Sinh Viên");
        await TestUsersSeed.SeedAdditionalAsync(
            dbContext, LandlordId, LandlordEmail, UserRole.Landlord, "Anh Chủ Trọ");
        await TestUsersSeed.SeedAdditionalAsync(
            dbContext, OutsiderId, OutsiderEmail, UserRole.Student, "Người Ngoài Cuộc");
        await TestUsersSeed.SeedAdditionalAsync(
            dbContext, OtherLandlordId, OtherLandlordEmail, UserRole.Landlord, "Chủ Trọ Khác");

        await TestListingsSeed.SeedAsync(dbContext);
        var published = await dbContext.Listings
            .Where(l => l.Status == ListingStatus.Published)
            .OrderBy(l => l.Id)
            .Take(5)
            .ToListAsync();
        foreach (var listing in published)
        {
            listing.OwnerId = LandlordId;
            listing.LandlordName = "Anh Chủ Trọ";
        }

        var unpublished = await dbContext.Listings
            .FirstAsync(l => l.Status != ListingStatus.Published);
        unpublished.OwnerId = LandlordId;

        await dbContext.SaveChangesAsync();
        _publishedListingIds = published.Select(l => l.Id).ToList();
        _publishedListingId = _publishedListingIds[0];
        _unpublishedListingId = unpublished.Id;
    }

    [OneTimeTearDown]
    public void OneTimeTearDown()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    [Test]
    public async Task GetOrCreateListingConversation_StudentStartsChat_ReturnsAiActiveWithWelcomeMessage()
    {
        await AuthenticateAsAsync(StudentEmail);

        var response = await _client.PostAsync($"api/v1/listings/{_publishedListingId}/chat", null);
        var conversation = await response.Content.ReadFromJsonAsync<ChatConversationDto>(ApiJson.Options);

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(conversation, Is.Not.Null);
            Assert.That(conversation!.ListingId, Is.EqualTo(_publishedListingId));
            Assert.That(conversation.StudentId, Is.EqualTo(StudentId));
            Assert.That(conversation.LandlordId, Is.EqualTo(LandlordId));
            Assert.That(conversation.Status, Is.EqualTo(ChatConversationStatus.AiActive));
        });

        var messagesResponse = await _client.GetAsync($"api/v1/chat/conversations/{conversation!.Id}/messages");
        var messages = await messagesResponse.Content.ReadFromJsonAsync<PagedResult<ChatMessageDto>>(ApiJson.Options);
        Assert.That(messages!.Data, Has.Count.EqualTo(1));
        Assert.That(messages.Data[0].SenderRole, Is.EqualTo(ChatSenderRole.AiAssistant));
    }

    [Test]
    public async Task GetOrCreateListingConversation_OwnerStartsChatOnOwnListing_Returns422()
    {
        await AuthenticateAsAsync(LandlordEmail);

        var response = await _client.PostAsync($"api/v1/listings/{_publishedListingId}/chat", null);
        var body = await response.Content.ReadAsStringAsync();

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.UnprocessableEntity));
            Assert.That(body, Does.Contain(ChatErrorCodes.CannotChatOwnListing));
        });
    }

    [Test]
    public async Task GetOrCreateListingConversation_UnpublishedListing_Returns409()
    {
        await AuthenticateAsAsync(StudentEmail);

        var response = await _client.PostAsync($"api/v1/listings/{_unpublishedListingId}/chat", null);
        var code = await ReadProblemCodeAsync(response);

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(code, Is.EqualTo(ChatErrorCodes.ListingUnavailable));
        });
    }

    [Test]
    public async Task ChatEndpoints_Unauthenticated_Returns401()
    {
        _client.DefaultRequestHeaders.Authorization = null;

        var startResp = await _client.PostAsync($"api/v1/listings/{_publishedListingId}/chat", null);
        var listResp = await _client.GetAsync("api/v1/chat/conversations");

        Assert.Multiple(() =>
        {
            Assert.That(startResp.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(listResp.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        });
    }

    [Test]
    public async Task ConversationEndpoints_NonParticipant_Returns403ForEveryOperation()
    {
        await AuthenticateAsAsync(StudentEmail);
        var conv = await StartConversationAsync();

        await AuthenticateAsAsync(OutsiderEmail);
        var getResp = await _client.GetAsync($"api/v1/chat/conversations/{conv.Id}");
        var msgResp = await _client.GetAsync($"api/v1/chat/conversations/{conv.Id}/messages");
        var sendResp = await _client.PostAsJsonAsync(
            $"api/v1/chat/conversations/{conv.Id}/messages",
            new SendChatMessageRequest("Xin chào"),
            ApiJson.Options);
        var handoffResp = await _client.PostAsJsonAsync(
            $"api/v1/chat/conversations/{conv.Id}/handoff",
            new RequestHandoffRequest("Cần gặp chủ nhà"),
            ApiJson.Options);
        var closeResp = await _client.PostAsync($"api/v1/chat/conversations/{conv.Id}/close", null);

        Assert.Multiple(() =>
        {
            Assert.That(getResp.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(msgResp.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(sendResp.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(handoffResp.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(closeResp.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        });
    }

    [Test]
    public async Task RequestHandoff_LandlordCallsEndpoint_Returns403()
    {
        await AuthenticateAsAsync(StudentEmail);
        var conv = await StartConversationAsync();

        await AuthenticateAsAsync(LandlordEmail);
        var response = await _client.PostAsJsonAsync(
            $"api/v1/chat/conversations/{conv.Id}/handoff",
            new RequestHandoffRequest("Test"),
            ApiJson.Options);
        var code = await ReadProblemCodeAsync(response);

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(code, Is.EqualTo(ChatErrorCodes.ConversationForbidden));
        });
    }

    [Test]
    public async Task SendMessage_AndHandoff_EnforceLengthLimitsAndClosedState()
    {
        await AuthenticateAsAsync(StudentEmail);
        var conv = await StartConversationAsync();

        var emptyResp = await _client.PostAsJsonAsync(
            $"api/v1/chat/conversations/{conv.Id}/messages",
            new SendChatMessageRequest("   "),
            ApiJson.Options);
        var overMaxMsgResp = await _client.PostAsJsonAsync(
            $"api/v1/chat/conversations/{conv.Id}/messages",
            new SendChatMessageRequest(new string('a', ChatRules.MaxMessageLength + 1)),
            ApiJson.Options);
        var overMaxHandoffResp = await _client.PostAsJsonAsync(
            $"api/v1/chat/conversations/{conv.Id}/handoff",
            new RequestHandoffRequest(new string('b', ChatRules.MaxHandoffReasonLength + 1)),
            ApiJson.Options);
        var invalidStatusResp = await _client.GetAsync("api/v1/chat/conversations?status=not_a_status");

        var closeResp = await _client.PostAsync($"api/v1/chat/conversations/{conv.Id}/close", null);
        var sendAfterCloseResp = await _client.PostAsJsonAsync(
            $"api/v1/chat/conversations/{conv.Id}/messages",
            new SendChatMessageRequest("Gửi sau khi đóng"),
            ApiJson.Options);

        Assert.Multiple(() =>
        {
            Assert.That(emptyResp.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(overMaxMsgResp.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(overMaxHandoffResp.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(invalidStatusResp.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(closeResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(sendAfterCloseResp.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        });
    }

    [Test]
    public async Task GetOrCreateListingConversation_ConcurrentRequests_AllSucceedWithSingleConversationRow()
    {
        var token = await LoginAndGetTokenAsync(StudentEmail);

        var tasks = Enumerable.Range(0, 8).Select(async _ =>
        {
            using var client = _factory.CreateClient();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await client.PostAsync($"api/v1/listings/{_publishedListingId}/chat", null);
            var dto = response.IsSuccessStatusCode
                ? await response.Content.ReadFromJsonAsync<ChatConversationDto>(ApiJson.Options)
                : null;
            return (response.StatusCode, dto);
        });

        var results = await Task.WhenAll(tasks);

        await using var scope = _factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var conversationCount = await dbContext.ChatConversations
            .CountAsync(c => c.ListingId == _publishedListingId && c.StudentId == StudentId);
        var messageCount = await dbContext.ChatMessages.CountAsync();

        Assert.Multiple(() =>
        {
            Assert.That(results.Select(r => r.StatusCode), Is.All.EqualTo(HttpStatusCode.OK));
            Assert.That(results.Select(r => r.dto!.Id).Distinct().Count(), Is.EqualTo(1));
            Assert.That(conversationCount, Is.EqualTo(1));
            Assert.That(messageCount, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task GetMessages_MoreThanPageSize_PaginatesChronologicallyWithoutDuplicatesOrGaps()
    {
        await AuthenticateAsAsync(StudentEmail);
        var conv = await StartConversationAsync();

        // Send 6 student messages -> 1 welcome + 6 student + 6 AI = 13 total messages.
        for (var i = 1; i <= 6; i++)
        {
            var resp = await _client.PostAsJsonAsync(
                $"api/v1/chat/conversations/{conv.Id}/messages",
                new SendChatMessageRequest($"Câu hỏi giá phòng số {i}"),
                ApiJson.Options);
            Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        }

        var collected = new List<ChatMessageDto>();
        string? cursor = null;
        var pageCount = 0;

        do
        {
            var url = $"api/v1/chat/conversations/{conv.Id}/messages?limit=5"
                + (cursor is null ? string.Empty : $"&cursor={Uri.EscapeDataString(cursor)}");
            var pageResponse = await _client.GetAsync(url);
            Assert.That(pageResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            var page = (await pageResponse.Content.ReadFromJsonAsync<PagedResult<ChatMessageDto>>(ApiJson.Options))!;

            // Each page is returned oldest-to-newest; prepending older pages builds the full chronological thread.
            Assert.That(page.Data.Select(m => m.CreatedAt), Is.Ordered.Ascending);
            collected.InsertRange(0, page.Data);
            cursor = page.Pagination.HasMore ? page.Pagination.NextCursor : null;
            pageCount++;
        } while (cursor is not null);

        Assert.Multiple(() =>
        {
            Assert.That(pageCount, Is.EqualTo(3));
            Assert.That(collected, Has.Count.EqualTo(13));
            Assert.That(collected.Select(m => m.Id).Distinct().Count(), Is.EqualTo(13));
            Assert.That(collected.Select(m => m.CreatedAt), Is.Ordered.Ascending);
        });
    }

    [Test]
    public async Task GetConversations_MoreThanPageSize_PaginatesWithoutDuplicatesOrGaps()
    {
        await AuthenticateAsAsync(StudentEmail);
        foreach (var listingId in _publishedListingIds)
        {
            var startResp = await _client.PostAsync($"api/v1/listings/{listingId}/chat", null);
            Assert.That(startResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        }

        var collected = new List<ChatConversationSummaryDto>();
        string? cursor = null;
        var pageCount = 0;

        do
        {
            var url = "api/v1/chat/conversations?as_landlord=false&limit=2"
                + (cursor is null ? string.Empty : $"&cursor={Uri.EscapeDataString(cursor)}");
            var resp = await _client.GetAsync(url);
            Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            var page = (await resp.Content.ReadFromJsonAsync<PagedResult<ChatConversationSummaryDto>>(ApiJson.Options))!;
            collected.AddRange(page.Data);
            cursor = page.Pagination.HasMore ? page.Pagination.NextCursor : null;
            pageCount++;
        } while (cursor is not null);

        Assert.Multiple(() =>
        {
            Assert.That(pageCount, Is.EqualTo(3));
            Assert.That(collected, Has.Count.EqualTo(_publishedListingIds.Count));
            Assert.That(collected.Select(c => c.Id).Distinct().Count(), Is.EqualTo(_publishedListingIds.Count));
            Assert.That(collected.Select(c => c.LastMessageAt), Is.Ordered.Descending);
        });
    }

    [Test]
    public async Task ChatHub_NormalMessage_DeliversMessageReceivedToConversationAndConversationUpdatedToLandlordInbox()
    {
        var studentToken = await LoginAndGetTokenAsync(StudentEmail);
        var landlordToken = await LoginAndGetTokenAsync(LandlordEmail);
        var outsiderToken = await LoginAndGetTokenAsync(OutsiderEmail);

        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", studentToken);
        var conv = await StartConversationAsync();

        using var studentSocket = await ConnectSignalRWebSocketAsync(studentToken);
        using var landlordInboxSocket = await ConnectSignalRWebSocketAsync(landlordToken);
        using var outsiderSocket = await ConnectSignalRWebSocketAsync(outsiderToken);

        // Student joins conversation group; landlord stays on inbox (UserGroup only); outsider is rejected.
        var studentJoin = await InvokeHubMethodAsync(studentSocket, "1", "JoinConversationAsync", conv.Id);
        var outsiderJoin = await InvokeHubMethodAsync(outsiderSocket, "2", "JoinConversationAsync", conv.Id);

        Assert.Multiple(() =>
        {
            Assert.That(studentJoin.TryGetProperty("error", out _), Is.False, "Participant must be allowed to join conversation group");
            Assert.That(outsiderJoin.TryGetProperty("error", out _), Is.True, "Non-participant must be rejected from joining conversation group");
        });

        // Send a normal student message that does NOT change conversation status (remains AiActive).
        var sendResp = await _client.PostAsJsonAsync(
            $"api/v1/chat/conversations/{conv.Id}/messages",
            new SendChatMessageRequest("Giá thuê phòng này bao nhiêu?"),
            ApiJson.Options);
        Assert.That(sendResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var studentEvents = await ReadSignalREventsAsync(studentSocket, expectedCount: 3, TimeSpan.FromSeconds(5));
        var landlordInboxEvents = await ReadSignalREventsAsync(landlordInboxSocket, expectedCount: 1, TimeSpan.FromSeconds(5));
        var outsiderEvents = await ReadSignalREventsAsync(outsiderSocket, expectedCount: 1, TimeSpan.FromMilliseconds(350));

        Assert.Multiple(() =>
        {
            Assert.That(
                studentEvents.Count(e => e.GetProperty("target").GetString() == ChatRules.MessageReceivedEvent),
                Is.EqualTo(2),
                "Conversation group should receive both student message and AI reply");
            Assert.That(
                landlordInboxEvents.Any(e => e.GetProperty("target").GetString() == ChatRules.ConversationUpdatedEvent),
                Is.True,
                "Landlord inbox (UserGroup) must receive ConversationUpdated even on a normal message without status transition");
            Assert.That(outsiderEvents, Is.Empty, "Non-participant must never receive messages or updates");
        });
    }

    [Test]
    public async Task SendMessage_StudentAsksPrice_ReturnsAiReplyFromListingDb()
    {
        await AuthenticateAsAsync(StudentEmail);
        var conv = await StartConversationAsync();

        var response = await _client.PostAsJsonAsync(
            $"api/v1/chat/conversations/{conv.Id}/messages",
            new SendChatMessageRequest("Giá thuê và tiền cọc bao nhiêu?"),
            ApiJson.Options);
        var payload = await response.Content.ReadFromJsonAsync<SendChatMessageResponse>(ApiJson.Options);

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(payload, Is.Not.Null);
            Assert.That(payload!.UserMessage.SenderRole, Is.EqualTo(ChatSenderRole.Student));
            Assert.That(payload.AiReply, Is.Not.Null);
            Assert.That(payload.AiReply!.SenderRole, Is.EqualTo(ChatSenderRole.AiAssistant));
            Assert.That(payload.Conversation.Status, Is.EqualTo(ChatConversationStatus.AiActive));
        });
    }

    [Test]
    public async Task SendMessage_StudentAsksScheduleViewing_AiTriggersHandoffPending()
    {
        await AuthenticateAsAsync(StudentEmail);
        var conv = await StartConversationAsync();

        var response = await _client.PostAsJsonAsync(
            $"api/v1/chat/conversations/{conv.Id}/messages",
            new SendChatMessageRequest("Cho mình hẹn lịch xem phòng cuối tuần này nhé"),
            ApiJson.Options);
        var payload = await response.Content.ReadFromJsonAsync<SendChatMessageResponse>(ApiJson.Options);

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(payload!.AiReply, Is.Not.Null);
            Assert.That(payload.AiReply!.SuggestedHandoff, Is.True);
            Assert.That(payload.Conversation.Status, Is.EqualTo(ChatConversationStatus.HandoffPending));
            Assert.That(payload.Conversation.HandoffRequestedAt, Is.Not.Null);
        });
    }

    [Test]
    public async Task SendMessage_LandlordRepliesAfterHandoff_TransitionsToLandlordActiveAndStopsAi()
    {
        await AuthenticateAsAsync(StudentEmail);
        var conv = await StartConversationAsync();

        var handoffResponse = await _client.PostAsJsonAsync(
            $"api/v1/chat/conversations/{conv.Id}/handoff",
            new RequestHandoffRequest("Muốn hỏi giờ xem phòng"),
            ApiJson.Options);
        Assert.That(handoffResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        await AuthenticateAsAsync(LandlordEmail);
        var inboxResponse = await _client.GetAsync("api/v1/chat/conversations?as_landlord=true&status=handoff_pending");
        var inbox = await inboxResponse.Content.ReadFromJsonAsync<PagedResult<ChatConversationSummaryDto>>(ApiJson.Options);
        Assert.That(inbox!.Data, Has.Count.EqualTo(1));

        var landlordReplyResponse = await _client.PostAsJsonAsync(
            $"api/v1/chat/conversations/{conv.Id}/messages",
            new SendChatMessageRequest("Chào bạn, thứ 7 lúc 9h sáng bạn qua xem phòng nhé!"),
            ApiJson.Options);
        var landlordPayload = await landlordReplyResponse.Content.ReadFromJsonAsync<SendChatMessageResponse>(ApiJson.Options);

        Assert.Multiple(() =>
        {
            Assert.That(landlordReplyResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(landlordPayload!.Conversation.Status, Is.EqualTo(ChatConversationStatus.LandlordActive));
            Assert.That(landlordPayload.AiReply, Is.Null);
        });

        // Student follow-up should NOT trigger AI once LandlordActive
        await AuthenticateAsAsync(StudentEmail);
        var studentFollowUp = await _client.PostAsJsonAsync(
            $"api/v1/chat/conversations/{conv.Id}/messages",
            new SendChatMessageRequest("Dạ vâng em cảm ơn anh!"),
            ApiJson.Options);
        var studentPayload = await studentFollowUp.Content.ReadFromJsonAsync<SendChatMessageResponse>(ApiJson.Options);

        Assert.Multiple(() =>
        {
            Assert.That(studentFollowUp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(studentPayload!.AiReply, Is.Null);
            Assert.That(studentPayload.Conversation.Status, Is.EqualTo(ChatConversationStatus.LandlordActive));
        });

        // Student tagging @AI should STILL get an AI reply even while LandlordActive
        var aiMentionResponse = await _client.PostAsJsonAsync(
            $"api/v1/chat/conversations/{conv.Id}/messages",
            new SendChatMessageRequest("@AI phòng này giá thuê bao nhiêu?"),
            ApiJson.Options);
        var aiMentionPayload = await aiMentionResponse.Content.ReadFromJsonAsync<SendChatMessageResponse>(ApiJson.Options);

        Assert.Multiple(() =>
        {
            Assert.That(aiMentionResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(aiMentionPayload!.AiReply, Is.Not.Null);
            Assert.That(aiMentionPayload.AiReply!.SenderRole, Is.EqualTo(ChatSenderRole.AiAssistant));
            Assert.That(aiMentionPayload.Conversation.Status, Is.EqualTo(ChatConversationStatus.LandlordActive));
        });
    }

    private async Task<ChatConversationDto> StartConversationAsync()
    {
        var response = await _client.PostAsync($"api/v1/listings/{_publishedListingId}/chat", null);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ChatConversationDto>(ApiJson.Options))!;
    }

    private async Task AuthenticateAsAsync(string email)
    {
        var token = await LoginAndGetTokenAsync(email);
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
    }

    private async Task<string> LoginAndGetTokenAsync(string email)
    {
        var loginResponse = await _client.PostAsJsonAsync(
            "api/v1/auth/login",
            new LoginRequest(email, TestUsersSeed.Password),
            ApiJson.Options);
        loginResponse.EnsureSuccessStatusCode();
        var auth = await loginResponse.Content.ReadFromJsonAsync<LoginResponse>(ApiJson.Options);
        return auth!.AccessToken;
    }

    private static async Task<string?> ReadProblemCodeAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.TryGetProperty("code", out var code)
            ? code.GetString()
            : null;
    }

    private async Task<WebSocket> ConnectSignalRWebSocketAsync(string accessToken)
    {
        var wsClient = _factory.Server.CreateWebSocketClient();
        var uri = new Uri($"ws://localhost{ChatRules.HubPath}?access_token={Uri.EscapeDataString(accessToken)}");
        var socket = await wsClient.ConnectAsync(uri, CancellationToken.None);

        await SendSignalRFrameAsync(socket, """{"protocol":"json","version":1}""");
        var handshake = await ReceiveSignalRMessageAsync(socket, TimeSpan.FromSeconds(5));
        Assert.That(handshake, Is.Not.Null);
        Assert.That(handshake!.Value.TryGetProperty("error", out _), Is.False);
        return socket;
    }

    private static async Task<JsonElement> InvokeHubMethodAsync(
        WebSocket socket,
        string invocationId,
        string target,
        Guid argument)
    {
        var payload = JsonSerializer.Serialize(new
        {
            type = 1,
            invocationId,
            target,
            arguments = new[] { argument }
        });
        await SendSignalRFrameAsync(socket, payload);

        while (true)
        {
            var message = await ReceiveSignalRMessageAsync(socket, TimeSpan.FromSeconds(5));
            Assert.That(message, Is.Not.Null);
            if (message!.Value.TryGetProperty("type", out var typeProp) && typeProp.GetInt32() == 3)
            {
                return message.Value;
            }
        }
    }

    private static async Task<List<JsonElement>> ReadSignalREventsAsync(
        WebSocket socket,
        int expectedCount,
        TimeSpan timeout)
    {
        var events = new List<JsonElement>();
        var deadline = DateTime.UtcNow + timeout;

        while (events.Count < expectedCount && DateTime.UtcNow < deadline)
        {
            var remaining = deadline - DateTime.UtcNow;
            if (remaining <= TimeSpan.Zero)
            {
                break;
            }

            var message = await ReceiveSignalRMessageAsync(socket, remaining);
            if (message is null)
            {
                break;
            }

            if (message.Value.TryGetProperty("type", out var typeProp) && typeProp.GetInt32() == 1)
            {
                events.Add(message.Value);
            }
        }

        return events;
    }

    private static async Task SendSignalRFrameAsync(WebSocket socket, string json)
    {
        var bytes = Encoding.UTF8.GetBytes(json + "\u001e");
        await socket.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, CancellationToken.None);
    }

    private static async Task<JsonElement?> ReceiveSignalRMessageAsync(WebSocket socket, TimeSpan timeout)
    {
        using var cts = new CancellationTokenSource(timeout);
        var buffer = new byte[8192];
        var builder = new StringBuilder();

        try
        {
            while (true)
            {
                var result = await socket.ReceiveAsync(buffer, cts.Token);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    return null;
                }

                builder.Append(Encoding.UTF8.GetString(buffer, 0, result.Count));
                if (result.EndOfMessage)
                {
                    var frame = builder.ToString().Split('\u001e', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
                    if (string.IsNullOrWhiteSpace(frame))
                    {
                        builder.Clear();
                        continue;
                    }

                    using var doc = JsonDocument.Parse(frame);
                    return doc.RootElement.Clone();
                }
            }
        }
        catch (OperationCanceledException)
        {
            return null;
        }
    }
}

[TestFixture]
public sealed class ChatAiSanitizationIntegrationTests
{
    private const string StudentEmail = "chat-sanitize-student@example.test";
    private static readonly Guid StudentId = new("dddddddd-0000-0000-0000-000000000001");
    private static readonly Guid LandlordId = new("dddddddd-0000-0000-0000-000000000002");

    private ListingsApiFactory _factory = null!;
    private HttpClient _client = null!;
    private Guid _publishedListingId;

    [OneTimeSetUp]
    public async Task OneTimeSetUp()
    {
        _factory = new ListingsApiFactory(services =>
        {
            services.RemoveAll<IListingChatAiResponder>();
            services.AddSingleton<IListingChatAiResponder>(new OverlongAiResponder());
        });
        await _factory.InitializeDatabaseAsync();
        _client = _factory.CreateClient();
    }

    [SetUp]
    public async Task SetUp()
    {
        await _factory.ResetDataAsync();
        await using var scope = _factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        await TestUsersSeed.SeedAdditionalAsync(dbContext, StudentId, StudentEmail, UserRole.Student, "Minh");
        await TestUsersSeed.SeedAdditionalAsync(dbContext, LandlordId, "chat-sanitize-landlord@example.test", UserRole.Landlord, "Chủ nhà");
        await TestListingsSeed.SeedAsync(dbContext);
        var listing = await dbContext.Listings.FirstAsync(l => l.Status == ListingStatus.Published);
        listing.OwnerId = LandlordId;
        await dbContext.SaveChangesAsync();
        _publishedListingId = listing.Id;
    }

    [OneTimeTearDown]
    public void OneTimeTearDown()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    [Test]
    public async Task SendMessage_WhenAiExceedsDbCheckConstraints_PersistsSanitizedTextAndReturns200()
    {
        var loginResponse = await _client.PostAsJsonAsync(
            "api/v1/auth/login",
            new LoginRequest(StudentEmail, TestUsersSeed.Password),
            ApiJson.Options);
        var auth = (await loginResponse.Content.ReadFromJsonAsync<LoginResponse>(ApiJson.Options))!;
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);

        var startResp = await _client.PostAsync($"api/v1/listings/{_publishedListingId}/chat", null);
        var conv = (await startResp.Content.ReadFromJsonAsync<ChatConversationDto>(ApiJson.Options))!;

        var sendResp = await _client.PostAsJsonAsync(
            $"api/v1/chat/conversations/{conv.Id}/messages",
            new SendChatMessageRequest("Hỏi thông tin rất dài"),
            ApiJson.Options);
        var payload = await sendResp.Content.ReadFromJsonAsync<SendChatMessageResponse>(ApiJson.Options);

        Assert.Multiple(() =>
        {
            Assert.That(sendResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(payload, Is.Not.Null);
            Assert.That(payload!.AiReply, Is.Not.Null);
            Assert.That(payload.AiReply!.Content.Length, Is.InRange(1, ChatRules.MaxMessageLength));
            Assert.That(payload.Conversation.Status, Is.EqualTo(ChatConversationStatus.HandoffPending));
            Assert.That(payload.Conversation.HandoffReason, Is.Not.Null);
            Assert.That(payload.Conversation.HandoffReason!.Length, Is.InRange(1, ChatRules.MaxHandoffReasonLength));
        });
    }

    private sealed class OverlongAiResponder : IListingChatAiResponder
    {
        public Task<AiChatReply> GenerateReplyAsync(
            ListingChatContext context,
            string userMessage,
            CancellationToken cancellationToken) =>
            Task.FromResult(new AiChatReply(
                new string('X', ChatRules.MaxMessageLength + 500),
                SuggestHandoff: true,
                HandoffReason: new string('R', ChatRules.MaxHandoffReasonLength + 200)));
    }
}

[TestFixture]
public sealed class ChatRateLimitTests
{
    private const string StudentEmail = "chat-ratelimit-student@example.test";
    private static readonly Guid StudentId = new("eeeeeeee-0000-0000-0000-000000000001");
    private static readonly Guid LandlordId = new("eeeeeeee-0000-0000-0000-000000000002");

    private ListingsApiFactory _factory = null!;
    private HttpClient _client = null!;
    private Guid _publishedListingId;

    [OneTimeSetUp]
    public async Task OneTimeSetUp()
    {
        _factory = new ListingsApiFactory(services =>
            services.Configure<ChatAiOptions>(options =>
            {
                options.RateLimitPerMinute = 2;
            }));
        await _factory.InitializeDatabaseAsync();
        _client = _factory.CreateClient();
    }

    [SetUp]
    public async Task SetUp()
    {
        await _factory.ResetDataAsync();
        await using var scope = _factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        await TestUsersSeed.SeedAdditionalAsync(dbContext, StudentId, StudentEmail, UserRole.Student, "Minh");
        await TestUsersSeed.SeedAdditionalAsync(dbContext, LandlordId, "chat-ratelimit-landlord@example.test", UserRole.Landlord, "Chủ nhà");
        await TestListingsSeed.SeedAsync(dbContext);
        var listing = await dbContext.Listings.FirstAsync(l => l.Status == ListingStatus.Published);
        listing.OwnerId = LandlordId;
        await dbContext.SaveChangesAsync();
        _publishedListingId = listing.Id;
    }

    [OneTimeTearDown]
    public void OneTimeTearDown()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    [Test]
    public async Task SendMessage_ExceedingConfiguredRateLimitPerMinute_Returns429WithRetryAfter()
    {
        var loginResponse = await _client.PostAsJsonAsync(
            "api/v1/auth/login",
            new LoginRequest(StudentEmail, TestUsersSeed.Password),
            ApiJson.Options);
        var auth = (await loginResponse.Content.ReadFromJsonAsync<LoginResponse>(ApiJson.Options))!;
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);

        var startResp = await _client.PostAsync($"api/v1/listings/{_publishedListingId}/chat", null);
        var conv = (await startResp.Content.ReadFromJsonAsync<ChatConversationDto>(ApiJson.Options))!;

        var first = await _client.PostAsJsonAsync($"api/v1/chat/conversations/{conv.Id}/messages", new SendChatMessageRequest("Tin 1"), ApiJson.Options);
        var second = await _client.PostAsJsonAsync($"api/v1/chat/conversations/{conv.Id}/messages", new SendChatMessageRequest("Tin 2"), ApiJson.Options);
        var third = await _client.PostAsJsonAsync($"api/v1/chat/conversations/{conv.Id}/messages", new SendChatMessageRequest("Tin 3"), ApiJson.Options);

        using var document = JsonDocument.Parse(await third.Content.ReadAsStringAsync());
        var code = document.RootElement.TryGetProperty("code", out var codeElement)
            ? codeElement.GetString()
            : null;

        Assert.Multiple(() =>
        {
            Assert.That(first.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(second.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(third.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests));
            Assert.That(code, Is.EqualTo(ChatErrorCodes.RateLimited));
            Assert.That(third.Headers.Contains("Retry-After"), Is.True);
        });
    }
}
