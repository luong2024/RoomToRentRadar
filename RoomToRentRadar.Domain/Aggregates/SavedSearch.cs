using System.Globalization;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadar.Domain.Aggregates;

/// <summary>
/// Saved search with optional alert subscription (US05 AC4, US07 AC1..4, BR-SRCH-08, BR-ALR-01..06).
/// </summary>
public sealed class SavedSearch
{
    public const int MaxPerUser = 10;
    public const int MaxNameLength = 50;
    public const int MaxDailyPushesPerSearch = 3;
    public const string AlertTimeZoneId = "Asia/Ho_Chi_Minh";

    public string Id { get; private set; }
    public string UserId { get; private set; }
    public string Name { get; private set; }
    public SavedSearchCriteria Criteria { get; private set; }
    public AlertState AlertState { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime UpdatedAtUtc { get; private set; }
    public int Version { get; private set; }

    public string ConcurrencyToken => Version.ToString(CultureInfo.InvariantCulture);

    private SavedSearch(
        string id,
        string userId,
        string name,
        SavedSearchCriteria criteria,
        AlertState alertState,
        DateTime createdAtUtc,
        DateTime updatedAtUtc,
        int version)
    {
        Id = id;
        UserId = userId;
        Name = name;
        Criteria = criteria;
        AlertState = alertState;
        CreatedAtUtc = createdAtUtc;
        UpdatedAtUtc = updatedAtUtc;
        Version = version;
    }

    public static SavedSearch Create(
        string id,
        string userId,
        string name,
        SavedSearchCriteria criteria,
        AlertState alertState,
        DateTime utcNow)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            throw new DomainValidationException("SavedSearch Id is required.", "VALIDATION_FAILED");
        }

        if (string.IsNullOrWhiteSpace(userId))
        {
            throw new DomainValidationException("UserId is required.", "VALIDATION_FAILED");
        }

        ArgumentNullException.ThrowIfNull(criteria);
        var normalizedName = ValidateName(name);
        ValidateAlertState(alertState);
        var now = EnsureUtc(utcNow);

        return new SavedSearch(
            id.Trim(),
            userId.Trim(),
            normalizedName,
            criteria,
            alertState,
            now,
            now,
            version: 1);
    }

    public static SavedSearch Rehydrate(
        string id,
        string userId,
        string name,
        SavedSearchCriteria criteria,
        AlertState alertState,
        DateTime createdAtUtc,
        DateTime updatedAtUtc,
        int version)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            throw new DomainValidationException("SavedSearch Id is required.", "VALIDATION_FAILED");
        }

        if (string.IsNullOrWhiteSpace(userId))
        {
            throw new DomainValidationException("UserId is required.", "VALIDATION_FAILED");
        }

        ArgumentNullException.ThrowIfNull(criteria);
        var normalizedName = ValidateName(name);
        ValidateAlertState(alertState);

        if (version < 1)
        {
            throw new DomainValidationException("Version must be at least 1.", "VALIDATION_FAILED");
        }

        return new SavedSearch(
            id.Trim(),
            userId.Trim(),
            normalizedName,
            criteria,
            alertState,
            EnsureUtc(createdAtUtc),
            EnsureUtc(updatedAtUtc),
            version);
    }

    public void Update(string name, SavedSearchCriteria criteria, DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(criteria);
        Name = ValidateName(name);
        Criteria = criteria;
        UpdatedAtUtc = EnsureUtc(utcNow);
        Version++;
    }

    public void SetAlertState(AlertState newState, DateTime utcNow)
    {
        ValidateAlertState(newState);
        AlertState = newState;
        UpdatedAtUtc = EnsureUtc(utcNow);
        Version++;
    }

    /// <summary>BR-ALR-01, BR-ALR-04, BR-ALR-06: push is allowed only when Active, device registered, and &lt; 3/day.</summary>
    public bool CanSendPushAlert(int pushesSentToday, bool hasDeviceToken) =>
        AlertState == AlertState.Active &&
        hasDeviceToken &&
        pushesSentToday < MaxDailyPushesPerSearch;

    /// <summary>BR-ALR-04: calendar day in Asia/Ho_Chi_Minh (<c>yyyy-MM-dd</c>).</summary>
    public static string GetAlertLocalDate(DateTime utcNow)
    {
        var utc = EnsureUtc(utcNow);
        var timeZone = ResolveVietnamTimeZone();
        var localTime = TimeZoneInfo.ConvertTimeFromUtc(utc, timeZone);
        return localTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    private static TimeZoneInfo ResolveVietnamTimeZone()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(AlertTimeZoneId);
        }
        catch (TimeZoneNotFoundException)
        {
            return TimeZoneInfo.FindSystemTimeZoneById("SE Asia Standard Time");
        }
    }

    private static string ValidateName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new DomainValidationException("Saved search name is required.", "VALIDATION_FAILED");
        }

        var trimmed = name.Trim();
        if (trimmed.Length > MaxNameLength)
        {
            throw new DomainValidationException(
                $"Saved search name must not exceed {MaxNameLength} characters.",
                "VALIDATION_FAILED");
        }

        return trimmed;
    }

    private static void ValidateAlertState(AlertState state)
    {
        if (!Enum.IsDefined(state))
        {
            throw new DomainValidationException("Invalid alert state.", "VALIDATION_FAILED");
        }
    }

    private static DateTime EnsureUtc(DateTime dt) =>
        dt.Kind switch
        {
            DateTimeKind.Utc => dt,
            DateTimeKind.Local => dt.ToUniversalTime(),
            _ => DateTime.SpecifyKind(dt, DateTimeKind.Utc)
        };
}
