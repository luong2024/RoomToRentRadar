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
/// Parses structured FCM error responses so only verified registration-token errors mark IsInvalidToken = true.
/// </summary>
public sealed class FcmPushNotificationSender : IPushNotificationSender
{
    public const string HttpClientName = "FcmPushClient";

    private readonly HttpClient _httpClient;
    private readonly PushNotificationsOptions _options;
    private readonly IFcmAccessTokenProvider? _tokenProvider;
    private readonly ILogger<FcmPushNotificationSender> _logger;

    public FcmPushNotificationSender(
        HttpClient httpClient,
        IOptions<PushNotificationsOptions> options,
        ILogger<FcmPushNotificationSender> logger,
        IFcmAccessTokenProvider? tokenProvider = null)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _tokenProvider = tokenProvider;
    }

    public async Task<PushDeliveryResult> SendAsync(
        PushDeviceRegistration device,
        PushNotificationMessage message,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(message);

        FcmCredentials? credentials;
        try
        {
            credentials = _tokenProvider is not null
                ? await _tokenProvider.GetCredentialsAsync(cancellationToken)
                : (!string.IsNullOrWhiteSpace(_options.FcmProjectId) && !string.IsNullOrWhiteSpace(_options.FcmAccessToken)
                    ? new FcmCredentials(_options.FcmProjectId.Trim(), _options.FcmAccessToken.Trim())
                    : null);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "FCM OAuth2 credential acquisition failed temporarily.");
            return PushDeliveryResult.Failed("FCM OAuth2 credential acquisition failed temporarily.", isTransient: true);
        }

        if (credentials is null)
        {
            return PushDeliveryResult.Failed("FCM credentials are not configured.");
        }

        var endpoint = $"v1/projects/{Uri.EscapeDataString(credentials.ProjectId)}/messages:send";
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
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credentials.AccessToken);

        try
        {
            using var response = await _httpClient.SendAsync(request, cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);

            if (response.IsSuccessStatusCode)
            {
                var providerMessageId = TryExtractName(body);
                return PushDeliveryResult.Delivered(providerMessageId);
            }

            var isInvalidToken = IsRegistrationTokenError(body);
            var statusCode = (int)response.StatusCode;
            var isTransient = !isInvalidToken && (statusCode == 429 || statusCode >= 500 || statusCode == 408);

            _logger.LogWarning(
                "FCM push delivery failed with status {StatusCode} for device {DeviceId}. InvalidToken={IsInvalidToken}, Transient={IsTransient}.",
                statusCode,
                device.Id,
                isInvalidToken,
                isTransient);

            return PushDeliveryResult.Failed($"FCM HTTP {statusCode}", isInvalidToken, isTransient);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            _logger.LogWarning(ex, "FCM push request failed for device {DeviceId}.", device.Id);
            return PushDeliveryResult.Failed($"FCM transport error: {ex.Message}", isInvalidToken: false, isTransient: true);
        }
    }

    /// <summary>
    /// Parses Google FCM HTTP v1 structured error JSON and returns true ONLY when the error
    /// specifically indicates an invalid or unregistered registration token (never for wrong project,
    /// wrong endpoint 404, auth failure, or non-token payload errors).
    /// </summary>
    internal static bool IsRegistrationTokenError(string responseBody)
    {
        if (string.IsNullOrWhiteSpace(responseBody))
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(responseBody);
            if (!doc.RootElement.TryGetProperty("error", out var errorObj) ||
                errorObj.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            if (errorObj.TryGetProperty("details", out var details) && details.ValueKind == JsonValueKind.Array)
            {
                foreach (var detail in details.EnumerateArray())
                {
                    if (detail.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    // 1. Official FCM v1 FcmError detail: errorCode == "UNREGISTERED"
                    if (detail.TryGetProperty("@type", out var typeProp) &&
                        typeProp.GetString()?.EndsWith("FcmError", StringComparison.OrdinalIgnoreCase) == true &&
                        detail.TryGetProperty("errorCode", out var fcmCodeProp) &&
                        string.Equals(fcmCodeProp.GetString(), "UNREGISTERED", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }

                    // 2. Official Google RPC BadRequest detail specifically flagging message.token
                    if (detail.TryGetProperty("fieldViolations", out var violations) &&
                        violations.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var violation in violations.EnumerateArray())
                        {
                            if (violation.ValueKind == JsonValueKind.Object &&
                                violation.TryGetProperty("field", out var fieldProp))
                            {
                                var field = fieldProp.GetString();
                                if (string.Equals(field, "message.token", StringComparison.OrdinalIgnoreCase) ||
                                    string.Equals(field, "token", StringComparison.OrdinalIgnoreCase))
                                {
                                    return true;
                                }
                            }
                        }
                    }
                }
            }

            // 3. Fallback when FCM returns INVALID_ARGUMENT with explicit registration-token message and no fieldViolations
            if (errorObj.TryGetProperty("status", out var statusProp) &&
                string.Equals(statusProp.GetString(), "INVALID_ARGUMENT", StringComparison.OrdinalIgnoreCase) &&
                errorObj.TryGetProperty("message", out var messageProp))
            {
                var msg = messageProp.GetString() ?? string.Empty;
                if (msg.Contains("registration token", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }
        catch (JsonException)
        {
            // Non-JSON (e.g., proxy/gateway HTML 404) must never deactivate a valid device token.
        }

        return false;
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
