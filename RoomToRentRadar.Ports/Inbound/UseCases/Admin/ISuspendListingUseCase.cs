using RoomToRentRadar.Ports.Contracts.Requests.Admin;
using RoomToRentRadar.Ports.Contracts.Responses.Listings;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Admin;

/// <summary>Suspend a live or unpublished listing with a reason (UC-41, UC-42).</summary>
public interface ISuspendListingUseCase
{
    Task<MyListingDetailDto> ExecuteAsync(SuspendListingCommand command, CancellationToken ct = default);
}
