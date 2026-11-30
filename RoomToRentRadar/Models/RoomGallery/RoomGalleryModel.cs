namespace RoomToRentRadar.Models.RoomGallery;

public sealed class RoomGalleryModel
{
    public string RoomId { get; init; } = string.Empty;
    public int TotalCount { get; init; }
    public bool HasPhotos { get; init; }
    public bool Has360Photos { get; init; }
    public IReadOnlyList<RoomPhotoModel> Photos { get; init; } = [];

    public static RoomGalleryModel Empty(string roomId) => new()
    {
        RoomId = roomId,
        TotalCount = 0,
        HasPhotos = false,
        Has360Photos = false,
        Photos = []
    };
}
