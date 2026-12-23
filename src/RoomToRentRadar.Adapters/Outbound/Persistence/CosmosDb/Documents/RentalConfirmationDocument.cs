using Newtonsoft.Json;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;

public sealed record RentalConfirmationDocument
{
    [JsonProperty("id")] public required string Id { get; init; }
    [JsonProperty("userId")] public required string UserId { get; init; }
    [JsonProperty("kind")] public required string Kind { get; init; }
    [JsonProperty("sortKey", NullValueHandling = NullValueHandling.Ignore)] public string? SortKey { get; init; }
    [JsonProperty("dueAt", NullValueHandling = NullValueHandling.Ignore)] public long? DueAt { get; init; }
    [JsonProperty("fingerprint", NullValueHandling = NullValueHandling.Ignore)] public string? Fingerprint { get; init; }
    [JsonProperty("blobKey", NullValueHandling = NullValueHandling.Ignore)] public string? BlobKey { get; init; }
    [JsonProperty("request", NullValueHandling = NullValueHandling.Ignore)] public RentalConfirmationRequest? Request { get; init; }
    [JsonProperty("recipientId", NullValueHandling = NullValueHandling.Ignore)] public string? RecipientId { get; init; }
    [JsonProperty("roomId", NullValueHandling = NullValueHandling.Ignore)] public string? RoomId { get; init; }
    [JsonProperty("status", NullValueHandling = NullValueHandling.Ignore)] public string? Status { get; init; }
    [JsonProperty("notification", NullValueHandling = NullValueHandling.Ignore)] public RentalInboxItem? Notification { get; init; }
    [JsonProperty("readAt", NullValueHandling = NullValueHandling.Ignore)] public DateTimeOffset? ReadAt { get; init; }
    [JsonProperty("_etag")] public string ETag { get; set; } = string.Empty;
}
