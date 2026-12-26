using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Application.UseCases.Viewings;

public sealed class GetViewingByIdUseCase : IGetViewingByIdUseCase
{
    private readonly IViewingAppointmentRepository _appointmentRepository;
    private readonly IRoomReader _roomReader;
    private readonly ViewingAppointmentEnricher _enricher;

    public GetViewingByIdUseCase(
        IViewingAppointmentRepository appointmentRepository,
        IRoomReader roomReader,
        ViewingAppointmentEnricher? enricher = null)
    {
        _appointmentRepository = appointmentRepository ?? throw new ArgumentNullException(nameof(appointmentRepository));
        _roomReader = roomReader ?? throw new ArgumentNullException(nameof(roomReader));
        _enricher = enricher ?? new ViewingAppointmentEnricher(roomReader);
    }

    public async Task<ViewingAppointmentDto> ExecuteAsync(
        GetViewingByIdQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        if (query.UserId == Guid.Empty)
        {
            throw new ViewingValidationException("UserId is required.");
        }

        if (string.IsNullOrWhiteSpace(query.AppointmentId))
        {
            throw new ViewingValidationException("AppointmentId is required.");
        }

        var appointment = await _appointmentRepository.GetByIdAsync(query.AppointmentId.Trim(), cancellationToken);
        if (appointment is null)
        {
            throw new NotFoundException($"Viewing appointment '{query.AppointmentId}' was not found.");
        }

        var isTenantOwner = appointment.TenantId == query.UserId;
        if (!isTenantOwner)
        {
            // Always verify authoritative room ownership regardless of role claim or stale snapshot on appointment.
            var room = await _roomReader.GetByIdAsync(appointment.RoomId, cancellationToken);
            if (room is null || room.LandlordId is null || room.LandlordId == Guid.Empty || room.LandlordId.Value != query.UserId)
            {
                throw new ViewingAccessForbiddenException("You do not have permission to view this appointment.");
            }
        }

        return await _enricher.EnrichAsync(appointment, cancellationToken);
    }
}
