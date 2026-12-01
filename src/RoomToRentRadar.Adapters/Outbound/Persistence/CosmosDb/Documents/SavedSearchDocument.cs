using Newtonsoft.Json;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;

public sealed class SavedSearchGeoPointDocument
{
    [JsonProperty("latitude")]
    public double Latitude { get; set; }

    [JsonProperty("longitude")]
    public double Longitude { get; set; }
}

public sealed class SavedSearchCriteriaDocument
{
    [JsonProperty("minPrice", NullValueHandling = NullValueHandling.Ignore)]
    public decimal? MinPrice { get; set; }

    [JsonProperty("maxPrice", NullValueHandling = NullValueHandling.Ignore)]
    public decimal? MaxPrice { get; set; }

    [JsonProperty("minArea", NullValueHandling = NullValueHandling.Ignore)]
    public double? MinArea { get; set; }

    [JsonProperty("maxArea", NullValueHandling = NullValueHandling.Ignore)]
    public double? MaxArea { get; set; }

    [JsonProperty("roomType", NullValueHandling = NullValueHandling.Ignore)]
    public string? RoomType { get; set; }

    [JsonProperty("keyword", NullValueHandling = NullValueHandling.Ignore)]
    public string? Keyword { get; set; }

    [JsonProperty("centerLatitude", NullValueHandling = NullValueHandling.Ignore)]
    public double? CenterLatitude { get; set; }

    [JsonProperty("centerLongitude", NullValueHandling = NullValueHandling.Ignore)]
    public double? CenterLongitude { get; set; }

    [JsonProperty("radiusInKm", NullValueHandling = NullValueHandling.Ignore)]
    public double? RadiusInKm { get; set; }

    [JsonProperty("polygonCoordinates", NullValueHandling = NullValueHandling.Ignore)]
    public List<SavedSearchGeoPointDocument>? PolygonCoordinates { get; set; }

    [JsonProperty("amenities")]
    public List<string> Amenities { get; set; } = [];
}

public sealed class SavedSearchAlertRuleDocument
{
    [JsonProperty("status")]
    public int Status { get; set; }

    [JsonProperty("dailyLimit")]
    public int DailyLimit { get; set; } = AlertRule.DefaultDailyLimit;

    [JsonProperty("lastAlertBusinessDate", NullValueHandling = NullValueHandling.Ignore)]
    public string? LastAlertBusinessDate { get; set; }

    [JsonProperty("alertsSentOnDate")]
    public int AlertsSentOnDate { get; set; }

    [JsonProperty("lastAlertSentAtUtc", NullValueHandling = NullValueHandling.Ignore)]
    public DateTimeOffset? LastAlertSentAtUtc { get; set; }

    [JsonProperty("pausedAtUtc", NullValueHandling = NullValueHandling.Ignore)]
    public DateTimeOffset? PausedAtUtc { get; set; }

    [JsonProperty("consumedAlertRecordIdsOnDate", NullValueHandling = NullValueHandling.Ignore)]
    public List<string>? ConsumedAlertRecordIdsOnDate { get; set; }
}

public sealed class SavedSearchDocument
{
    public const int QuotaCounterAlertStatus = -1;
    public const int DeletingAlertStatus = -2;

    [JsonProperty("id")]
    public string Id { get; set; } = string.Empty;

    [JsonProperty("userId")]
    public string UserId { get; set; } = string.Empty;

    [JsonProperty("name")]
    public string Name { get; set; } = string.Empty;

    [JsonProperty("criteria")]
    public SavedSearchCriteriaDocument Criteria { get; set; } = new();

    [JsonProperty("alertRule")]
    public SavedSearchAlertRuleDocument AlertRule { get; set; } = new();

    /// <summary>
    /// Top-level copy of alert status for efficient Cosmos DB indexing/filtering of active alerts.
    /// Set to -1 for internal quota counter documents and -2 for Deleting tombstones so both are excluded from active queries.
    /// </summary>
    [JsonProperty("alertStatus")]
    public int AlertStatus { get; set; }

    [JsonProperty("isDeleting")]
    public bool IsDeleting { get; set; }

    [JsonProperty("createdAtUtc")]
    public DateTimeOffset CreatedAtUtc { get; set; }

    [JsonProperty("updatedAtUtc")]
    public DateTimeOffset UpdatedAtUtc { get; set; }

    [JsonProperty("quotaCount", NullValueHandling = NullValueHandling.Ignore)]
    internal int? QuotaCount { get; init; }

    [JsonProperty("_etag", NullValueHandling = NullValueHandling.Ignore)]
    public string? ETag { get; set; }

    public static SavedSearchDocument FromDomain(SavedSearch savedSearch)
    {
        ArgumentNullException.ThrowIfNull(savedSearch);

        var criteria = savedSearch.Criteria;
        var alertRule = savedSearch.AlertRule;

        return new SavedSearchDocument
        {
            Id = savedSearch.Id.ToString("D"),
            UserId = savedSearch.UserId.ToString("D"),
            Name = savedSearch.Name,
            Criteria = new SavedSearchCriteriaDocument
            {
                MinPrice = criteria.MinPrice,
                MaxPrice = criteria.MaxPrice,
                MinArea = criteria.MinArea,
                MaxArea = criteria.MaxArea,
                RoomType = criteria.RoomType,
                Keyword = criteria.Keyword,
                CenterLatitude = criteria.CenterLocation?.Latitude,
                CenterLongitude = criteria.CenterLocation?.Longitude,
                RadiusInKm = criteria.RadiusInKm,
                PolygonCoordinates = criteria.AreaPolygon?.RawOutline
                    .Select(p => new SavedSearchGeoPointDocument { Latitude = p.Latitude, Longitude = p.Longitude })
                    .ToList(),
                Amenities = criteria.Amenities.ToList()
            },
            AlertRule = new SavedSearchAlertRuleDocument
            {
                Status = (int)alertRule.Status,
                DailyLimit = alertRule.DailyLimit,
                LastAlertBusinessDate = alertRule.LastAlertBusinessDate?.ToString("yyyy-MM-dd"),
                AlertsSentOnDate = alertRule.AlertsSentOnDate,
                LastAlertSentAtUtc = alertRule.LastAlertSentAtUtc,
                PausedAtUtc = alertRule.PausedAtUtc,
                ConsumedAlertRecordIdsOnDate = alertRule.ConsumedAlertRecordIdsOnDate.ToList()
            },
            AlertStatus = savedSearch.IsDeleting ? DeletingAlertStatus : (int)alertRule.Status,
            IsDeleting = savedSearch.IsDeleting,
            CreatedAtUtc = savedSearch.CreatedAtUtc,
            UpdatedAtUtc = savedSearch.UpdatedAtUtc,
            ETag = savedSearch.ConcurrencyToken
        };
    }

    public SavedSearch ToDomain()
    {
        if (!Guid.TryParse(Id, out var parsedId) || parsedId == Guid.Empty)
        {
            throw new InvalidOperationException($"SavedSearchDocument has an invalid Id '{Id}'.");
        }

        if (!Guid.TryParse(UserId, out var parsedUserId) || parsedUserId == Guid.Empty)
        {
            throw new InvalidOperationException($"SavedSearchDocument '{Id}' has an invalid UserId '{UserId}'.");
        }

        var centerLocation = GeoLocation.FromOptional(Criteria.CenterLatitude, Criteria.CenterLongitude);
        GeoPolygon? polygon = null;
        if (Criteria.PolygonCoordinates is { Count: > 0 })
        {
            polygon = new GeoPolygon(Criteria.PolygonCoordinates.Select(p => new GeoLocation(p.Latitude, p.Longitude)));
        }

        var criteria = SavedSearchCriteria.Create(
            minPrice: Criteria.MinPrice,
            maxPrice: Criteria.MaxPrice,
            minArea: Criteria.MinArea,
            maxArea: Criteria.MaxArea,
            roomType: Criteria.RoomType,
            keyword: Criteria.Keyword,
            centerLocation: centerLocation,
            radiusInKm: Criteria.RadiusInKm,
            areaPolygon: polygon,
            amenities: Criteria.Amenities);

        DateOnly? lastAlertDate = null;
        if (!string.IsNullOrWhiteSpace(AlertRule.LastAlertBusinessDate) &&
            DateOnly.TryParseExact(AlertRule.LastAlertBusinessDate, "yyyy-MM-dd", out var parsedDate))
        {
            lastAlertDate = parsedDate;
        }

        var alertRule = Domain.ValueObjects.AlertRule.Rehydrate(
            status: (SavedSearchAlertStatus)AlertRule.Status,
            dailyLimit: AlertRule.DailyLimit,
            lastAlertBusinessDate: lastAlertDate,
            alertsSentOnDate: AlertRule.AlertsSentOnDate,
            lastAlertSentAtUtc: AlertRule.LastAlertSentAtUtc,
            pausedAtUtc: AlertRule.PausedAtUtc,
            consumedAlertRecordIdsOnDate: AlertRule.ConsumedAlertRecordIdsOnDate);

        return SavedSearch.Rehydrate(
            id: parsedId,
            userId: parsedUserId,
            name: Name,
            criteria: criteria,
            alertRule: alertRule,
            createdAtUtc: CreatedAtUtc,
            updatedAtUtc: UpdatedAtUtc,
            concurrencyToken: ETag,
            isDeleting: IsDeleting);
    }
}
