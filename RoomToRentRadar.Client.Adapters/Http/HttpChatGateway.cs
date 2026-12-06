using System.Globalization;
using System.Net.Http.Json;
using Microsoft.Extensions.Logging;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Utilities;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Chat;
using RoomToRentRadar.Ports.Contracts.Responses.Chat;

namespace RoomToRentRadar.Client.Adapters.Http;

/// <summary>
/// HTTP client gateway for in-app chat endpoints (<c>Chat</c> tag of <c>docs/api/openapi.yaml</c>, US14, BR-CHT-01..07).
/// Auth tokens and network error normalization are handled by the shared HTTP message pipeline.
/// </summary>
public sealed class HttpChatGateway : IChatGateway
{
    private readonly HttpClient _httpClient;
    private readonly ILogger<HttpChatGateway>? _logger;

    public HttpChatGateway(HttpClient httpClient, ILogger<HttpChatGateway>? logger = null)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _logger = logger;
    }

    public async Task<ConversationDto> StartConversationAsync(string roomId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);
        var url = $"/api/rooms/{Uri.EscapeDataString(roomId.Trim())}/conversations";
        using var response = await _httpClient.PostAsync(url, content: null, ct);
        var conversation = await ApiResponseReader.ReadAsync<ConversationDto>(response, _logger, ct);
        return RewriteConversationUrls(conversation);
    }

    public async Task<PagedResult<ConversationDto>> ListMyConversationsAsync(
        int pageNumber = 1,
        int pageSize = 20,
        CancellationToken ct = default)
    {
        var url = string.Create(
            CultureInfo.InvariantCulture,
            $"/api/me/conversations?pageNumber={pageNumber}&pageSize={pageSize}");
        using var response = await _httpClient.GetAsync(url, ct);
        var page = await ApiResponseReader.ReadAsync<PagedResult<ConversationDto>>(response, _logger, ct);
        return page with
        {
            Items = page.Items.Select(RewriteConversationUrls).ToList()
        };
    }

    public async Task<ConversationDto> GetConversationAsync(string conversationId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(conversationId);
        var url = $"/api/conversations/{Uri.EscapeDataString(conversationId.Trim())}";
        using var response = await _httpClient.GetAsync(url, ct);
        var conversation = await ApiResponseReader.ReadAsync<ConversationDto>(response, _logger, ct);
        return RewriteConversationUrls(conversation);
    }

    public async Task<MessagePage> GetConversationMessagesAsync(
        string conversationId,
        string? before = null,
        int limit = 30,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(conversationId);
        var escapedId = Uri.EscapeDataString(conversationId.Trim());
        var url = string.IsNullOrWhiteSpace(before)
            ? string.Create(CultureInfo.InvariantCulture, $"/api/conversations/{escapedId}/messages?limit={limit}")
            : string.Create(CultureInfo.InvariantCulture, $"/api/conversations/{escapedId}/messages?limit={limit}&before={Uri.EscapeDataString(before.Trim())}");
        using var response = await _httpClient.GetAsync(url, ct);
        return await ApiResponseReader.ReadAsync<MessagePage>(response, _logger, ct);
    }

    public async Task<MessageDto> SendMessageAsync(
        string conversationId,
        SendMessageRequest request,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(conversationId);
        ArgumentNullException.ThrowIfNull(request);

        var url = $"/api/conversations/{Uri.EscapeDataString(conversationId.Trim())}/messages";
        using var response = await _httpClient.PostAsJsonAsync(url, request, ApiResponseReader.JsonOptions, ct);
        return await ApiResponseReader.ReadAsync<MessageDto>(response, _logger, ct);
    }

    public async Task MarkConversationReadAsync(string conversationId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(conversationId);
        var url = $"/api/conversations/{Uri.EscapeDataString(conversationId.Trim())}/read";
        using var response = await _httpClient.PostAsync(url, content: null, ct);
        await ApiResponseReader.EnsureSuccessAsync(response, _logger, ct);
    }

    private ConversationDto RewriteConversationUrls(ConversationDto conversation) =>
        conversation with
        {
            Room = conversation.Room with
            {
                CoverThumbUrl = MediaUrlRewriter.Rewrite(conversation.Room.CoverThumbUrl, _httpClient.BaseAddress)
            }
        };
}
