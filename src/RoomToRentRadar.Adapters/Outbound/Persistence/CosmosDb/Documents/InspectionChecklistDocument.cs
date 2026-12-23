using Newtonsoft.Json;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;

public sealed class InspectionChecklistDocument
{
    [JsonProperty("id")]
    public string Id { get; set; } = string.Empty;

    [JsonProperty("tenantId")]
    public Guid TenantId { get; set; }

    [JsonProperty("roomId")]
    public string RoomId { get; set; } = string.Empty;

    [JsonProperty("items")]
    public List<InspectionChecklistItemDocument> Items { get; set; } = [];

    [JsonProperty("createdAtUtc")]
    public DateTimeOffset CreatedAtUtc { get; set; }

    [JsonProperty("updatedAtUtc")]
    public DateTimeOffset UpdatedAtUtc { get; set; }

    [JsonProperty("_etag")]
    public string? ETag { get; set; }

    public static InspectionChecklistDocument FromDomain(InspectionChecklist checklist)
    {
        ArgumentNullException.ThrowIfNull(checklist);

        return new InspectionChecklistDocument
        {
            Id = checklist.Id,
            TenantId = checklist.TenantId,
            RoomId = checklist.RoomId,
            Items = checklist.Items
                .Select(item => new InspectionChecklistItemDocument
                {
                    Code = item.Code,
                    Label = item.Label,
                    IsCompleted = item.IsCompleted,
                    Note = item.Note
                })
                .ToList(),
            CreatedAtUtc = checklist.CreatedAtUtc,
            UpdatedAtUtc = checklist.UpdatedAtUtc,
            ETag = checklist.ETag
        };
    }

    public InspectionChecklist ToDomain()
    {
        return InspectionChecklist.Rehydrate(
            id: Id,
            tenantId: TenantId,
            roomId: RoomId,
            items: Items.Select(item => InspectionChecklistItem.Create(
                item.Code,
                item.IsCompleted,
                item.Note)),
            createdAtUtc: CreatedAtUtc,
            updatedAtUtc: UpdatedAtUtc,
            etag: ETag);
    }
}

public sealed class InspectionChecklistItemDocument
{
    [JsonProperty("code")]
    public string Code { get; set; } = string.Empty;

    [JsonProperty("label")]
    public string Label { get; set; } = string.Empty;

    [JsonProperty("isCompleted")]
    public bool IsCompleted { get; set; }

    [JsonProperty("note")]
    public string? Note { get; set; }
}
