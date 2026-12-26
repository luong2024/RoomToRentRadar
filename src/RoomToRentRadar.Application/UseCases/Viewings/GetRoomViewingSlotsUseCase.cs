using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Common;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Application.UseCases.Viewings;

public sealed class GetRoomViewingSlotsUseCase : IGetRoomViewingSlotsUseCase
{
    public const int DefaultStartHourLocal = 8;
    public const int DefaultEndHourLocal = 20;

    private readonly IRoomReader _roomReader;
    private readonly IViewingAppointmentRepository _appointmentRepository;
    private readonly TimeProvider _timeProvider;

    public GetRoomViewingSlotsUseCase(
        IRoomReader roomReader,
        IViewingAppointmentRepository appointmentRepository,
        TimeProvider timeProvider)
    {
        _roomReader = roomReader ?? throw new ArgumentNullException(nameof(roomReader));
        _appointmentRepository = appointmentRepository ?? throw new ArgumentNullException(nameof(appointmentRepository));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    public async Task<IReadOnlyList<ViewingSlotDto>> ExecuteAsync(
        GetRoomViewingSlotsQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        if (string.IsNullOrWhiteSpace(query.RoomId))
        {
            throw new ViewingValidationException("RoomId is required.");
        }

        var roomId = query.RoomId.Trim();
        var room = await _roomReader.GetByIdAsync(roomId, cancellationToken);
        if (room is null)
        {
            throw new NotFoundException($"Room '{roomId}' was not found.");
        }

        var isRoomOwner = query.RequesterId.HasValue &&
            query.RequesterId.Value != Guid.Empty &&
            room.LandlordId == query.RequesterId.Value;

        if (!room.IsDisplayable && !isRoomOwner)
        {
            throw new ViewingValidationException("This room is currently not available for viewing.");
        }

        var utcNow = _timeProvider.GetUtcNow().ToUniversalTime();
        var todayLocal = BusinessTime.ToBusinessDate(utcNow);
        var maxDateLocal = todayLocal.AddDays(ViewingAppointment.MaxLeadDays);

        if (query.Date < todayLocal || query.Date > maxDateLocal)
        {
            throw new ViewingValidationException(
                $"Date must be between {todayLocal:yyyy-MM-dd} and {maxDateLocal:yyyy-MM-dd}.");
        }

        var dayStartLocal = new DateTimeOffset(
            query.Date.Year,
            query.Date.Month,
            query.Date.Day,
            DefaultStartHourLocal,
            0,
            0,
            BusinessTime.VietnamTimeZone.BaseUtcOffset);

        var dayEndLocal = new DateTimeOffset(
            query.Date.Year,
            query.Date.Month,
            query.Date.Day,
            DefaultEndHourLocal,
            0,
            0,
            BusinessTime.VietnamTimeZone.BaseUtcOffset);

        var confirmed = await _appointmentRepository.GetConfirmedForRoomInRangeAsync(
            roomId,
            dayStartLocal.ToUniversalTime(),
            dayEndLocal.ToUniversalTime(),
            cancellationToken);

        var slots = new List<ViewingSlotDto>(DefaultEndHourLocal - DefaultStartHourLocal);
        for (var hour = DefaultStartHourLocal; hour < DefaultEndHourLocal; hour++)
        {
            var slotStartLocal = new DateTimeOffset(
                query.Date.Year,
                query.Date.Month,
                query.Date.Day,
                hour,
                0,
                0,
                BusinessTime.VietnamTimeZone.BaseUtcOffset);
            var slotStartUtc = slotStartLocal.ToUniversalTime();
            var slotEndUtc = slotStartUtc.AddMinutes(ViewingAppointment.SlotDurationMinutes);

            var isPast = slotStartUtc <= utcNow;
            var overlapsConfirmed = confirmed.Any(c =>
                slotStartUtc < c.ScheduledEndUtc && c.ScheduledStartUtc < slotEndUtc);

            slots.Add(new ViewingSlotDto(slotStartUtc, slotEndUtc, !isPast && !overlapsConfirmed));
        }

        return slots;
    }
}
