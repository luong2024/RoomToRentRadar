using System.Text.Json.Serialization;

namespace RoomToRentRadar.Models.RoomGallery;

public sealed class RoomGalleryApiDto
{
    [JsonPropertyName("roomId")]
    public string RoomId { get; set; } = string.Empty;

    [JsonPropertyName("totalCount")]
    public int TotalCount { get; set; }

    [JsonPropertyName("hasPhotos")]
    public bool HasPhotos { get; set; }

    [JsonPropertyName("has360Photos")]
    public bool Has360Photos { get; set; }

    [JsonPropertyName("photos")]
    public List<RoomPhotoApiDto> Photos { get; set; } = [];
}

public sealed class RoomPhotoApiDto
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("roomId")]
    public string RoomId { get; set; } = string.Empty;

    [JsonPropertyName("url")]
    public string Url { get; set; } = string.Empty;

    [JsonPropertyName("thumbnailUrl")]
    public string ThumbnailUrl { get; set; } = string.Empty;

    [JsonPropertyName("is360")]
    public bool Is360 { get; set; }

    [JsonPropertyName("isCover")]
    public bool IsCover { get; set; }

    [JsonPropertyName("displayOrder")]
    public int DisplayOrder { get; set; }

    [JsonPropertyName("width")]
    public int Width { get; set; }

    [JsonPropertyName("height")]
    public int Height { get; set; }

    [JsonPropertyName("sizeBytes")]
    public long SizeBytes { get; set; }

    [JsonPropertyName("contentType")]
    public string ContentType { get; set; } = string.Empty;

    [JsonPropertyName("caption")]
    public string? Caption { get; set; }

    [JsonPropertyName("uploadedAtUtc")]
    public DateTimeOffset UploadedAtUtc { get; set; }

    [JsonPropertyName("clientUploadId")]
    public string? ClientUploadId { get; set; }
}
