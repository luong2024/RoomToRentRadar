using RoomToRentRadar.Application.DTOs;

namespace RoomToRentRadar.Application.Ports.Inbound;

public interface IGetInspectionChecklistUseCase
{
    Task<InspectionChecklistDto> ExecuteAsync(
        GetInspectionChecklistQuery query,
        CancellationToken cancellationToken = default);
}

public interface ISaveInspectionChecklistUseCase
{
    Task<InspectionChecklistDto> ExecuteAsync(
        SaveInspectionChecklistCommand command,
        CancellationToken cancellationToken = default);
}
