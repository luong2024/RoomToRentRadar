using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Application.UseCases.Viewings;

public sealed class RequestViewingUseCase : IRequestViewingUseCase
{
    private readonly IRoomReader _roomReader;
    private readonly IViewingAppointmentRepository _appointmentRepository;
    private readonly TimeProvider _timeProvider;

    public RequestViewingUseCase(
        IRoomReader roomReader,
        IViewingAppointmentRepository appointmentRepository,
        TimeProvider timeProvider)
    {
        _roomReader = roomReader ?? throw new ArgumentNullException(nameof(roomReader));
        _appointmentRepository = appointmentRepository ?? throw new ArgumentNullException(nameof(appointmentRepository));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    public async Task<ViewingAppointmentDto> ExecuteAsync(
        RequestViewingCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (string.IsNullOrWhiteSpace(command.RoomId))
        {
            throw new ViewingValidationException("RoomId is required.");
        }

        var room = await _roomReader.GetByIdAsync(command.RoomId.Trim(), cancellationToken);
        if (room is null)
        {
            throw new NotFoundException($"Room '{command.RoomId}' was not found.");
        }

        if (!room.IsDisplayable)
        {
            throw new ViewingValidationException("This room is currently not available for viewing.");
        }

        if (room.LandlordId is null || room.LandlordId == Guid.Empty)
        {
            throw new ViewingValidationException("This room listing does not have an assigned landlord.");
        }

        var appointment = ViewingAppointment.Create(
            roomId: room.Id,
            roomTitle: room.Title,
            tenantId: command.TenantId,
            landlordId: room.LandlordId.Value,
            scheduledStartUtc: command.ScheduledStartUtc,
            note: command.Note,
            utcNow: _timeProvider.GetUtcNow());

        var created = await _appointmentRepository.AddAsync(appointment, cancellationToken);
        return created.ToDto();
    }
}
