using RoomToRentRadar.Api.Models;

namespace RoomToRentRadar.Api.Repositories;

public interface IHouseRulesHistoryRepository
{
    Task<IReadOnlyList<HouseRulesDocument>> GetByListingIdAsync(
        string listingId,
        CancellationToken cancellationToken = default);

    Task AppendSnapshotAsync(
        string listingId,
        HouseRulesDocument snapshot,
        CancellationToken cancellationToken = default);
}
