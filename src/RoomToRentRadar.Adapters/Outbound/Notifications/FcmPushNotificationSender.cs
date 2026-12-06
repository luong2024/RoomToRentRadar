using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Adapters.Outbound.Notifications;

/// <summary>
/// Outbound adapter that delivers push notifications via Firebase Cloud Messaging (FCM) HTTP v1 API.
/// Falls back to a structured Failure result (never throws NotSupportedException) if credentials or network fail.
/// </summary>
public sealed class FcmPushNotificationSender : IPushNotificationSender
{
    public const string HttpClientName = "FcmPushClient";

    private readonly HttpClient _httpClient;
    private readonly PushNotificationsOptions _options;
    private readonly ILogger<FcmPushNotificationSender> _logger;

    public FcmPushNotificationSender(
        HttpClient httpClient,
        IOptions<PushNotificationsOptions> options,
        ILogger<FcmPushNotificationSender> logger)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task<PushDeliveryResult> SendAsync(
        PushDeviceRegistration device,
        PushNotificationMessage message,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(message);

        if (string.IsNullOrWhiteSpace(_options.FcmProjectId) || string.IsNullOrWhiteSpace(_options.FcmAccessToken))
        {
            return PushDeliveryResult.Failed("FCM credentials are not configured.");
        }

        var endpoint = $"v1/projects/{Uri.EscapeDataString(_options.FcmProjectId.Trim())}/messages:send";
        var payload = new
        {
            message = new
            {
                token = device.Token,
                notification = new
                {
                    title = message.Title,
                    body = message.Body
                },
                data = message.Data
            }
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = JsonContent.Create(payload)
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.FcmAccessToken.Trim());

        try
        {
            using var response = await _httpClient.SendAsync(request, cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);

            if (response.IsSuccessStatusCode)
            {
                var providerMessageId = TryExtractName(body);
                return PushDeliveryResult.Delivered(providerMessageId);
            }

            var isInvalidToken = response.StatusCode == HttpStatusCode.NotFound
                || body.Contains("UNREGISTERED", StringComparison.OrdinalIgnoreCase)
                || body.Contains("INVALID_ARGUMENT", StringComparison.OrdinalIgnoreCase);

            _logger.LogWarning(
                "FCM push delivery failed with status {StatusCode} for device {DeviceId}. InvalidToken={IsInvalidToken}.",
                (int)response.StatusCode,
                device.Id,
                isInvalidToken);

            return PushDeliveryResult.Failed($"FCM HTTP {(int)response.StatusCode}", isInvalidToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            _logger.LogWarning(ex, "FCM push request failed for device {DeviceId}.", device.Id);
            return PushDeliveryResult.Failed($"FCM transport error: {ex.Message}");
        }
    }

    private static string? TryExtractName(string responseBody)
    {
        if (string.IsNullOrWhiteSpace(responseBody))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(responseBody);
            if (doc.RootElement.TryGetProperty("name", out var nameProp))
            {
                return nameProp.GetString();
            }
        }
        catch (JsonException)
        {
            // Ignore malformed response body; delivery still succeeded.
        }

        return null;
    }
}
