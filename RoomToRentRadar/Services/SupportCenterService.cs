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
/// Dịch vụ FAQ &amp; Trung tâm hỗ trợ (US15 / T15.3); tự fallback sang MockSupportCenterService nếu Backend chưa bật.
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

    public async Task<IReadOnlyList<SupportFaqItemContract>> GetFaqAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            return await _apiService.GetFaqAsync(cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested
                                 && ex is HttpRequestException or TaskCanceledException or ApiException)
        {
            _logger.LogWarning(ex, "Backend Support FAQ chưa sẵn sàng, chuyển sang MockSupportCenterService.");
            return await _mockService.GetFaqAsync(cancellationToken);
        }
    }
}
