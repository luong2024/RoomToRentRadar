namespace RoomToRentRadar.Domain.Entities;

using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.ValueObjects;

/// <summary>
/// Aggregate root representing a user's saved search and its alert rules (US07 / T07.1).
/// </summary>
public sealed class SavedSearch
{
    public const int MaxNameLength = 100;
    public const int MaxSavedSearchesPerUser = 20;

    public Guid Id { get; }
    public Guid UserId { get; }
    public string Name { get; private set; }
    public SavedSearchCriteria Criteria { get; private set; }
    public AlertRule AlertRule { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public bool IsDeleting { get; private set; }
    public string? ConcurrencyToken { get; set; }

    public bool IsAlertActive => !IsDeleting && AlertRule.Status == SavedSearchAlertStatus.Active;

    private SavedSearch(
        Guid id,
        Guid userId,
        string name,
        SavedSearchCriteria criteria,
        AlertRule alertRule,
        DateTimeOffset createdAtUtc,
        DateTimeOffset updatedAtUtc,
        bool isDeleting,
        string? concurrencyToken)
    {
        Id = id;
        UserId = userId;
        Name = name;
        Criteria = criteria;
        AlertRule = alertRule;
        CreatedAtUtc = createdAtUtc;
        UpdatedAtUtc = updatedAtUtc;
        IsDeleting = isDeleting;
        ConcurrencyToken = concurrencyToken;
    }

    public static SavedSearch Create(
        Guid userId,
        string name,
        SavedSearchCriteria criteria,
        bool alertEnabled = true,
        int dailyLimit = AlertRule.DefaultDailyLimit,
        DateTimeOffset? nowUtc = null)
    {
        if (userId == Guid.Empty)
        {
            throw new InvalidSavedSearchException("UserId cannot be empty.");
        }

        ArgumentNullException.ThrowIfNull(criteria);

        var normalizedName = ValidateAndNormalizeName(name);
        var alertRule = AlertRule.Create(alertEnabled, dailyLimit);
        var timestamp = nowUtc ?? DateTimeOffset.UtcNow;

        return new SavedSearch(
            Guid.NewGuid(),
            userId,
            normalizedName,
            criteria,
            alertRule,
            timestamp,
            timestamp,
            isDeleting: false,
            concurrencyToken: null);
    }

    public static SavedSearch Rehydrate(
        Guid id,
        Guid userId,
        string name,
        SavedSearchCriteria criteria,
        AlertRule alertRule,
        DateTimeOffset createdAtUtc,
        DateTimeOffset updatedAtUtc,
        string? concurrencyToken = null,
        bool isDeleting = false)
    {
        if (id == Guid.Empty)
        {
            throw new InvalidSavedSearchException("SavedSearch Id cannot be empty.");
        }

        if (userId == Guid.Empty)
        {
            throw new InvalidSavedSearchException("UserId cannot be empty.");
        }

        ArgumentNullException.ThrowIfNull(criteria);
        ArgumentNullException.ThrowIfNull(alertRule);

        var normalizedName = ValidateAndNormalizeName(name);

        return new SavedSearch(
            id,
            userId,
            normalizedName,
            criteria,
            alertRule,
            createdAtUtc,
            updatedAtUtc,
            isDeleting,
            concurrencyToken);
    }

    public void MarkDeleting(DateTimeOffset nowUtc)
    {
        IsDeleting = true;
        UpdatedAtUtc = nowUtc;
    }

    public void UpdateDetails(string name, SavedSearchCriteria criteria, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(criteria);
        Name = ValidateAndNormalizeName(name);
        Criteria = criteria;
        UpdatedAtUtc = nowUtc;
    }

    public void EnableAlerts(DateTimeOffset nowUtc, int? dailyLimit = null)
    {
        AlertRule = AlertRule.Enable(dailyLimit);
        UpdatedAtUtc = nowUtc;
    }

    public void PauseAlerts(DateTimeOffset nowUtc)
    {
        AlertRule = AlertRule.Pause(nowUtc);
        UpdatedAtUtc = nowUtc;
    }

    public void ResumeAlerts(DateTimeOffset nowUtc)
    {
        AlertRule = AlertRule.Resume();
        UpdatedAtUtc = nowUtc;
    }

    public void DisableAlerts(DateTimeOffset nowUtc)
    {
        AlertRule = AlertRule.Disable();
        UpdatedAtUtc = nowUtc;
    }

    public void UpdateDailyLimit(int dailyLimit, DateTimeOffset nowUtc)
    {
        AlertRule = AlertRule.WithDailyLimit(dailyLimit);
        UpdatedAtUtc = nowUtc;
    }

    public void ConsumeAlertQuota(DateTimeOffset sentAtUtc, string? alertRecordId = null)
    {
        AlertRule = AlertRule.RecordAlertSent(sentAtUtc, alertRecordId);
        UpdatedAtUtc = sentAtUtc;
    }

    public bool TryConsumeAlertQuota(DateTimeOffset sentAtUtc, string? alertRecordId = null)
    {
        if (!AlertRule.CanSendAlert(sentAtUtc))
        {
            return false;
        }

        AlertRule = AlertRule.RecordAlertSent(sentAtUtc, alertRecordId);
        UpdatedAtUtc = sentAtUtc;
        return true;
    }

    private static string ValidateAndNormalizeName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new InvalidSavedSearchException("Saved search name is required.");
        }

        var trimmed = name.Trim();
        if (trimmed.Length > MaxNameLength)
        {
            throw new InvalidSavedSearchException($"Saved search name must not exceed {MaxNameLength} characters.");
        }

        return trimmed;
    }
}
