using Newtonsoft.Json;

namespace RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;

public sealed class TermsAcceptanceDocument
{
    [JsonProperty("id")]
    public string Id { get; set; } = string.Empty;

    [JsonProperty("userId")]
    public string UserId { get; set; } = string.Empty;

    [JsonProperty("documentType")]
    public string DocumentType { get; set; } = string.Empty;

    [JsonProperty("termsVersion")]
    public string TermsVersion { get; set; } = string.Empty;

    [JsonProperty("acceptedAt")]
    public DateTimeOffset AcceptedAt { get; set; }

    [JsonProperty("source")]
    public string Source { get; set; } = string.Empty;

    [JsonProperty("documentHash")]
    public string? DocumentHash { get; set; }

    [JsonProperty("_etag")]
    public string? ETag { get; set; }
}
