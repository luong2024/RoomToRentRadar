using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Ports.Outbound.Repositories;

/// <summary>
/// One row of the Admin moderation queue projection (ADR-006 read model); no domain behaviour.
/// <see cref="CoverThumbPath"/> is a storage key that the use case turns into a public URL.
/// </summary>
public sealed record ModerationRoomRow(
    string Id,
    string Title,
    ListingStatus Status,
    bool NeedsReReview,
    string? CoverThumbPath,
    string LandlordId,
    string LandlordName,
    int OpenReportCount,
    DateTime CreatedAtUtc,
    DateTime LastUpdatedAtUtc);

/// <summary>One page of moderation rows plus the unpaged total for the same queue filter.</summary>
public sealed record PagedModerationRoomRows(
    IReadOnlyList<ModerationRoomRow> Items,
    int TotalCount,
    int PageNumber,
    int PageSize);

/// <summary>CQRS read port for the Admin moderation queues (UC-41, BR-LST-04..05).</summary>
public interface IModerationRoomReadRepository
{
    Task<PagedModerationRoomRows> ListQueueAsync(ModerationQueue queue, int pageNumber, int pageSize, CancellationToken ct = default);
}
