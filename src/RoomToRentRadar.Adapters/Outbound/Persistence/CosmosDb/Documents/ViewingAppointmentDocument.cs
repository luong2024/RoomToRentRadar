using Newtonsoft.Json;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;

public sealed class ViewingAppointmentDocument
{
    public const string AppointmentDocumentType = "appointment";
    public const string RoomCoordinatorDocumentType = "room-schedule-coordinator";

    [JsonProperty("id")]
    public string Id { get; set; } = string.Empty;

    [JsonProperty("documentType")]
    public string DocumentType { get; set; } = AppointmentDocumentType;

    [JsonProperty("roomId")]
    public string RoomId { get; set; } = string.Empty;

    [JsonProperty("roomTitle")]
    public string RoomTitle { get; set; } = string.Empty;

    [JsonProperty("tenantId")]
    public Guid TenantId { get; set; }

    [JsonProperty("landlordId")]
    public Guid LandlordId { get; set; }

    [JsonProperty("scheduledStartUtc")]
    public DateTimeOffset ScheduledStartUtc { get; set; }

    [JsonProperty("scheduledEndUtc")]
    public DateTimeOffset ScheduledEndUtc { get; set; }

    [JsonProperty("note")]
    public string? Note { get; set; }

    [JsonProperty("status")]
    public int Status { get; set; }

    [JsonProperty("declineReason")]
    public string? DeclineReason { get; set; }

    [JsonProperty("createdAtUtc")]
    public DateTimeOffset CreatedAtUtc { get; set; }

    [JsonProperty("updatedAtUtc")]
    public DateTimeOffset UpdatedAtUtc { get; set; }

    [JsonProperty("_etag")]
    public string? ETag { get; set; }

    public static string BuildRoomCoordinatorId(string roomId) =>
        $"__room-schedule-coordinator_{roomId.Trim()}";

    public static ViewingAppointmentDocument CreateRoomCoordinator(
        string roomId,
        DateTimeOffset updatedAtUtc,
        string? eTag = null)
    {
        return new ViewingAppointmentDocument
        {
            Id = BuildRoomCoordinatorId(roomId),
            DocumentType = RoomCoordinatorDocumentType,
            RoomId = roomId.Trim(),
            RoomTitle = string.Empty,
            TenantId = Guid.Empty,
            LandlordId = Guid.Empty,
            ScheduledStartUtc = updatedAtUtc.ToUniversalTime(),
            ScheduledEndUtc = updatedAtUtc.ToUniversalTime(),
            Status = 0,
            CreatedAtUtc = updatedAtUtc.ToUniversalTime(),
            UpdatedAtUtc = updatedAtUtc.ToUniversalTime(),
            ETag = eTag
        };
    }

    public static ViewingAppointmentDocument FromDomain(ViewingAppointment appointment)
    {
        ArgumentNullException.ThrowIfNull(appointment);

        return new ViewingAppointmentDocument
        {
            Id = appointment.Id,
            DocumentType = AppointmentDocumentType,
            RoomId = appointment.RoomId,
            RoomTitle = appointment.RoomTitle,
            TenantId = appointment.TenantId,
            LandlordId = appointment.LandlordId,
            ScheduledStartUtc = appointment.ScheduledStartUtc,
            ScheduledEndUtc = appointment.ScheduledEndUtc,
            Note = appointment.Note,
            Status = (int)appointment.Status,
            DeclineReason = appointment.DeclineReason,
            CreatedAtUtc = appointment.CreatedAtUtc,
            UpdatedAtUtc = appointment.UpdatedAtUtc,
            ETag = appointment.ConcurrencyToken
        };
    }

    public ViewingAppointment ToDomain()
    {
        return ViewingAppointment.Rehydrate(
            id: Id,
            roomId: RoomId,
            roomTitle: RoomTitle,
            tenantId: TenantId,
            landlordId: LandlordId,
            scheduledStartUtc: ScheduledStartUtc,
            scheduledEndUtc: ScheduledEndUtc,
            note: Note,
            status: Enum.IsDefined(typeof(ViewingAppointmentStatus), Status)
                ? (ViewingAppointmentStatus)Status
                : ViewingAppointmentStatus.Pending,
            declineReason: DeclineReason,
            createdAtUtc: CreatedAtUtc,
            updatedAtUtc: UpdatedAtUtc,
            concurrencyToken: ETag);
    }
}
