using RoomToRentRadar.Ports.Contracts.Requests.Admin;
using RoomToRentRadar.Ports.Contracts.Responses.Admin;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Admin;

public interface IUnlockUserUseCase
{
    Task<AdminUserDetailDto> ExecuteAsync(UnlockUserCommand command, CancellationToken ct = default);
}
