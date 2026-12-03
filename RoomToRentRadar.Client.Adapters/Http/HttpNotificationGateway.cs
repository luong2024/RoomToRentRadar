using System.Net.Http.Json;
using Microsoft.Extensions.Logging;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Ports.Contracts.Requests.Notifications;
using RoomToRentRadar.Ports.Contracts.Responses.Notifications;

namespace RoomToRentRadar.Client.Adapters.Http;

/// <summary>HTTP client gateway for <c>/api/me/devices</c> and <c>/api/me/notifications</c> (T07.2, UC-08, UC-09, BR-ALR-06).</summary>
public sealed class HttpNotificationGateway : INotificationGateway
{
    private readonly HttpClient _httpClient;
    private readonly ILogger<HttpNotificationGateway>? _logger;

    public HttpNotificationGateway(HttpClient httpClient, ILogger<HttpNotificationGateway>? logger = null)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _logger = logger;
    }

    public async Task RegisterDeviceAsync(Guid installationId, RegisterDeviceRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var url = $"/api/me/devices/{Uri.EscapeDataString(installationId.ToString("D"))}";
        using var response = await _httpClient.PutAsJsonAsync(url, request, ApiResponseReader.JsonOptions, ct);
        await ApiResponseReader.EnsureSuccessAsync(response, _logger, ct);
    }

    public async Task UnregisterDeviceAsync(Guid installationId, CancellationToken ct = default)
    {
        var url = $"/api/me/devices/{Uri.EscapeDataString(installationId.ToString("D"))}";
        using var response = await _httpClient.DeleteAsync(url, ct);
        await ApiResponseReader.EnsureSuccessAsync(response, _logger, ct);
    }

    public async Task<PagedNotifications> ListMyNotificationsAsync(int pageNumber = 1, int pageSize = 20, CancellationToken ct = default)
    {
        var url = $"/api/me/notifications?pageNumber={pageNumber}&pageSize={pageSize}";
        using var response = await _httpClient.GetAsync(url, ct);
        return await ApiResponseReader.ReadAsync<PagedNotifications>(response, _logger, ct);
    }

    public async Task MarkNotificationsReadAsync(MarkNotificationsReadRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var response = await _httpClient.PostAsJsonAsync(
            "/api/me/notifications/read",
            request,
            ApiResponseReader.JsonOptions,
            ct);
        await ApiResponseReader.EnsureSuccessAsync(response, _logger, ct);
    }
}
