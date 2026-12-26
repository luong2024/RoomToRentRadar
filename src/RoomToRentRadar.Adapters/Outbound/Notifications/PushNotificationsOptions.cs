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
    /// Lookback window in minutes used on each polling cycle when no durable checkpoint exists yet.
    /// </summary>
    public int LookbackMinutes { get; set; } = 15;

    /// <summary>
    /// Maximum age in hours that the durable scan checkpoint can lag behind nowUtc (prevents unbounded scans).
    /// </summary>
    public int MaxCheckpointLagHours { get; set; } = 24;

    /// <summary>
    /// Firebase Cloud Messaging project ID (auto-detected from Service Account JSON if omitted).
    /// </summary>
    public string FcmProjectId { get; set; } = string.Empty;

    /// <summary>
    /// Path to a Firebase Service Account JSON file used to mint and auto-refresh OAuth2 Bearer tokens for FCM HTTP v1.
    /// Keep the file out of source control (gitignored).
    /// </summary>
    public string FcmServiceAccountJsonPath { get; set; } = string.Empty;

    /// <summary>
    /// Optional static OAuth2 Bearer access token for FCM HTTP v1 (used when Service Account JSON is not configured).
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
