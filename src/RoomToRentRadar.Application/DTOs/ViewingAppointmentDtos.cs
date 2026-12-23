using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Application.DTOs;

public sealed record ViewingAppointmentDto(
    string Id,
    string RoomId,
    string RoomTitle,
    Guid TenantId,
    Guid LandlordId,
    DateTimeOffset ScheduledStartUtc,
    DateTimeOffset ScheduledEndUtc,
    string? Note,
    ViewingAppointmentStatus Status,
    string? DeclineReason,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc);

public sealed record RequestViewingCommand(
    Guid TenantId,
    string RoomId,
    DateTimeOffset ScheduledStartUtc,
    string? Note);

public sealed record GetViewingAppointmentsQuery(
    Guid UserId,
    ViewingAppointmentStatus? Status = null,
    int Page = 1,
    int PageSize = 20);

public sealed record ConfirmViewingCommand(
    Guid LandlordId,
    string AppointmentId);

public sealed record DeclineViewingCommand(
    Guid LandlordId,
    string AppointmentId,
    string? Reason);

public sealed record CancelViewingCommand(
    Guid TenantId,
    string AppointmentId);

public static class ViewingAppointmentMapper
{
    public static ViewingAppointmentDto ToDto(this ViewingAppointment entity)
    {
        ArgumentNullException.ThrowIfNull(entity);

        return new ViewingAppointmentDto(
            Id: entity.Id,
            RoomId: entity.RoomId,
            RoomTitle: entity.RoomTitle,
            TenantId: entity.TenantId,
            LandlordId: entity.LandlordId,
            ScheduledStartUtc: entity.ScheduledStartUtc,
            ScheduledEndUtc: entity.ScheduledEndUtc,
            Note: entity.Note,
            Status: entity.Status,
            DeclineReason: entity.DeclineReason,
            CreatedAtUtc: entity.CreatedAtUtc,
            UpdatedAtUtc: entity.UpdatedAtUtc);
    }
}
