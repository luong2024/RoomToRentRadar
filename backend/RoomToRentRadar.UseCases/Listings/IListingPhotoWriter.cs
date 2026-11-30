using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Ports.Models.Photos;

namespace RoomToRentRadar.UseCases.Listings;

internal interface IListingPhotoWriter
{
    Task<PhotoWriteResult> WriteAsync(
        Guid listingId,
        IReadOnlyList<PhotoUpload> files,
        int startSortOrder,
        bool hasCover,
        CancellationToken cancellationToken);

    void DeleteWritten(Guid listingId, IReadOnlyList<Guid> writtenPhotoIds);
}

internal sealed record PhotoWriteResult(
    bool Succeeded,
    IReadOnlyList<ListingPhoto> Photos,
    IReadOnlyList<Guid> WrittenPhotoIds);
