namespace RoomToRentRadar.Infrastructure.Reviews;

public interface IRoomReviewRepository
{
    Task<IReadOnlyList<RoomReviewSummary>> GetSummariesAsync(IReadOnlyList<int> roomIds, CancellationToken cancellationToken);

    Task<RoomReviewSummary> SaveAsync(
        int roomId, int userId, int stars, CancellationToken cancellationToken, string? comment = null);

    Task<RoomReviewComment?> GetLatestCommentAsync(int roomId, CancellationToken cancellationToken);
}

public sealed record RoomReviewSummary(int RoomId, double Average, int Count);
public sealed record RoomReviewComment(int Stars, string Comment);
