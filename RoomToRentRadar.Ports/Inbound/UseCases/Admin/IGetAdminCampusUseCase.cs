using RoomToRentRadar.Ports.Contracts.Responses.Admin;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Admin;

public interface IGetAdminCampusUseCase
{
    Task<AdminCampusDto> ExecuteAsync(string campusId, CancellationToken ct = default);
}
