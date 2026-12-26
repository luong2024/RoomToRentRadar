using RoomToRentRadar.Application.DTOs;

namespace RoomToRentRadar.Application.Ports.Inbound;

public interface IRequestViewingUseCase
{
    Task<ViewingAppointmentDto> ExecuteAsync(RequestViewingCommand command, CancellationToken cancellationToken = default);
}

public interface IGetTenantViewingsUseCase
{
    Task<PagedResult<ViewingAppointmentDto>> ExecuteAsync(GetViewingAppointmentsQuery query, CancellationToken cancellationToken = default);
}

public interface IGetLandlordViewingsUseCase
{
    Task<PagedResult<ViewingAppointmentDto>> ExecuteAsync(GetViewingAppointmentsQuery query, CancellationToken cancellationToken = default);
}

public interface IGetViewingByIdUseCase
{
    Task<ViewingAppointmentDto> ExecuteAsync(GetViewingByIdQuery query, CancellationToken cancellationToken = default);
}

public interface IGetRoomViewingSlotsUseCase
{
    Task<IReadOnlyList<ViewingSlotDto>> ExecuteAsync(GetRoomViewingSlotsQuery query, CancellationToken cancellationToken = default);
}

public interface IGetLandlordViewingSummaryUseCase
{
    Task<LandlordViewingSummaryDto> ExecuteAsync(Guid landlordId, CancellationToken cancellationToken = default);
}

public interface IConfirmViewingUseCase
{
    Task<ViewingAppointmentDto> ExecuteAsync(ConfirmViewingCommand command, CancellationToken cancellationToken = default);
}

public interface IDeclineViewingUseCase
{
    Task<ViewingAppointmentDto> ExecuteAsync(DeclineViewingCommand command, CancellationToken cancellationToken = default);
}

public interface ICancelViewingUseCase
{
    Task<ViewingAppointmentDto> ExecuteAsync(CancelViewingCommand command, CancellationToken cancellationToken = default);
}

public interface ICancelViewingByLandlordUseCase
{
    Task<ViewingAppointmentDto> ExecuteAsync(CancelViewingByLandlordCommand command, CancellationToken cancellationToken = default);
}
