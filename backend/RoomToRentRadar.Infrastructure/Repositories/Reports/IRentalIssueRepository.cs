using RoomToRentRadar.Models;

namespace RoomToRentRadar.Infrastructure.Repositories.Reports;

public interface IRentalIssueRepository
{
    Task<int?> SubmitAsync(int userId, int roomId, string reason, CancellationToken cancellationToken);
    Task<IReadOnlyList<ListingReport>> ListForUserAsync(int userId, CancellationToken cancellationToken);
}
