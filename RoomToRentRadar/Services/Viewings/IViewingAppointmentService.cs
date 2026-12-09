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

    Task<ViewingListResult> GetLandlordViewingsAsync(
        ViewingAppointmentStatus? status = null,
        int page = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default);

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
}
