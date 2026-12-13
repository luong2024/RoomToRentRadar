using System;
using System.Collections.Generic;
using System.Net.Http;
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

    public async Task<SupportChatResponseContract> AskChatAsync(
        string question,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await _apiService.AskChatAsync(
                new SupportChatRequestContract { Question = question, CampusId = "ictu-main" },
                cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested
                                 && ex is HttpRequestException or TaskCanceledException or ApiException)
        {
            _logger.LogWarning(ex, "API T15.1 chưa khả dụng. Chuyển sang MockSupportCenterService.");
            return await _mockService.AskChatAsync(question, cancellationToken);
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
                    Content = content,
                    Recipient = "roomtorentradar.g3@gmail.com"
                },
                cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested
                                 && ex is HttpRequestException or TaskCanceledException or ApiException)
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
}
