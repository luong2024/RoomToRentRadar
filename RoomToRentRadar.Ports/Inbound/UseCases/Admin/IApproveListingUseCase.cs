using RoomToRentRadar.Ports.Contracts.Requests.Admin;
using RoomToRentRadar.Ports.Contracts.Responses.Listings;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Admin;

/// <summary>Approve: PendingReview to Available with the confirmed safety subset (UC-41, BR-LST-08).</summary>
public interface IApproveListingUseCase
{
    Task<MyListingDetailDto> ExecuteAsync(ApproveListingCommand command, CancellationToken ct = default);
}
