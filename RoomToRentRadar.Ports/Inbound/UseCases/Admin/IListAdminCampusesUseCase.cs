using RoomToRentRadar.Ports.Contracts.Responses.Admin;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Admin;

public interface IListAdminCampusesUseCase
{
    Task<IReadOnlyList<AdminCampusDto>> ExecuteAsync(CancellationToken ct = default);
}
