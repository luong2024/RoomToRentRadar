using RoomToRentRadar.Ports.Contracts.Requests.Admin;
using RoomToRentRadar.Ports.Contracts.Responses.Listings;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Admin;

/// <summary>Clear NeedsReReview after checking a material edit (UC-41 A1, BR-LST-05).</summary>
public interface IAcknowledgeListingChangesUseCase
{
    Task<MyListingDetailDto> ExecuteAsync(AcknowledgeListingChangesCommand command, CancellationToken ct = default);
}
