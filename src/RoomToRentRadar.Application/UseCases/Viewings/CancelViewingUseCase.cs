using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Application.UseCases.Viewings;

public sealed class CancelViewingUseCase : ICancelViewingUseCase
{
    private readonly IViewingAppointmentRepository _appointmentRepository;
    private readonly TimeProvider _timeProvider;

    public CancelViewingUseCase(
        IViewingAppointmentRepository appointmentRepository,
        TimeProvider timeProvider)
    {
        _appointmentRepository = appointmentRepository ?? throw new ArgumentNullException(nameof(appointmentRepository));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    public async Task<ViewingAppointmentDto> ExecuteAsync(
        CancelViewingCommand command,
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

        appointment.Cancel(command.TenantId, _timeProvider.GetUtcNow());

        var updated = await _appointmentRepository.UpdateAsync(appointment, cancellationToken);
        return updated.ToDto();
    }
}
