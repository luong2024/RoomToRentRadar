using RoomToRentRadar.Ports.Contracts.Responses.Rooms;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Rooms;

/// <summary>
/// Compares 2–3 rooms side by side relative to the resolved campus (US10 AC1–AC2, UC-13, BR-CPR-02).
/// </summary>
public interface ICompareRoomsUseCase
{
    Task<ComparisonDto> ExecuteAsync(
        IReadOnlyList<string> roomIds,
        string? campusId = null,
        CancellationToken ct = default);
}
