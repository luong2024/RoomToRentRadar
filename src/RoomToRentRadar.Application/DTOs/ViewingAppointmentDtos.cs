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
    DateTimeOffset UpdatedAtUtc,
    string? CancelledByRole = null,
    string? CancellationReason = null,
    DateTimeOffset? ConfirmedAtUtc = null,
    DateTimeOffset? DeclinedAtUtc = null,
    DateTimeOffset? CancelledAtUtc = null,
    string? RoomAddress = null,
    string? RoomThumbnailUrl = null,
    decimal? RoomPrice = null,
    string? TenantDisplayName = null,
    string? TenantAvatarUrl = null,
    string? TenantPhone = null,
    string? LandlordDisplayName = null,
    string? LandlordAvatarUrl = null,
    string? LandlordPhone = null);

public sealed record ViewingSlotDto(
    DateTimeOffset StartUtc,
    DateTimeOffset EndUtc,
    bool IsAvailable);

public sealed record LandlordViewingSummaryDto(
    int PendingCount,
    int ConfirmedTodayCount,
    int UpcomingCount);

public sealed record RequestViewingCommand(
    Guid TenantId,
    string RoomId,
    DateTimeOffset ScheduledStartUtc,
    string? Note,
    string? IdempotencyKey = null);

public sealed record GetViewingAppointmentsQuery(
    Guid UserId,
    ViewingAppointmentStatus? Status = null,
    int Page = 1,
    int PageSize = 20,
    string? RoomId = null);

public sealed record GetViewingByIdQuery(
    Guid UserId,
    string UserRole,
    string AppointmentId);

public sealed record GetRoomViewingSlotsQuery(
    string RoomId,
    DateOnly Date,
    Guid? RequesterId = null);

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

public sealed record CancelViewingByLandlordCommand(
    Guid LandlordId,
    string AppointmentId,
    string Reason);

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
            UpdatedAtUtc: entity.UpdatedAtUtc,
            CancelledByRole: entity.CancelledByRole,
            CancellationReason: entity.CancellationReason,
            ConfirmedAtUtc: entity.ConfirmedAtUtc,
            DeclinedAtUtc: entity.DeclinedAtUtc,
            CancelledAtUtc: entity.CancelledAtUtc);
    }
}
