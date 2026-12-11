using RoomToRentRadar.Ports.Contracts.Requests.Landlord;
using RoomToRentRadar.Ports.Contracts.Responses.Listings;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Landlord;

/// <summary>
/// <c>operationId: resubmitListing</c> is retired (ADR-011 Addendum 2026-12-08): it always returns
/// <c>409 INVALID_STATE_TRANSITION</c>, kept only for the API contract (UC-33, BR-LST-04).
/// </summary>
public interface IResubmitListingUseCase
{
    Task<MyListingDetailDto> ExecuteAsync(TransitionMyListingCommand command, CancellationToken ct = default);
}
