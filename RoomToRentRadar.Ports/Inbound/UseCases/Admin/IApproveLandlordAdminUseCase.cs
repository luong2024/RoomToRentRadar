using RoomToRentRadar.Ports.Contracts.Requests.Admin;
using RoomToRentRadar.Ports.Contracts.Responses.Admin;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Admin;

public interface IApproveLandlordAdminUseCase
{
    Task<AdminUserDetailDto> ExecuteAsync(ApproveLandlordAdminCommand command, CancellationToken ct = default);
}
