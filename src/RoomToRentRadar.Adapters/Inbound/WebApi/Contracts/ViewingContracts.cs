using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Adapters.Inbound.WebApi.Contracts;

public sealed record RequestViewingRequest(
    DateTimeOffset ScheduledStartUtc,
    string? Note = null);

public sealed record DeclineViewingRequest(
    string? Reason = null);

public sealed record CancelViewingByLandlordRequest(
    string Reason);

public sealed record ViewingSlotResponse(
    DateTimeOffset StartUtc,
    DateTimeOffset EndUtc,
    bool IsAvailable);

public sealed record LandlordViewingSummaryResponse(
    int PendingCount,
    int ConfirmedTodayCount,
    int UpcomingCount);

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
    string? LandlordPhone = null)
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
            UpdatedAtUtc: dto.UpdatedAtUtc,
            CancelledByRole: dto.CancelledByRole,
            CancellationReason: dto.CancellationReason,
            ConfirmedAtUtc: dto.ConfirmedAtUtc,
            DeclinedAtUtc: dto.DeclinedAtUtc,
            CancelledAtUtc: dto.CancelledAtUtc,
            RoomAddress: dto.RoomAddress,
            RoomThumbnailUrl: dto.RoomThumbnailUrl,
            RoomPrice: dto.RoomPrice,
            TenantDisplayName: dto.TenantDisplayName,
            TenantAvatarUrl: dto.TenantAvatarUrl,
            TenantPhone: dto.TenantPhone,
            LandlordDisplayName: dto.LandlordDisplayName,
            LandlordAvatarUrl: dto.LandlordAvatarUrl,
            LandlordPhone: dto.LandlordPhone);
    }
}

public sealed record PagedViewingAppointmentsResponse(
    IReadOnlyList<ViewingAppointmentResponse> Items,
    int Page,
    int PageSize,
    int TotalCount);
