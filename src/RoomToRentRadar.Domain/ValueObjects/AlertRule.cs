namespace RoomToRentRadar.Domain.ValueObjects;

using RoomToRentRadar.Domain.Common;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

/// <summary>
/// Encapsulates alert configuration and daily rate-limiting state for a saved search (US07 AC1, AC3, AC4).
/// Daily quotas are evaluated in Vietnam business time (Asia/Ho_Chi_Minh, UTC+7).
/// </summary>
public sealed class AlertRule : IEquatable<AlertRule>
{
    public const int MinDailyLimit = 1;
    public const int MaxDailyLimit = 3;
    public const int DefaultDailyLimit = MaxDailyLimit;

    public SavedSearchAlertStatus Status { get; }
    public int DailyLimit { get; }
    public DateOnly? LastAlertBusinessDate { get; }
    public int AlertsSentOnDate { get; }
    public DateTimeOffset? LastAlertSentAtUtc { get; }
    public DateTimeOffset? PausedAtUtc { get; }
    public string? LastConsumedAlertRecordId { get; }

    private AlertRule(
        SavedSearchAlertStatus status,
        int dailyLimit,
        DateOnly? lastAlertBusinessDate,
        int alertsSentOnDate,
        DateTimeOffset? lastAlertSentAtUtc,
        DateTimeOffset? pausedAtUtc,
        string? lastConsumedAlertRecordId)
    {
        Status = status;
        DailyLimit = dailyLimit;
        LastAlertBusinessDate = lastAlertBusinessDate;
        AlertsSentOnDate = alertsSentOnDate;
        LastAlertSentAtUtc = lastAlertSentAtUtc;
        PausedAtUtc = pausedAtUtc;
        LastConsumedAlertRecordId = lastConsumedAlertRecordId;
    }

    public static AlertRule Create(
        bool isEnabled = true,
        int dailyLimit = DefaultDailyLimit)
    {
        ValidateDailyLimit(dailyLimit);

        return new AlertRule(
            status: isEnabled ? SavedSearchAlertStatus.Active : SavedSearchAlertStatus.Disabled,
            dailyLimit: dailyLimit,
            lastAlertBusinessDate: null,
            alertsSentOnDate: 0,
            lastAlertSentAtUtc: null,
            pausedAtUtc: null,
            lastConsumedAlertRecordId: null);
    }

    public static AlertRule Rehydrate(
        SavedSearchAlertStatus status,
        int dailyLimit,
        DateOnly? lastAlertBusinessDate,
        int alertsSentOnDate,
        DateTimeOffset? lastAlertSentAtUtc,
        DateTimeOffset? pausedAtUtc,
        string? lastConsumedAlertRecordId = null)
    {
        ValidateStatus(status);
        ValidateDailyLimit(dailyLimit);

        if (alertsSentOnDate < 0)
        {
            throw new InvalidSavedSearchException("AlertsSentOnDate cannot be negative.");
        }

        if (alertsSentOnDate > 0 && !lastAlertBusinessDate.HasValue)
        {
            throw new InvalidSavedSearchException("LastAlertBusinessDate is required when AlertsSentOnDate is greater than zero.");
        }

        return new AlertRule(
            status,
            dailyLimit,
            lastAlertBusinessDate,
            alertsSentOnDate,
            lastAlertSentAtUtc,
            pausedAtUtc,
            lastConsumedAlertRecordId);
    }

    public int GetAlertsSentToday(DateTimeOffset nowUtc)
    {
        var today = BusinessTime.ToBusinessDate(nowUtc);
        return LastAlertBusinessDate == today ? AlertsSentOnDate : 0;
    }

    public int GetRemainingAlertsToday(DateTimeOffset nowUtc)
    {
        var sentToday = GetAlertsSentToday(nowUtc);
        return Math.Max(0, DailyLimit - sentToday);
    }

    public bool CanSendAlert(DateTimeOffset nowUtc)
    {
        return Status == SavedSearchAlertStatus.Active && GetAlertsSentToday(nowUtc) < DailyLimit;
    }

    public AlertRule Enable(int? dailyLimit = null)
    {
        var effectiveLimit = dailyLimit ?? DailyLimit;
        ValidateDailyLimit(effectiveLimit);

        return new AlertRule(
            SavedSearchAlertStatus.Active,
            effectiveLimit,
            LastAlertBusinessDate,
            AlertsSentOnDate,
            LastAlertSentAtUtc,
            pausedAtUtc: null,
            LastConsumedAlertRecordId);
    }

    public AlertRule Pause(DateTimeOffset pausedAtUtc)
    {
        if (Status == SavedSearchAlertStatus.Disabled)
        {
            throw new InvalidSavedSearchException("Cannot pause alerts that are currently disabled.");
        }

        return new AlertRule(
            SavedSearchAlertStatus.Paused,
            DailyLimit,
            LastAlertBusinessDate,
            AlertsSentOnDate,
            LastAlertSentAtUtc,
            pausedAtUtc: pausedAtUtc,
            LastConsumedAlertRecordId);
    }

    public AlertRule Resume()
    {
        if (Status != SavedSearchAlertStatus.Paused && Status != SavedSearchAlertStatus.Active)
        {
            throw new InvalidSavedSearchException("Only paused or active alerts can be resumed. Enable alerts instead.");
        }

        return new AlertRule(
            SavedSearchAlertStatus.Active,
            DailyLimit,
            LastAlertBusinessDate,
            AlertsSentOnDate,
            LastAlertSentAtUtc,
            pausedAtUtc: null,
            LastConsumedAlertRecordId);
    }

    public AlertRule Disable()
    {
        return new AlertRule(
            SavedSearchAlertStatus.Disabled,
            DailyLimit,
            LastAlertBusinessDate,
            AlertsSentOnDate,
            LastAlertSentAtUtc,
            pausedAtUtc: null,
            LastConsumedAlertRecordId);
    }

    public AlertRule WithDailyLimit(int dailyLimit)
    {
        ValidateDailyLimit(dailyLimit);

        return new AlertRule(
            Status,
            dailyLimit,
            LastAlertBusinessDate,
            AlertsSentOnDate,
            LastAlertSentAtUtc,
            PausedAtUtc,
            LastConsumedAlertRecordId);
    }

    public AlertRule RecordAlertSent(DateTimeOffset sentAtUtc, string? alertRecordId = null)
    {
        if (Status != SavedSearchAlertStatus.Active)
        {
            throw new InvalidSavedSearchException("Cannot record an alert when alert status is not Active.");
        }

        var businessDate = BusinessTime.ToBusinessDate(sentAtUtc);
        var currentCount = LastAlertBusinessDate == businessDate ? AlertsSentOnDate : 0;

        if (currentCount >= DailyLimit)
        {
            throw new AlertDailyLimitExceededException(DailyLimit);
        }

        return new AlertRule(
            Status,
            DailyLimit,
            businessDate,
            currentCount + 1,
            sentAtUtc,
            PausedAtUtc,
            alertRecordId ?? LastConsumedAlertRecordId);
    }

    private static void ValidateDailyLimit(int dailyLimit)
    {
        if (dailyLimit < MinDailyLimit || dailyLimit > MaxDailyLimit)
        {
            throw new InvalidSavedSearchException($"DailyLimit must be between {MinDailyLimit} and {MaxDailyLimit} alerts per day.");
        }
    }

    private static void ValidateStatus(SavedSearchAlertStatus status)
    {
        if (!Enum.IsDefined(status))
        {
            throw new InvalidSavedSearchException($"Alert status '{status}' is not valid.");
        }
    }

    public bool Equals(AlertRule? other)
    {
        if (ReferenceEquals(this, other)) return true;
        if (other is null) return false;

        return Status == other.Status
            && DailyLimit == other.DailyLimit
            && LastAlertBusinessDate == other.LastAlertBusinessDate
            && AlertsSentOnDate == other.AlertsSentOnDate
            && LastAlertSentAtUtc == other.LastAlertSentAtUtc
            && PausedAtUtc == other.PausedAtUtc
            && string.Equals(LastConsumedAlertRecordId, other.LastConsumedAlertRecordId, StringComparison.Ordinal);
    }

    public override bool Equals(object? obj) => Equals(obj as AlertRule);

    public override int GetHashCode() =>
        HashCode.Combine(Status, DailyLimit, LastAlertBusinessDate, AlertsSentOnDate, LastAlertSentAtUtc, PausedAtUtc, LastConsumedAlertRecordId);
}
