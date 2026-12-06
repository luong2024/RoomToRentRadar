namespace RoomToRentRadar.Adapters.Outbound.Notifications;

public sealed class PushNotificationsOptions
{
    public const string SectionName = "PushNotifications";

    /// <summary>
    /// Provider mode: "Fallback" (default when service key is not configured) or "Fcm".
    /// </summary>
    public string Provider { get; set; } = "Fallback";

    /// <summary>
    /// Enables or disables the background listing-alert polling worker.
    /// </summary>
    public bool BackgroundWorkerEnabled { get; set; } = true;

    /// <summary>
    /// Polling interval in minutes for checking newly published/verified listings (US07 AC2 <= 15 minutes).
    /// </summary>
    public int PollIntervalMinutes { get; set; } = 5;

    /// <summary>
    /// Lookback window in minutes used on each polling cycle to tolerate clock skew and restarts.
    /// </summary>
    public int LookbackMinutes { get; set; } = 15;

    /// <summary>
    /// Firebase Cloud Messaging project ID (required when Provider == "Fcm").
    /// </summary>
    public string FcmProjectId { get; set; } = string.Empty;

    /// <summary>
    /// OAuth2 Bearer access token or server credential for FCM HTTP v1 (injected via secret config).
    /// </summary>
    public string FcmAccessToken { get; set; } = string.Empty;

    /// <summary>
    /// Optional override for FCM API base URL (defaults to https://fcm.googleapis.com/).
    /// </summary>
    public string FcmBaseUrl { get; set; } = "https://fcm.googleapis.com/";

    /// <summary>
    /// HTTP timeout in seconds for outbound push requests.
    /// </summary>
    public int TimeoutSeconds { get; set; } = 10;
}
