using RoomToRentRadar.Ports.Contracts.Responses.Admin;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Admin;

/// <summary>Returns the full listing plus landlord block for review (UC-41, SCR-ADM-02).</summary>
public interface IGetModerationRoomUseCase
{
    Task<ModerationRoomDto> ExecuteAsync(string roomId, CancellationToken ct = default);
}
