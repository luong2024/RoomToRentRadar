using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Application.UseCases.Viewings;

public sealed class ConfirmViewingUseCase : IConfirmViewingUseCase
{
    private readonly IViewingAppointmentRepository _appointmentRepository;
    private readonly IRoomReader _roomReader;
    private readonly TimeProvider _timeProvider;
    private readonly ViewingAppointmentEnricher _enricher;

    public ConfirmViewingUseCase(
        IViewingAppointmentRepository appointmentRepository,
        IRoomReader roomReader,
        TimeProvider timeProvider,
        ViewingAppointmentEnricher? enricher = null)
    {
        _appointmentRepository = appointmentRepository ?? throw new ArgumentNullException(nameof(appointmentRepository));
        _roomReader = roomReader ?? throw new ArgumentNullException(nameof(roomReader));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _enricher = enricher ?? new ViewingAppointmentEnricher(roomReader);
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

        var room = await _roomReader.GetByIdAsync(appointment.RoomId, cancellationToken);
        if (room is null)
        {
            throw new NotFoundException($"Room '{appointment.RoomId}' was not found.");
        }

        if (room.LandlordId is null || room.LandlordId == Guid.Empty || room.LandlordId.Value != command.LandlordId)
        {
            throw new ViewingAccessForbiddenException(
                "Only the current landlord who owns this room listing can manage its viewing requests.");
        }

        appointment.SyncLandlordOwner(room.LandlordId.Value);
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

        var updated = await _appointmentRepository.ConfirmAtomicallyAsync(appointment, cancellationToken);
        return await _enricher.EnrichAsync(updated, cancellationToken);
    }
}
