using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RoomToRentRadar.Api.Tests.Infrastructure;
using RoomToRentRadar.Ports.Models.Chat;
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
    private static readonly Guid StudentId = new("cccccccc-0000-0000-0000-000000000001");
    private static readonly Guid LandlordId = new("cccccccc-0000-0000-0000-000000000002");

    private ListingsApiFactory _factory = null!;
    private HttpClient _client = null!;
    private Guid _publishedListingId;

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

        await TestListingsSeed.SeedAsync(dbContext);
        var listing = await dbContext.Listings
            .FirstAsync(l => l.Status == ListingStatus.Published);
        listing.OwnerId = LandlordId;
        listing.LandlordName = "Anh Chủ Trọ";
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
        var loginResponse = await _client.PostAsJsonAsync(
            "api/v1/auth/login",
            new LoginRequest(email, TestUsersSeed.Password),
            ApiJson.Options);
        loginResponse.EnsureSuccessStatusCode();
        var auth = await loginResponse.Content.ReadFromJsonAsync<LoginResponse>(ApiJson.Options);
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.AccessToken);
    }
}
