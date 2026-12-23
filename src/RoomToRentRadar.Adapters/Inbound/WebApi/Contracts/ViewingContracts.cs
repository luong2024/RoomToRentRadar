using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Adapters.Inbound.WebApi.Contracts;

public sealed record RequestViewingRequest(
    DateTimeOffset ScheduledStartUtc,
    string? Note = null);

public sealed record DeclineViewingRequest(
    string? Reason = null);

public sealed record ViewingAppointmentResponse(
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
    DateTimeOffset UpdatedAtUtc)
{
    public static ViewingAppointmentResponse FromDto(ViewingAppointmentDto dto)
    {
        ArgumentNullException.ThrowIfNull(dto);

        return new ViewingAppointmentResponse(
            Id: dto.Id,
            RoomId: dto.RoomId,
            RoomTitle: dto.RoomTitle,
            TenantId: dto.TenantId,
            LandlordId: dto.LandlordId,
            ScheduledStartUtc: dto.ScheduledStartUtc,
            ScheduledEndUtc: dto.ScheduledEndUtc,
            Note: dto.Note,
            Status: dto.Status,
            DeclineReason: dto.DeclineReason,
            CreatedAtUtc: dto.CreatedAtUtc,
            UpdatedAtUtc: dto.UpdatedAtUtc);
    }
}

public sealed record PagedViewingAppointmentsResponse(
    IReadOnlyList<ViewingAppointmentResponse> Items,
    int Page,
    int PageSize,
    int TotalCount);
