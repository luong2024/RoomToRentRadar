using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Application.UseCases.Viewings;

public sealed class ConfirmViewingUseCase : IConfirmViewingUseCase
{
    private readonly IViewingAppointmentRepository _appointmentRepository;
    private readonly TimeProvider _timeProvider;

    public ConfirmViewingUseCase(
        IViewingAppointmentRepository appointmentRepository,
        TimeProvider timeProvider)
    {
        _appointmentRepository = appointmentRepository ?? throw new ArgumentNullException(nameof(appointmentRepository));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    public async Task<ViewingAppointmentDto> ExecuteAsync(
        ConfirmViewingCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (string.IsNullOrWhiteSpace(command.AppointmentId))
        {
            throw new ViewingValidationException("AppointmentId is required.");
        }

        var appointment = await _appointmentRepository.GetByIdAsync(command.AppointmentId.Trim(), cancellationToken);
        if (appointment is null)
        {
            throw new NotFoundException($"Viewing appointment '{command.AppointmentId}' was not found.");
        }

        // Validate landlord ownership, Pending status, and future schedule before querying overlaps.
        appointment.Confirm(command.LandlordId, _timeProvider.GetUtcNow());

        var confirmedInRange = await _appointmentRepository.GetConfirmedForRoomInRangeAsync(
            appointment.RoomId,
            appointment.ScheduledStartUtc,
            appointment.ScheduledEndUtc,
            cancellationToken);

        if (confirmedInRange.Any(existing => appointment.OverlapsConfirmedSlot(existing)))
        {
            throw new ViewingSlotConflictException(
                "This time slot overlaps an existing confirmed viewing for this room.");
        }

        var updated = await _appointmentRepository.UpdateAsync(appointment, cancellationToken);
        return updated.ToDto();
    }
}
