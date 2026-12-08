using RoomToRentRadar.Ports.Contracts.Requests.Admin;
using RoomToRentRadar.Ports.Contracts.Responses.Admin;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Admin;

public interface ILockUserUseCase
{
    Task<AdminUserDetailDto> ExecuteAsync(LockUserCommand command, CancellationToken ct = default);
}
