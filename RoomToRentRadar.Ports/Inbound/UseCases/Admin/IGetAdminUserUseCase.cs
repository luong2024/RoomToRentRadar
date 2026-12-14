using RoomToRentRadar.Ports.Contracts.Responses.Admin;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Admin;

public interface IGetAdminUserUseCase
{
    Task<AdminUserDetailDto> ExecuteAsync(string userId, CancellationToken ct = default);
}
