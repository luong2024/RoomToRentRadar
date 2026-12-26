using RoomToRentRadar.Models.Viewings;

namespace RoomToRentRadar.Services.Viewings;

public interface IViewingAppointmentService
{
    Task<ViewingActionResult> RequestViewingAsync(
        string roomId,
        DateTimeOffset scheduledStartUtc,
        string? note,
        CancellationToken cancellationToken = default);

    Task<ViewingListResult> GetTenantViewingsAsync(
        ViewingAppointmentStatus? status = null,
        int page = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default);

    Task<ViewingListResult> GetTenantViewingsAsync(
        ViewingAppointmentStatus? status,
        string? roomId,
        int page = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default) =>
        GetTenantViewingsAsync(status, page, pageSize, cancellationToken);

    Task<ViewingListResult> GetLandlordViewingsAsync(
        ViewingAppointmentStatus? status = null,
        int page = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default);

    Task<ViewingListResult> GetLandlordViewingsAsync(
        ViewingAppointmentStatus? status,
        string? roomId,
        int page = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default) =>
        GetLandlordViewingsAsync(status, page, pageSize, cancellationToken);

    Task<LandlordViewingSummary?> GetLandlordSummaryAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<LandlordViewingSummary?>(null);

    Task<IReadOnlyList<ViewingSlotItem>> GetRoomSlotsAsync(
        string roomId,
        DateOnly date,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<ViewingSlotItem>>(Array.Empty<ViewingSlotItem>());

    Task<ViewingActionResult> ConfirmViewingAsync(
        string appointmentId,
        CancellationToken cancellationToken = default);

    Task<ViewingActionResult> DeclineViewingAsync(
        string appointmentId,
        string? reason,
        CancellationToken cancellationToken = default);

    Task<ViewingActionResult> CancelViewingAsync(
        string appointmentId,
        CancellationToken cancellationToken = default);

    Task<ViewingActionResult> CancelViewingByLandlordAsync(
        string appointmentId,
        string reason,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(ViewingActionResult.Failure("Landlord cancellation is not available."));
}
