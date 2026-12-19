using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Refit;
using RoomToRentRadar.Models.Contracts;

namespace RoomToRentRadar.Services;

/// <summary>
/// Gọi Backend Support AI Chatbot (T15.1) &amp; Feedback/FAQ (T15.2); tự fallback offline khi API chưa bật.
/// </summary>
public sealed class SupportCenterService : ISupportCenterService
{
    private readonly ISupportCenterApiService _apiService;
    private readonly MockSupportCenterService _mockService;
    private readonly ILogger<SupportCenterService> _logger;

    public SupportCenterService(
        ISupportCenterApiService apiService,
        MockSupportCenterService mockService,
        ILogger<SupportCenterService> logger)
    {
        _apiService = apiService;
        _mockService = mockService;
        _logger = logger;
    }

    public static SupportChatRequestContract BuildBoundedChatRequest(
        string message,
        IReadOnlyList<SupportChatTurnContract>? history,
        string campusId = "ictu-main")
        => SupportChatLimitsContract.BuildBoundedRequest(message, history, campusId);

    public async Task<SupportChatResponseContract> AskChatAsync(
        string message,
        IReadOnlyList<SupportChatTurnContract>? history = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var request = BuildBoundedChatRequest(message, history);
            return await _apiService.AskChatAsync(request, cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested
                                 && ex is HttpRequestException or TaskCanceledException or ApiException)
        {
            _logger.LogWarning(ex, "API T15.1 chưa khả dụng. Chuyển sang MockSupportCenterService.");
            return await _mockService.AskChatAsync(message, history, cancellationToken);
        }
    }

    public async Task<SupportFeedbackResponseContract> SubmitFeedbackAsync(
        string email,
        string content,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await _apiService.SubmitFeedbackAsync(
                new SupportFeedbackRequestContract
                {
                    Email = email,
                    Content = content
                },
                cancellationToken);
        }
        catch (ApiException apiEx) when (!cancellationToken.IsCancellationRequested)
        {
            if (apiEx.StatusCode == HttpStatusCode.BadRequest)
            {
                var message = ExtractProblemMessage(
                    apiEx.Content,
                    "Email hoặc nội dung góp ý không hợp lệ. Vui lòng kiểm tra lại.");
                throw new SupportFeedbackSubmissionException((int)apiEx.StatusCode, message, apiEx);
            }

            if (apiEx.StatusCode == HttpStatusCode.TooManyRequests)
            {
                var message = ExtractProblemMessage(
                    apiEx.Content,
                    "Bạn gửi quá nhiều góp ý, vui lòng thử lại sau ít phút.",
                    preferDetail: true);
                throw new SupportFeedbackSubmissionException((int)apiEx.StatusCode, message, apiEx);
            }

            if (apiEx.StatusCode == HttpStatusCode.NotFound
                || apiEx.StatusCode >= HttpStatusCode.InternalServerError)
            {
                _logger.LogWarning(
                    apiEx,
                    "API T15.2 chưa khả dụng ({StatusCode}). Chuyển sang MockSupportCenterService.",
                    apiEx.StatusCode);
                return await _mockService.SubmitFeedbackAsync(email, content, cancellationToken);
            }

            throw new SupportFeedbackSubmissionException(
                (int)apiEx.StatusCode,
                "Không thể gửi góp ý lúc này. Vui lòng thử lại sau.",
                apiEx);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested
                                 && ex is HttpRequestException or TaskCanceledException)
        {
            _logger.LogWarning(ex, "API T15.2 chưa khả dụng. Chuyển sang MockSupportCenterService.");
            return await _mockService.SubmitFeedbackAsync(email, content, cancellationToken);
        }
    }

    public async Task<IReadOnlyList<SupportFaqItemContract>> GetFaqAsync(
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await _apiService.GetFaqAsync(cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested
                                 && ex is HttpRequestException or TaskCanceledException or ApiException)
        {
            _logger.LogWarning(ex, "API T15.2 FAQ chưa khả dụng. Chuyển sang MockSupportCenterService.");
            return await _mockService.GetFaqAsync(cancellationToken);
        }
    }

    public async Task<SupportContactInfoContract> GetContactsAsync(
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await _apiService.GetContactsAsync(cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested
                                 && ex is HttpRequestException or TaskCanceledException or ApiException)
        {
            _logger.LogWarning(ex, "API T15.2 Contacts chưa khả dụng. Chuyển sang MockSupportCenterService.");
            return await _mockService.GetContactsAsync(cancellationToken);
        }
    }

    private static string ExtractProblemMessage(string? json, string fallback, bool preferDetail = false)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return fallback;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            if (!preferDetail
                && root.TryGetProperty("errors", out var errors)
                && errors.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in errors.EnumerateObject())
                {
                    if (prop.Value.ValueKind != JsonValueKind.Array) continue;
                    foreach (var item in prop.Value.EnumerateArray())
                    {
                        var text = item.ValueKind == JsonValueKind.String ? item.GetString() : null;
                        if (!string.IsNullOrWhiteSpace(text)) return text!;
                    }
                }
            }

            if (root.TryGetProperty("detail", out var detail) && detail.ValueKind == JsonValueKind.String)
            {
                var detailText = detail.GetString();
                if (!string.IsNullOrWhiteSpace(detailText)) return detailText!;
            }

            if (root.TryGetProperty("title", out var title) && title.ValueKind == JsonValueKind.String)
            {
                var titleText = title.GetString();
                if (!string.IsNullOrWhiteSpace(titleText)) return titleText!;
            }
        }
        catch (JsonException)
        {
        }

        return fallback;
    }
}
