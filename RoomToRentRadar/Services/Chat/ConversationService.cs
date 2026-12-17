using System.Globalization;
using System.Net;
using System.Text.Json.Serialization;
using RoomToRentRadar.Infrastructure.Api;
using RoomToRentRadar.Models.Chat;

namespace RoomToRentRadar.Services.Chat;

/// <summary>
/// HTTP-backed conversation operations. The service owns wire DTOs so view models
/// remain independent of the backend's JSON contract.
/// </summary>
public sealed class ConversationService(IApiClient apiClient, IPatchApiClient patchApiClient, IDeleteApiClient deleteApiClient) : IConversationService
{
    private const int MaxPageSize = 50;

    public Task<ChatResult<ConversationDetailModel>> CreateOrGetConversationAsync(
        string roomId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            return Task.FromResult(ChatResult<ConversationDetailModel>.Failure("Room information is missing.", isValidationError: true));
        }

        return ExecuteAsync(
            () => apiClient.PostAsync<CreateConversationRequest, ConversationResponse>(
                "api/conversations",
                new CreateConversationRequest(roomId.Trim()),
                cancellationToken),
            MapDetail, cancellationToken);
    }

    public Task<ChatResult<PagedConversationsResult>> GetConversationsAsync(
        int limit = 20,
        DateTimeOffset? beforeUpdatedAt = null,
        string? beforeId = null,
        CancellationToken cancellationToken = default)
    {
        if (!IsValidPageSize(limit))
        {
            return Task.FromResult(ChatResult<PagedConversationsResult>.Failure($"Page size must be between 1 and {MaxPageSize}.", isValidationError: true));
        }

        if (beforeUpdatedAt.HasValue != !string.IsNullOrWhiteSpace(beforeId))
        {
            return Task.FromResult(ChatResult<PagedConversationsResult>.Failure("Both conversation cursor values are required.", isValidationError: true));
        }

        var query = $"limit={limit.ToString(CultureInfo.InvariantCulture)}";
        if (beforeUpdatedAt is { } timestamp)
        {
            query += $"&beforeUpdatedAt={Uri.EscapeDataString(timestamp.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture))}" +
                $"&beforeId={Uri.EscapeDataString(beforeId!.Trim())}";
        }

        return ExecuteAsync(
            () => apiClient.GetAsync<PagedConversationsResponse>($"api/conversations?{query}", cancellationToken),
            response => new PagedConversationsResult(
                (response.Items ?? []).Select(MapSummary).ToArray(),
                response.HasMore,
                response.NextBeforeUpdatedAt,
                response.NextBeforeId),
            cancellationToken);
    }

    public Task<ChatResult<ConversationDetailModel>> GetConversationDetailAsync(
        string conversationId,
        CancellationToken cancellationToken = default) =>
        string.IsNullOrWhiteSpace(conversationId)
            ? Task.FromResult(ChatResult<ConversationDetailModel>.Failure("Conversation information is missing.", isValidationError: true))
            : ExecuteAsync(
                () => apiClient.GetAsync<ConversationResponse>($"api/conversations/{Uri.EscapeDataString(conversationId.Trim())}", cancellationToken),
                MapDetail, cancellationToken);

    public Task<ChatResult<bool>> DeleteConversationAsync(string conversationId, CancellationToken cancellationToken = default) =>
        ExecuteAsync(
            async () =>
            {
                await deleteApiClient.DeleteAsync($"api/conversations/{Uri.EscapeDataString(conversationId)}", cancellationToken);
                return true;
            },
            deleted => deleted,
            cancellationToken);

    public Task<ChatResult<int>> GetUnreadCountAsync(CancellationToken cancellationToken = default) =>
        ExecuteAsync(
            () => apiClient.GetAsync<UnreadCountResponse>("api/conversations/unread-count", cancellationToken),
            response => Math.Max(0, response.Count),
            cancellationToken);

    public Task<ChatResult<ConversationDetailModel>> MarkAsReadAsync(
        string conversationId,
        long lastReadSequence,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(conversationId) || lastReadSequence < 0)
        {
            return Task.FromResult(ChatResult<ConversationDetailModel>.Failure("The read position is invalid.", isValidationError: true));
        }

        return ExecuteAsync(
            () => patchApiClient.PatchAsync<MarkAsReadRequest, ConversationResponse>(
                $"api/conversations/{Uri.EscapeDataString(conversationId.Trim())}/read",
                new MarkAsReadRequest(lastReadSequence),
                cancellationToken),
            MapDetail, cancellationToken);
    }

    private static bool IsValidPageSize(int limit) => limit is >= 1 and <= MaxPageSize;

    internal static async Task<ChatResult<TModel>> ExecuteAsync<TResponse, TModel>(
        Func<Task<TResponse?>> operation,
        Func<TResponse, TModel> map,
        CancellationToken cancellationToken)
    {
        try
        {
            var response = await operation();
            return response is null
                ? ChatResult<TModel>.Failure("The server returned an empty response.")
                : ChatResult<TModel>.Success(map(response));
        }
        catch (HttpRequestException ex) when (ex.StatusCode is { } status)
        {
            return ChatFailure<TModel>(status);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return ChatResult<TModel>.Failure("The chat request timed out. Please try again.");
        }
        catch (Exception exception) when (exception is HttpRequestException or WebException)
        {
            return ChatResult<TModel>.Failure("Unable to reach the chat service. Please try again.");
        }
    }

    private static ChatResult<T> ChatFailure<T>(HttpStatusCode status) => status switch
    {
        HttpStatusCode.BadRequest => ChatResult<T>.Failure("The chat request is invalid.", isValidationError: true),
        HttpStatusCode.Unauthorized => ChatResult<T>.Failure("Please sign in to use messages.", isUnauthorized: true),
        HttpStatusCode.Forbidden => ChatResult<T>.Failure("You do not have permission to access this conversation.", isForbidden: true),
        HttpStatusCode.NotFound => ChatResult<T>.Failure("This conversation is no longer available.", isNotFound: true),
        HttpStatusCode.Conflict => ChatResult<T>.Failure("This conversation changed. Refresh and try again.", isConflict: true),
        HttpStatusCode.TooManyRequests => ChatResult<T>.Failure("Too many chat requests. Please wait a moment and try again.", isRateLimited: true),
        _ => ChatResult<T>.Failure($"The chat request failed ({(int)status}). Please try again.")
    };

    private static ConversationDetailModel MapDetail(ConversationResponse response) => new(
        response.Id, response.RoomId, response.TenantId, response.LandlordId,
        response.LastMessageId, response.LastMessageContent, response.LastMessageAt,
        response.LastSequence, response.TenantLastReadSequence, response.LandlordLastReadSequence,
        response.CreatedAt, response.UpdatedAt);

    private static ConversationSummaryModel MapSummary(ConversationSummaryResponse response) => new(
        response.Id, response.RoomId, response.TenantId, response.LandlordId,
        response.LastMessageContent, response.LastMessageAt, response.LastSequence,
        Math.Max(0, response.UnreadCount), response.UpdatedAt);

    private sealed record CreateConversationRequest([property: JsonPropertyName("roomId")] string RoomId);
    private sealed record MarkAsReadRequest([property: JsonPropertyName("lastReadSequence")] long LastReadSequence);
    private sealed record UnreadCountResponse([property: JsonPropertyName("count")] int Count);
    private sealed record ConversationResponse(
        [property: JsonPropertyName("id")] string Id,
        [property: JsonPropertyName("roomId")] string RoomId,
        [property: JsonPropertyName("tenantId")] Guid TenantId,
        [property: JsonPropertyName("landlordId")] Guid LandlordId,
        [property: JsonPropertyName("lastMessageId")] string? LastMessageId,
        [property: JsonPropertyName("lastMessageContent")] string? LastMessageContent,
        [property: JsonPropertyName("lastMessageAt")] DateTimeOffset? LastMessageAt,
        [property: JsonPropertyName("lastSequence")] long LastSequence,
        [property: JsonPropertyName("tenantLastReadSequence")] long TenantLastReadSequence,
        [property: JsonPropertyName("landlordLastReadSequence")] long LandlordLastReadSequence,
        [property: JsonPropertyName("createdAt")] DateTimeOffset CreatedAt,
        [property: JsonPropertyName("updatedAt")] DateTimeOffset UpdatedAt);
    private sealed record ConversationSummaryResponse(
        [property: JsonPropertyName("id")] string Id,
        [property: JsonPropertyName("roomId")] string RoomId,
        [property: JsonPropertyName("tenantId")] Guid TenantId,
        [property: JsonPropertyName("landlordId")] Guid LandlordId,
        [property: JsonPropertyName("lastMessageContent")] string? LastMessageContent,
        [property: JsonPropertyName("lastMessageAt")] DateTimeOffset? LastMessageAt,
        [property: JsonPropertyName("lastSequence")] long LastSequence,
        [property: JsonPropertyName("unreadCount")] int UnreadCount,
        [property: JsonPropertyName("updatedAt")] DateTimeOffset UpdatedAt);
    private sealed record PagedConversationsResponse(
        [property: JsonPropertyName("items")] IReadOnlyList<ConversationSummaryResponse>? Items,
        [property: JsonPropertyName("hasMore")] bool HasMore,
        [property: JsonPropertyName("nextBeforeUpdatedAt")] DateTimeOffset? NextBeforeUpdatedAt,
        [property: JsonPropertyName("nextBeforeId")] string? NextBeforeId);
}
