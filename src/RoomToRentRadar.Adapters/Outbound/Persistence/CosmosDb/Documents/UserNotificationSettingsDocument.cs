using Newtonsoft.Json;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;

public sealed class UserNotificationSettingsDocument
{
    [JsonProperty("id")]
    public string Id { get; set; } = string.Empty;

    [JsonProperty("userId")]
    public string UserId { get; set; } = string.Empty;

    [JsonProperty("pushEnabled")]
    public bool PushEnabled { get; set; } = true;

    [JsonProperty("updatedAtUtc")]
    public DateTimeOffset UpdatedAtUtc { get; set; }

    [JsonProperty("_etag", NullValueHandling = NullValueHandling.Ignore)]
    public string? ETag { get; set; }

    public static UserNotificationSettingsDocument FromDomain(UserNotificationSettings entity)
    {
        ArgumentNullException.ThrowIfNull(entity);

        var id = entity.UserId.ToString("D");
        return new UserNotificationSettingsDocument
        {
            Id = id,
            UserId = id,
            PushEnabled = entity.PushEnabled,
            UpdatedAtUtc = entity.UpdatedAtUtc,
            ETag = entity.ConcurrencyToken
        };
    }

    public UserNotificationSettings ToDomain()
    {
        if (!Guid.TryParse(UserId, out var parsedUserId) || parsedUserId == Guid.Empty)
        {
            throw new InvalidOperationException($"UserNotificationSettingsDocument '{Id}' has an invalid UserId '{UserId}'.");
        }

        return UserNotificationSettings.Rehydrate(
            userId: parsedUserId,
            pushEnabled: PushEnabled,
            updatedAtUtc: UpdatedAtUtc,
            concurrencyToken: ETag);
    }
}
