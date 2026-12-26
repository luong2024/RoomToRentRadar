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
    private readonly ViewingAppointmentEnricher _enricher;

    public RequestViewingUseCase(
        IRoomReader roomReader,
        IViewingAppointmentRepository appointmentRepository,
        TimeProvider timeProvider,
        ViewingAppointmentEnricher? enricher = null)
    {
        _roomReader = roomReader ?? throw new ArgumentNullException(nameof(roomReader));
        _appointmentRepository = appointmentRepository ?? throw new ArgumentNullException(nameof(appointmentRepository));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _enricher = enricher ?? new ViewingAppointmentEnricher(roomReader);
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

        var roomId = command.RoomId.Trim();
        var normalizedIdempotencyKey = string.IsNullOrWhiteSpace(command.IdempotencyKey)
            ? null
            : command.IdempotencyKey.Trim();

        if (normalizedIdempotencyKey is not null)
        {
            var existing = await _appointmentRepository.GetByIdempotencyKeyAsync(
                command.TenantId,
                roomId,
                normalizedIdempotencyKey,
                cancellationToken);

            if (existing is not null)
            {
                if (!existing.MatchesRequestPayload(command.ScheduledStartUtc, command.Note))
                {
                    throw new ViewingSlotConflictException(
                        "This Idempotency-Key was already used with a different viewing request payload.");
                }

                return await _enricher.EnrichAsync(existing, cancellationToken);
            }
        }

        var room = await _roomReader.GetByIdAsync(roomId, cancellationToken);
        if (room is null)
        {
            throw new NotFoundException($"Room '{roomId}' was not found.");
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
            utcNow: _timeProvider.GetUtcNow(),
            idempotencyKey: normalizedIdempotencyKey);

        var confirmedInRange = await _appointmentRepository.GetConfirmedForRoomInRangeAsync(
            room.Id,
            appointment.ScheduledStartUtc,
            appointment.ScheduledEndUtc,
            cancellationToken);

        if (confirmedInRange.Any(existing => appointment.OverlapsConfirmedSlot(existing)))
        {
            throw new ViewingSlotConflictException(
                "This time slot is already booked by another confirmed viewing. Please choose a different time.");
        }

        var hasDuplicateOpenRequest = await _appointmentRepository.HasActiveTenantSlotAsync(
            command.TenantId,
            room.Id,
            appointment.ScheduledStartUtc,
            appointment.ScheduledEndUtc,
            cancellationToken);

        if (hasDuplicateOpenRequest)
        {
            throw new ViewingSlotConflictException(
                "You already have an active viewing request for this room at an overlapping time.");
        }

        var created = await _appointmentRepository.AddAsync(appointment, cancellationToken);
        return await _enricher.EnrichAsync(created, cancellationToken);
    }
}
