namespace RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;

using Newtonsoft.Json;
using Microsoft.Azure.Cosmos.Spatial;

public sealed class RoomListingDocument : IProjectionVersionedDocument
{
    [JsonProperty("id")]
    public string Id { get; set; } = string.Empty;

    [JsonProperty("campusId")]
    public string CampusId { get; set; } = string.Empty;

    [JsonProperty("title")]
    public string Title { get; set; } = string.Empty;

    [JsonProperty("description")]
    public string Description { get; set; } = string.Empty;

    [JsonProperty("monthlyRentAmount")]
    public decimal MonthlyRentAmount { get; set; }

    [JsonProperty("monthlyRentCurrency")]
    public string MonthlyRentCurrency { get; set; } = "VND";

    [JsonProperty("areaSquareMeters")]
    public double AreaSquareMeters { get; set; }

    [JsonProperty("address")]
    public string Address { get; set; } = string.Empty;

    [JsonProperty("latitude")]
    public double Latitude { get; set; }

    [JsonProperty("longitude")]
    public double Longitude { get; set; }

    [JsonProperty("location")]
    public Point Location { get; set; } = new(0, 0);

    [JsonProperty("status")]
    public int Status { get; set; }

    [JsonProperty("verificationStatus")]
    public int VerificationStatus { get; set; }

    [JsonProperty("isPublished")]
    public bool IsPublished { get; set; }

    [JsonProperty("roomType")]
    public string? RoomType { get; set; }

    [JsonProperty("amenities")]
    public List<string> Amenities { get; set; } = [];

    [JsonProperty("thumbnailUrl")]
    public string? ThumbnailUrl { get; set; }

    [JsonProperty("landlordId")]
    public Guid? LandlordId { get; set; }

    [JsonProperty("moderatedBy", NullValueHandling = NullValueHandling.Ignore)]
    public Guid? ModeratedBy { get; set; }

    [JsonProperty("moderatedAt", NullValueHandling = NullValueHandling.Ignore)]
    public DateTimeOffset? ModeratedAt { get; set; }

    [JsonProperty("rejectionReason", NullValueHandling = NullValueHandling.Ignore)]
    public string? RejectionReason { get; set; }

    [JsonProperty("createdAtUtc")]
    public DateTime CreatedAtUtc { get; set; }

    [JsonProperty("projectionVersion")]
    public long ProjectionVersion { get; set; }

    [JsonProperty("isDeleted")]
    public bool IsDeleted { get; set; }

    [JsonProperty("isRemoved")]
    public bool IsRemoved { get; set; }

    [JsonProperty("_etag")]
    public string? ETag { get; set; }
}
