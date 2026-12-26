using Newtonsoft.Json;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;

public sealed class PushDeviceDocument
{
    [JsonProperty("id")]
    public string Id { get; set; } = string.Empty;

    [JsonProperty("userId")]
    public string UserId { get; set; } = string.Empty;

    [JsonProperty("token")]
    public string Token { get; set; } = string.Empty;

    [JsonProperty("platform")]
    public int Platform { get; set; }

    [JsonProperty("deviceName", NullValueHandling = NullValueHandling.Ignore)]
    public string? DeviceName { get; set; }

    [JsonProperty("isActive")]
    public bool IsActive { get; set; } = true;

    /// <summary>
    /// Populated only on authoritative single-owner token lease documents (partition key "__token_owner__:{tokenHash}").
    /// </summary>
    [JsonProperty("ownerUserId", NullValueHandling = NullValueHandling.Ignore)]
    public string? OwnerUserId { get; set; }

    /// <summary>
    /// Monotonic fencing version assigned from the authoritative per-token lease document.
    /// Prevents stale concurrent requests from overwriting or deactivating a newer owner's registration.
    /// </summary>
    [JsonProperty("ownershipVersion", NullValueHandling = NullValueHandling.Ignore)]
    public long? OwnershipVersion { get; set; }

    [JsonProperty("createdAtUtc")]
    public DateTimeOffset CreatedAtUtc { get; set; }

    [JsonProperty("updatedAtUtc")]
    public DateTimeOffset UpdatedAtUtc { get; set; }

    [JsonProperty("_etag", NullValueHandling = NullValueHandling.Ignore)]
    public string? ETag { get; set; }

    public static PushDeviceDocument FromDomain(PushDeviceRegistration entity)
    {
        ArgumentNullException.ThrowIfNull(entity);

        return new PushDeviceDocument
        {
            Id = entity.Id,
            UserId = entity.UserId.ToString("D"),
            Token = entity.Token,
            Platform = (int)entity.Platform,
            DeviceName = entity.DeviceName,
            IsActive = entity.IsActive,
            CreatedAtUtc = entity.CreatedAtUtc,
            UpdatedAtUtc = entity.UpdatedAtUtc,
            ETag = entity.ConcurrencyToken
        };
    }

    public PushDeviceRegistration ToDomain()
    {
        if (!Guid.TryParse(UserId, out var parsedUserId) || parsedUserId == Guid.Empty)
        {
            throw new InvalidOperationException($"PushDeviceDocument '{Id}' has an invalid UserId '{UserId}'.");
        }

        return PushDeviceRegistration.Rehydrate(
            id: Id,
            userId: parsedUserId,
            token: Token,
            platform: (PushPlatform)Platform,
            deviceName: DeviceName,
            isActive: IsActive,
            createdAtUtc: CreatedAtUtc,
            updatedAtUtc: UpdatedAtUtc,
            concurrencyToken: ETag);
    }
}
