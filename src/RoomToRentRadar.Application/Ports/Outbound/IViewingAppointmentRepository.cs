using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Application.Ports.Outbound;

/// <summary>
/// Outbound persistence port for viewing appointments (US16).
/// </summary>
public interface IViewingAppointmentRepository
{
    Task<ViewingAppointment?> GetByIdAsync(string appointmentId, CancellationToken cancellationToken = default);

    Task<ViewingAppointment?> GetByIdempotencyKeyAsync(
        Guid tenantId,
        string roomId,
        string idempotencyKey,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<ViewingAppointment?>(null);

    Task<bool> HasActiveTenantSlotAsync(
        Guid tenantId,
        string roomId,
        DateTimeOffset scheduledStartUtc,
        DateTimeOffset scheduledEndUtc,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(false);

    Task<PagedResult<ViewingAppointment>> GetByTenantIdAsync(
        Guid tenantId,
        ViewingAppointmentStatus? status,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default);

    Task<PagedResult<ViewingAppointment>> GetByTenantIdAsync(
        Guid tenantId,
        ViewingAppointmentStatus? status,
        string? roomId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default) =>
        GetByTenantIdAsync(tenantId, status, page, pageSize, cancellationToken);

    Task<PagedResult<ViewingAppointment>> GetByLandlordIdAsync(
        Guid landlordId,
        ViewingAppointmentStatus? status,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default);

    Task<PagedResult<ViewingAppointment>> GetByLandlordIdAsync(
        Guid landlordId,
        ViewingAppointmentStatus? status,
        string? roomId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default) =>
        GetByLandlordIdAsync(landlordId, status, page, pageSize, cancellationToken);

    Task<LandlordViewingSummaryDto> GetLandlordSummaryAsync(
        Guid landlordId,
        DateTimeOffset utcNow,
        DateTimeOffset todayStartUtc,
        DateTimeOffset todayEndUtc,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new LandlordViewingSummaryDto(0, 0, 0));

    Task<IReadOnlyList<ViewingAppointment>> GetConfirmedForRoomInRangeAsync(
        string roomId,
        DateTimeOffset rangeStartUtc,
        DateTimeOffset rangeEndUtc,
        CancellationToken cancellationToken = default);

    Task<ViewingAppointment> AddAsync(ViewingAppointment appointment, CancellationToken cancellationToken = default);

    Task<ViewingAppointment> UpdateAsync(ViewingAppointment appointment, CancellationToken cancellationToken = default);

    Task<ViewingAppointment> ConfirmAtomicallyAsync(ViewingAppointment appointment, CancellationToken cancellationToken = default);

    Task<int> ReassignPendingLandlordForRoomAsync(
        string roomId,
        Guid newLandlordId,
        CancellationToken cancellationToken = default);
}
