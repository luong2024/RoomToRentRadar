using Newtonsoft.Json;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;

public sealed class SavedSearchAlertRecordDocument
{
    [JsonProperty("id")]
    public string Id { get; set; } = string.Empty;

    [JsonProperty("savedSearchId")]
    public string SavedSearchId { get; set; } = string.Empty;

    [JsonProperty("userId")]
    public string UserId { get; set; } = string.Empty;

    [JsonProperty("roomId")]
    public string RoomId { get; set; } = string.Empty;

    [JsonProperty("businessDate")]
    public string BusinessDate { get; set; } = string.Empty;

    [JsonProperty("matchedAtUtc")]
    public DateTimeOffset MatchedAtUtc { get; set; }

    [JsonProperty("dispatchStatus")]
    public int DispatchStatus { get; set; }

    [JsonProperty("quotaConsumed")]
    public bool QuotaConsumed { get; set; } = true;

    [JsonProperty("dispatchedAtUtc", NullValueHandling = NullValueHandling.Ignore)]
    public DateTimeOffset? DispatchedAtUtc { get; set; }

    [JsonProperty("failureReason", NullValueHandling = NullValueHandling.Ignore)]
    public string? FailureReason { get; set; }

    [JsonProperty("retryCount")]
    public int RetryCount { get; set; }

    [JsonProperty("nextRetryAtUtc", NullValueHandling = NullValueHandling.Ignore)]
    public DateTimeOffset? NextRetryAtUtc { get; set; }

    [JsonProperty("isTransientFailure")]
    public bool IsTransientFailure { get; set; }

    [JsonProperty("_etag", NullValueHandling = NullValueHandling.Ignore)]
    public string? ETag { get; set; }

    public static SavedSearchAlertRecordDocument FromDomain(SavedSearchAlertRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        return new SavedSearchAlertRecordDocument
        {
            Id = record.Id,
            SavedSearchId = record.SavedSearchId.ToString("D"),
            UserId = record.UserId.ToString("D"),
            RoomId = record.RoomId,
            BusinessDate = record.BusinessDate.ToString("yyyy-MM-dd"),
            MatchedAtUtc = record.MatchedAtUtc,
            DispatchStatus = (int)record.DispatchStatus,
            QuotaConsumed = record.QuotaConsumed,
            DispatchedAtUtc = record.DispatchedAtUtc,
            FailureReason = record.FailureReason,
            RetryCount = record.RetryCount,
            NextRetryAtUtc = record.NextRetryAtUtc,
            IsTransientFailure = record.IsTransientFailure,
            ETag = record.ConcurrencyToken
        };
    }

    public SavedSearchAlertRecord ToDomain()
    {
        if (!Guid.TryParse(SavedSearchId, out var parsedSavedSearchId) || parsedSavedSearchId == Guid.Empty)
        {
            throw new InvalidOperationException($"SavedSearchAlertRecordDocument '{Id}' has an invalid SavedSearchId '{SavedSearchId}'.");
        }

        if (!Guid.TryParse(UserId, out var parsedUserId) || parsedUserId == Guid.Empty)
        {
            throw new InvalidOperationException($"SavedSearchAlertRecordDocument '{Id}' has an invalid UserId '{UserId}'.");
        }

        if (!DateOnly.TryParseExact(BusinessDate, "yyyy-MM-dd", out var parsedDate))
        {
            throw new InvalidOperationException($"SavedSearchAlertRecordDocument '{Id}' has an invalid BusinessDate '{BusinessDate}'.");
        }

        return SavedSearchAlertRecord.Rehydrate(
            id: Id,
            savedSearchId: parsedSavedSearchId,
            userId: parsedUserId,
            roomId: RoomId,
            businessDate: parsedDate,
            matchedAtUtc: MatchedAtUtc,
            dispatchStatus: (AlertDispatchStatus)DispatchStatus,
            dispatchedAtUtc: DispatchedAtUtc,
            failureReason: FailureReason,
            quotaConsumed: QuotaConsumed,
            concurrencyToken: ETag,
            retryCount: RetryCount,
            nextRetryAtUtc: NextRetryAtUtc,
            isTransientFailure: IsTransientFailure);
    }
}
