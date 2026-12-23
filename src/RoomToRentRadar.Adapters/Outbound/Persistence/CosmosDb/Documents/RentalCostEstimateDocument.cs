using Newtonsoft.Json;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;

public sealed class RentalCostEstimateDocument
{
    public const string EstimateDocumentType = "estimate";
    public const string QuotaStateDocumentType = "quotaState";

    [JsonProperty("id")]
    public string Id { get; set; } = string.Empty;

    [JsonProperty("tenantId")]
    public string TenantId { get; set; } = string.Empty;

    [JsonProperty("documentType")]
    public string DocumentType { get; set; } = EstimateDocumentType;

    [JsonProperty("quotaCount", NullValueHandling = NullValueHandling.Ignore)]
    public int? QuotaCount { get; set; }

    [JsonProperty("title", NullValueHandling = NullValueHandling.Ignore)]
    public string? Title { get; set; }

    [JsonProperty("roomId", NullValueHandling = NullValueHandling.Ignore)]
    public string? RoomId { get; set; }

    [JsonProperty("monthlyRent")]
    public decimal MonthlyRent { get; set; }

    [JsonProperty("electricityCost")]
    public decimal ElectricityCost { get; set; }

    [JsonProperty("waterCost")]
    public decimal WaterCost { get; set; }

    [JsonProperty("internetCost")]
    public decimal InternetCost { get; set; }

    [JsonProperty("serviceFee")]
    public decimal ServiceFee { get; set; }

    [JsonProperty("otherMonthlyFee")]
    public decimal OtherMonthlyFee { get; set; }

    [JsonProperty("securityDeposit")]
    public decimal SecurityDeposit { get; set; }

    [JsonProperty("movingFee")]
    public decimal MovingFee { get; set; }

    [JsonProperty("otherUpfrontFee")]
    public decimal OtherUpfrontFee { get; set; }

    [JsonProperty("totalMonthlyCost")]
    public decimal TotalMonthlyCost { get; set; }

    [JsonProperty("totalUpfrontCost")]
    public decimal TotalUpfrontCost { get; set; }

    [JsonProperty("createdAt")]
    public DateTimeOffset CreatedAt { get; set; }

    [JsonProperty("updatedAt")]
    public DateTimeOffset UpdatedAt { get; set; }

    [JsonProperty("_etag", NullValueHandling = NullValueHandling.Ignore)]
    public string? ETag { get; set; }

    [JsonIgnore]
    public bool IsQuotaState =>
        string.Equals(DocumentType, QuotaStateDocumentType, StringComparison.Ordinal) ||
        QuotaCount.HasValue;

    public static string BuildQuotaStateId(string tenantId) => $"quota:{tenantId}";

    public static RentalCostEstimateDocument CreateQuotaState(
        string tenantId,
        int count,
        DateTimeOffset updatedAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentOutOfRangeException.ThrowIfNegative(count);

        return new RentalCostEstimateDocument
        {
            Id = BuildQuotaStateId(tenantId),
            TenantId = tenantId,
            DocumentType = QuotaStateDocumentType,
            QuotaCount = count,
            CreatedAt = DateTimeOffset.UnixEpoch,
            UpdatedAt = updatedAt
        };
    }

    public static RentalCostEstimateDocument FromDomain(RentalCostEstimate estimate)
    {
        ArgumentNullException.ThrowIfNull(estimate);

        return new RentalCostEstimateDocument
        {
            Id = estimate.Id.ToString("D"),
            TenantId = estimate.TenantId.ToString("D"),
            DocumentType = EstimateDocumentType,
            Title = estimate.Title,
            RoomId = estimate.RoomId,
            MonthlyRent = estimate.MonthlyRent,
            ElectricityCost = estimate.ElectricityCost,
            WaterCost = estimate.WaterCost,
            InternetCost = estimate.InternetCost,
            ServiceFee = estimate.ServiceFee,
            OtherMonthlyFee = estimate.OtherMonthlyFee,
            SecurityDeposit = estimate.SecurityDeposit,
            MovingFee = estimate.MovingFee,
            OtherUpfrontFee = estimate.OtherUpfrontFee,
            TotalMonthlyCost = estimate.TotalMonthlyCost,
            TotalUpfrontCost = estimate.TotalUpfrontCost,
            CreatedAt = estimate.CreatedAt,
            UpdatedAt = estimate.UpdatedAt,
            ETag = estimate.ConcurrencyToken
        };
    }

    public RentalCostEstimate ToDomain()
    {
        if (!Guid.TryParse(Id, out var parsedId) || parsedId == Guid.Empty)
        {
            throw new InvalidOperationException($"RentalCostEstimateDocument has an invalid Id '{Id}'.");
        }

        if (!Guid.TryParse(TenantId, out var parsedTenantId) || parsedTenantId == Guid.Empty)
        {
            throw new InvalidOperationException($"RentalCostEstimateDocument '{Id}' has an invalid TenantId '{TenantId}'.");
        }

        return RentalCostEstimate.Rehydrate(
            id: parsedId,
            tenantId: parsedTenantId,
            title: Title,
            roomId: RoomId,
            monthlyRent: MonthlyRent,
            electricityCost: ElectricityCost,
            waterCost: WaterCost,
            internetCost: InternetCost,
            serviceFee: ServiceFee,
            otherMonthlyFee: OtherMonthlyFee,
            securityDeposit: SecurityDeposit,
            movingFee: MovingFee,
            otherUpfrontFee: OtherUpfrontFee,
            createdAt: CreatedAt,
            updatedAt: UpdatedAt,
            concurrencyToken: ETag);
    }
}
