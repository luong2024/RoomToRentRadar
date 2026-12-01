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

    /// <summary>
    /// Immutable list of alert record IDs whose quota was committed on <see cref="LastAlertBusinessDate"/>.
    /// Bounded by <see cref="MaxDailyLimit"/> (at most 3 items) to provide per-record idempotency across retries.
    /// </summary>
    public IReadOnlyList<string> ConsumedAlertRecordIdsOnDate { get; }

    private AlertRule(
        SavedSearchAlertStatus status,
        int dailyLimit,
        DateOnly? lastAlertBusinessDate,
        int alertsSentOnDate,
        DateTimeOffset? lastAlertSentAtUtc,
        DateTimeOffset? pausedAtUtc,
        IReadOnlyList<string> consumedAlertRecordIdsOnDate)
    {
        Status = status;
        DailyLimit = dailyLimit;
        LastAlertBusinessDate = lastAlertBusinessDate;
        AlertsSentOnDate = alertsSentOnDate;
        LastAlertSentAtUtc = lastAlertSentAtUtc;
        PausedAtUtc = pausedAtUtc;
        ConsumedAlertRecordIdsOnDate = consumedAlertRecordIdsOnDate;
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
            consumedAlertRecordIdsOnDate: Array.AsReadOnly(Array.Empty<string>()));
    }

    public static AlertRule Rehydrate(
        SavedSearchAlertStatus status,
        int dailyLimit,
        DateOnly? lastAlertBusinessDate,
        int alertsSentOnDate,
        DateTimeOffset? lastAlertSentAtUtc,
        DateTimeOffset? pausedAtUtc,
        IEnumerable<string>? consumedAlertRecordIdsOnDate = null)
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

        var normalizedIds = NormalizeConsumedIds(consumedAlertRecordIdsOnDate);

        return new AlertRule(
            status,
            dailyLimit,
            lastAlertBusinessDate,
            alertsSentOnDate,
            lastAlertSentAtUtc,
            pausedAtUtc,
            normalizedIds);
    }

    public bool HasConsumedAlertRecord(string alertRecordId)
    {
        if (string.IsNullOrWhiteSpace(alertRecordId))
        {
            return false;
        }

        return ConsumedAlertRecordIdsOnDate.Contains(alertRecordId, StringComparer.Ordinal);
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
            ConsumedAlertRecordIdsOnDate);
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
            ConsumedAlertRecordIdsOnDate);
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
            ConsumedAlertRecordIdsOnDate);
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
            ConsumedAlertRecordIdsOnDate);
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
            ConsumedAlertRecordIdsOnDate);
    }

    public AlertRule RecordAlertSent(DateTimeOffset sentAtUtc, string? alertRecordId = null)
    {
        if (Status != SavedSearchAlertStatus.Active)
        {
            throw new InvalidSavedSearchException("Cannot record an alert when alert status is not Active.");
        }

        var businessDate = BusinessTime.ToBusinessDate(sentAtUtc);
        var isSameBusinessDate = LastAlertBusinessDate == businessDate;

        // Per-record idempotency: if this exact alertRecordId was already recorded, do not double-charge quota.
        if (!string.IsNullOrWhiteSpace(alertRecordId) && HasConsumedAlertRecord(alertRecordId))
        {
            return this;
        }

        var currentCount = isSameBusinessDate ? AlertsSentOnDate : 0;
        if (currentCount >= DailyLimit)
        {
            throw new AlertDailyLimitExceededException(DailyLimit);
        }

        var nextIds = isSameBusinessDate
            ? ConsumedAlertRecordIdsOnDate.ToList()
            : [];

        if (!string.IsNullOrWhiteSpace(alertRecordId))
        {
            nextIds.Add(alertRecordId);
        }

        return new AlertRule(
            Status,
            DailyLimit,
            businessDate,
            currentCount + 1,
            sentAtUtc,
            PausedAtUtc,
            nextIds.AsReadOnly());
    }

    private static IReadOnlyList<string> NormalizeConsumedIds(IEnumerable<string>? ids)
    {
        if (ids is null)
        {
            return Array.AsReadOnly(Array.Empty<string>());
        }

        var list = ids
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        return list.AsReadOnly();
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
            && ConsumedAlertRecordIdsOnDate.SequenceEqual(other.ConsumedAlertRecordIdsOnDate, StringComparer.Ordinal);
    }

    public override bool Equals(object? obj) => Equals(obj as AlertRule);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Status);
        hash.Add(DailyLimit);
        hash.Add(LastAlertBusinessDate);
        hash.Add(AlertsSentOnDate);
        hash.Add(LastAlertSentAtUtc);
        hash.Add(PausedAtUtc);
        foreach (var id in ConsumedAlertRecordIdsOnDate)
        {
            hash.Add(id, StringComparer.Ordinal);
        }
        return hash.ToHashCode();
    }
}
