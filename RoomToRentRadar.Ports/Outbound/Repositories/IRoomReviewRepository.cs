using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.Ports.Contracts.Common;

namespace RoomToRentRadar.Ports.Outbound.Repositories;

/// <summary>
/// Read-model projection of a room review joined with the reviewer's display name (US16 AC2).
/// </summary>
public sealed record RoomReviewReadRow(
    string Id,
    string RoomId,
    string StudentId,
    string StudentName,
    int Rating,
    string? Comment,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    int Version);

/// <summary>
/// Persistence port for student room reviews and aggregated rating summaries (US16).
/// </summary>
public interface IRoomReviewRepository
{
    Task<RoomReview?> GetByIdAsync(string reviewId, CancellationToken ct = default);

    Task<RoomReview?> GetByRoomAndStudentAsync(string roomId, string studentId, CancellationToken ct = default);

    Task AddAsync(RoomReview review, CancellationToken ct = default);

    Task UpdateAsync(RoomReview review, CancellationToken ct = default);

    Task DeleteAsync(string reviewId, string studentId, CancellationToken ct = default);

    Task<RoomRatingSummary> GetSummaryByRoomIdAsync(string roomId, CancellationToken ct = default);

    Task<PagedResult<RoomReviewReadRow>> ListByRoomAsync(
        string roomId,
        int pageNumber,
        int pageSize,
        CancellationToken ct = default);
}
