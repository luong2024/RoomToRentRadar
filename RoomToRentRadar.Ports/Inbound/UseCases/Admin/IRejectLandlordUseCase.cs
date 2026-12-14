using RoomToRentRadar.Ports.Contracts.Requests.Admin;
using RoomToRentRadar.Ports.Contracts.Responses.Admin;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Admin;

public interface IRejectLandlordUseCase
{
    Task<AdminUserDetailDto> ExecuteAsync(RejectLandlordCommand command, CancellationToken ct = default);
}
