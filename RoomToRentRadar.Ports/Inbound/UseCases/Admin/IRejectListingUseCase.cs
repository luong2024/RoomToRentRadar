using RoomToRentRadar.Ports.Contracts.Requests.Admin;
using RoomToRentRadar.Ports.Contracts.Responses.Listings;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Admin;

/// <summary>Reject a pending listing with a reason and notify the landlord (UC-41).</summary>
public interface IRejectListingUseCase
{
    Task<MyListingDetailDto> ExecuteAsync(RejectListingCommand command, CancellationToken ct = default);
}
