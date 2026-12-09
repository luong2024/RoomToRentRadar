using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Application.UseCases.Viewings;

public sealed class DeclineViewingUseCase : IDeclineViewingUseCase
{
    private readonly IViewingAppointmentRepository _appointmentRepository;
    private readonly IRoomReader _roomReader;
    private readonly TimeProvider _timeProvider;

    public DeclineViewingUseCase(
        IViewingAppointmentRepository appointmentRepository,
        IRoomReader roomReader,
        TimeProvider timeProvider)
    {
        _appointmentRepository = appointmentRepository ?? throw new ArgumentNullException(nameof(appointmentRepository));
        _roomReader = roomReader ?? throw new ArgumentNullException(nameof(roomReader));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    public async Task<ViewingAppointmentDto> ExecuteAsync(
        DeclineViewingCommand command,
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
        appointment.Decline(command.LandlordId, command.Reason, _timeProvider.GetUtcNow());

        var updated = await _appointmentRepository.UpdateAsync(appointment, cancellationToken);
        return updated.ToDto();
    }
}
