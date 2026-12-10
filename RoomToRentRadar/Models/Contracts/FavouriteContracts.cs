using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace RoomToRentRadar.Models.Contracts;

/// <summary>
/// Request gửi lên POST /api/v1/favourites/toggle của Backend T06.1 (US06).
/// </summary>
public sealed class ToggleFavouriteRequest
{
    [JsonPropertyName("listingId")]
    public string ListingId { get; set; } = string.Empty;

    [JsonPropertyName("action")]
    public string? Action { get; set; }
}

/// <summary>
/// DTO từng phòng yêu thích trả về từ GET /api/v1/favourites của Backend T06.1.
/// </summary>
public sealed class FavouriteItemDto
{
    [JsonPropertyName("listingId")]
    public string ListingId { get; set; } = string.Empty;

    [JsonPropertyName("campusId")]
    public string CampusId { get; set; } = "ictu-main";

    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("rent")]
    public decimal Rent { get; set; }

    [JsonPropertyName("savedRent")]
    public decimal SavedRent { get; set; }

    [JsonPropertyName("area")]
    public double Area { get; set; }

    [JsonPropertyName("distanceMeters")]
    public double DistanceMeters { get; set; }

    [JsonPropertyName("roomType")]
    public string RoomType { get; set; } = "Phòng trọ";

    [JsonPropertyName("address")]
    public string Address { get; set; } = string.Empty;

    [JsonPropertyName("thumbnailUrl")]
    public string ThumbnailUrl { get; set; } = string.Empty;

    [JsonPropertyName("status")]
    public string Status { get; set; } = "Available";

    [JsonPropertyName("isAvailable")]
    public bool IsAvailable { get; set; } = true;

    [JsonPropertyName("isVerified")]
    public bool IsVerified { get; set; }

    [JsonPropertyName("has360")]
    public bool Has360 { get; set; }

    [JsonPropertyName("savedAt")]
    public DateTimeOffset SavedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// Response của POST /api/v1/favourites/toggle và DELETE /api/v1/favourites/{listingId}.
/// </summary>
public sealed class FavouriteToggleResponse
{
    [JsonPropertyName("userId")]
    public string UserId { get; set; } = string.Empty;

    [JsonPropertyName("listingId")]
    public string ListingId { get; set; } = string.Empty;

    [JsonPropertyName("isFavourited")]
    public bool IsFavourited { get; set; }

    [JsonPropertyName("actionApplied")]
    public string ActionApplied { get; set; } = string.Empty;

    [JsonPropertyName("totalFavourites")]
    public int TotalFavourites { get; set; }

    [JsonPropertyName("syncVersion")]
    public long SyncVersion { get; set; }

    [JsonPropertyName("syncedAt")]
    public DateTimeOffset SyncedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class FavouritesListResponse
{
    [JsonPropertyName("userId")]
    public string UserId { get; set; } = string.Empty;

    [JsonPropertyName("totalCount")]
    public int TotalCount { get; set; }

    [JsonPropertyName("syncVersion")]
    public long SyncVersion { get; set; }

    [JsonPropertyName("syncedAt")]
    public DateTimeOffset SyncedAt { get; set; } = DateTimeOffset.UtcNow;

    [JsonPropertyName("items")]
    public List<FavouriteItemDto> Items { get; set; } = [];
}
