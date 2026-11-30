using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Ports.Models.Photos;
using RoomToRentRadar.Ports.Outbound.Services;
using RoomToRentRadar.Shared.Listings;

namespace RoomToRentRadar.UseCases.Listings;

/// <summary>
/// Validates, processes and stores uploaded listing photos, and compensates
/// already-written files when a later step fails.
/// </summary>
internal sealed class ListingPhotoWriter(
    IPhotoStorage photoStorage,
    IPhotoProcessor photoProcessor) : IListingPhotoWriter
{
    public async Task<PhotoWriteResult> WriteAsync(
        Guid listingId,
        IReadOnlyList<PhotoUpload> files,
        int startSortOrder,
        bool hasCover,
        CancellationToken cancellationToken)
    {
        var photos = new List<ListingPhoto>(files.Count);
        var writtenPhotoIds = new List<Guid>(files.Count);

        try
        {
            for (var index = 0; index < files.Count; index++)
            {
                var content = await ReadAsync(files[index], cancellationToken);
                if (!photoProcessor.TryProcess(content, out var processed))
                {
                    DeleteWritten(listingId, writtenPhotoIds);
                    return new PhotoWriteResult(false, [], []);
                }

                var photoId = Guid.NewGuid();
                await photoStorage.SaveAsync(
                    listingId,
                    photoId,
                    processed!.Original,
                    processed.Thumbnail,
                    cancellationToken);
                writtenPhotoIds.Add(photoId);

                photos.Add(new ListingPhoto
                {
                    Id = photoId,
                    ListingId = listingId,
                    Url = photoStorage.GetOriginalUrl(listingId, photoId),
                    ThumbUrl = photoStorage.GetThumbnailUrl(listingId, photoId),
                    Width = processed.Width,
                    Height = processed.Height,
                    Kind = ListingPhotoKind.Photo,
                    SortOrder = startSortOrder + index,
                    IsCover = !hasCover && index == 0
                });
            }
        }
        catch
        {
            DeleteWritten(listingId, writtenPhotoIds);
            throw;
        }

        return new PhotoWriteResult(true, photos, writtenPhotoIds);
    }

    public void DeleteWritten(Guid listingId, IReadOnlyList<Guid> writtenPhotoIds)
    {
        foreach (var photoId in writtenPhotoIds)
        {
            photoStorage.Delete(listingId, photoId);
        }
    }

    private static async Task<byte[]> ReadAsync(PhotoUpload file, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        await file.Content.CopyToAsync(buffer, cancellationToken);
        return buffer.ToArray();
    }
}
