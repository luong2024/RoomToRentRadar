using RoomToRentRadar.Infrastructure.Api;
using RoomToRentRadar.Models.RoomGallery;

namespace RoomToRentRadar.Services.RoomGallery;

/// <summary>
/// Maps room gallery API DTOs to client presentation models and creates defensive copies for caching.
/// </summary>
internal static class RoomGalleryMapper
{
    public static RoomGalleryModel ToModel(RoomGalleryApiDto dto)
    {
        var photos = (dto.Photos ?? [])
            .Where(p => !string.IsNullOrWhiteSpace(p.Url))
            .OrderBy(p => p.DisplayOrder)
            .ThenBy(p => p.UploadedAtUtc)
            .Select(p =>
            {
                var rawUrl = p.Url.Trim();
                var resolvedUrl = MediaUrlResolver.ResolveImageUrl(rawUrl) ?? rawUrl;
                var rawThumb = string.IsNullOrWhiteSpace(p.ThumbnailUrl) ? rawUrl : p.ThumbnailUrl;
                var resolvedThumb = MediaUrlResolver.ResolveImageUrl(rawThumb) ?? resolvedUrl;
                return new RoomPhotoModel
                {
                    Id = p.Id,
                    RoomId = string.IsNullOrWhiteSpace(p.RoomId) ? dto.RoomId : p.RoomId,
                    Url = resolvedUrl,
                    RawUrl = rawUrl,
                    ThumbnailUrl = resolvedThumb,
                    Is360 = p.Is360,
                    IsCover = p.IsCover,
                    DisplayOrder = p.DisplayOrder,
                    Width = p.Width,
                    Height = p.Height,
                    Caption = string.IsNullOrWhiteSpace(p.Caption) ? null : p.Caption.Trim(),
                    UploadedAtUtc = p.UploadedAtUtc,
                    ClientUploadId = string.IsNullOrWhiteSpace(p.ClientUploadId) ? null : p.ClientUploadId.Trim()
                };
            })
            .ToList();

        return new RoomGalleryModel
        {
            RoomId = dto.RoomId,
            TotalCount = photos.Count,
            HasPhotos = photos.Count > 0,
            Has360Photos = photos.Any(p => p.Is360),
            Photos = photos
        };
    }

    public static RoomGalleryModel Clone(RoomGalleryModel source)
    {
        var clonedPhotos = source.Photos.Select(p => new RoomPhotoModel
        {
            Id = p.Id,
            RoomId = p.RoomId,
            Url = p.Url,
            RawUrl = p.RawUrl,
            ThumbnailUrl = p.ThumbnailUrl,
            Is360 = p.Is360,
            IsCover = p.IsCover,
            DisplayOrder = p.DisplayOrder,
            Width = p.Width,
            Height = p.Height,
            Caption = p.Caption,
            UploadedAtUtc = p.UploadedAtUtc,
            ClientUploadId = p.ClientUploadId
        }).ToList();

        return new RoomGalleryModel
        {
            RoomId = source.RoomId,
            TotalCount = clonedPhotos.Count,
            HasPhotos = clonedPhotos.Count > 0,
            Has360Photos = clonedPhotos.Any(p => p.Is360),
            Photos = clonedPhotos
        };
    }
}
