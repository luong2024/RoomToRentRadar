using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Common;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Application.UseCases.Viewings;

public sealed class GetLandlordViewingSummaryUseCase : IGetLandlordViewingSummaryUseCase
{
    private readonly IViewingAppointmentRepository _appointmentRepository;
    private readonly TimeProvider _timeProvider;

    public GetLandlordViewingSummaryUseCase(
        IViewingAppointmentRepository appointmentRepository,
        TimeProvider timeProvider)
    {
        _appointmentRepository = appointmentRepository ?? throw new ArgumentNullException(nameof(appointmentRepository));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    public async Task<LandlordViewingSummaryDto> ExecuteAsync(
        Guid landlordId,
        CancellationToken cancellationToken = default)
    {
        if (landlordId == Guid.Empty)
        {
            throw new ViewingValidationException("LandlordId is required.");
        }

        var utcNow = _timeProvider.GetUtcNow().ToUniversalTime();
        var todayLocal = BusinessTime.ToBusinessDate(utcNow);
        var todayStartLocal = new DateTimeOffset(
            todayLocal.Year,
            todayLocal.Month,
            todayLocal.Day,
            0,
            0,
            0,
            BusinessTime.VietnamTimeZone.BaseUtcOffset);

        var todayStartUtc = todayStartLocal.ToUniversalTime();
        var todayEndUtc = todayStartLocal.AddDays(1).ToUniversalTime();

        return await _appointmentRepository.GetLandlordSummaryAsync(
            landlordId,
            utcNow,
            todayStartUtc,
            todayEndUtc,
            cancellationToken);
    }
}
