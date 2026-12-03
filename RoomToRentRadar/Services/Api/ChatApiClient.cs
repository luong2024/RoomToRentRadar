using System.Net.Http.Json;
using RoomToRentRadar.Shared.Chat;
using RoomToRentRadar.Shared.Pagination;
using RoomToRentRadar.Shared.Serialization;

namespace RoomToRentRadar.Services.Api;

public sealed class ChatApiClient(HttpClient httpClient) : IChatApiClient
{
    public async Task<ChatConversationDto> GetOrCreateListingConversationAsync(
        Guid listingId,
        CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.PostAsync(
            $"api/v1/listings/{listingId}/chat",
            content: null,
            cancellationToken);
        return await ReadRequiredAsync<ChatConversationDto>(response, cancellationToken);
    }

    public async Task<ChatConversationDto> GetConversationAsync(
        Guid conversationId,
        CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.GetAsync(
            $"api/v1/chat/conversations/{conversationId}",
            cancellationToken);
        return await ReadRequiredAsync<ChatConversationDto>(response, cancellationToken);
    }

    public async Task<PagedResult<ChatConversationSummaryDto>> GetConversationsAsync(
        bool asLandlord = false,
        ChatConversationStatus? status = null,
        Guid? listingId = null,
        string? cursor = null,
        int limit = ChatRules.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        var query = new List<string>
        {
            $"as_landlord={(asLandlord ? "true" : "false")}",
            $"limit={limit}"
        };

        if (status.HasValue)
        {
            var wire = status.Value switch
            {
                ChatConversationStatus.AiActive => "ai_active",
                ChatConversationStatus.HandoffPending => "handoff_pending",
                ChatConversationStatus.LandlordActive => "landlord_active",
                ChatConversationStatus.Closed => "closed",
                _ => "ai_active"
            };
            query.Add($"status={Uri.EscapeDataString(wire)}");
        }

        if (listingId.HasValue)
        {
            query.Add($"listing_id={listingId.Value}");
        }

        if (!string.IsNullOrWhiteSpace(cursor))
        {
            query.Add($"cursor={Uri.EscapeDataString(cursor)}");
        }

        var url = $"api/v1/chat/conversations?{string.Join("&", query)}";
        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<PagedResult<ChatConversationSummaryDto>>(response, cancellationToken);
    }

    public async Task<PagedResult<ChatMessageDto>> GetMessagesAsync(
        Guid conversationId,
        string? cursor = null,
        int limit = ChatRules.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        var url = $"api/v1/chat/conversations/{conversationId}/messages?limit={limit}";
        if (!string.IsNullOrWhiteSpace(cursor))
        {
            url += $"&cursor={Uri.EscapeDataString(cursor)}";
        }

        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<PagedResult<ChatMessageDto>>(response, cancellationToken);
    }

    public async Task<SendChatMessageResponse> SendMessageAsync(
        Guid conversationId,
        string content,
        CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.PostAsJsonAsync(
            $"api/v1/chat/conversations/{conversationId}/messages",
            new SendChatMessageRequest(content),
            ApiJson.Options,
            cancellationToken);
        return await ReadRequiredAsync<SendChatMessageResponse>(response, cancellationToken);
    }

    public async Task<ChatConversationDto> RequestHandoffAsync(
        Guid conversationId,
        string? reason = null,
        CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.PostAsJsonAsync(
            $"api/v1/chat/conversations/{conversationId}/handoff",
            new RequestHandoffRequest(reason),
            ApiJson.Options,
            cancellationToken);
        return await ReadRequiredAsync<ChatConversationDto>(response, cancellationToken);
    }

    public async Task<ChatConversationDto> CloseConversationAsync(
        Guid conversationId,
        CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.PostAsync(
            $"api/v1/chat/conversations/{conversationId}/close",
            content: null,
            cancellationToken);
        return await ReadRequiredAsync<ChatConversationDto>(response, cancellationToken);
    }

    private static async Task<T> ReadRequiredAsync<T>(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        if (!response.IsSuccessStatusCode)
        {
            var problem = await ApiProblemReader.ReadAsync(response, cancellationToken);
            throw new ApiException(problem.StatusCode, problem.Message, problem.Code);
        }

        return await response.Content.ReadFromJsonAsync<T>(ApiJson.Options, cancellationToken)
            ?? throw new InvalidOperationException("The chat endpoint returned an empty response.");
    }
}
