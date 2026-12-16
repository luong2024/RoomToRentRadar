using RoomToRentRadar.Ports.Contracts.Requests.Admin;
using RoomToRentRadar.Ports.Contracts.Responses.Admin;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Admin;

public interface IUpdateAdminCampusUseCase
{
    Task<AdminCampusDto> ExecuteAsync(UpdateAdminCampusCommand command, CancellationToken ct = default);
}
