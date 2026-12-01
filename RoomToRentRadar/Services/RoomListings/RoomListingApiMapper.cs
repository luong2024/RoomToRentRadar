using RoomToRentRadar.Models.RoomListings;

namespace RoomToRentRadar.Services.RoomListings;

/// <summary>
/// Maps backend room listing API DTOs to mobile presentation models.
/// </summary>
internal static class RoomListingApiMapper
{
    public static RoomListItemModel ToModel(RoomListingApiDto dto)
    {
        var price = dto.MonthlyRent > 0 ? dto.MonthlyRent : (dto.Price ?? 0m);
        var area = dto.AreaSquareMeters > 0
            ? dto.AreaSquareMeters
            : (dto.AreaSqm ?? dto.Area ?? 0d);

        return new RoomListItemModel
        {
            Id = dto.Id,
            Title = dto.Title,
            Price = price,
            AreaSqm = area,
            Address = dto.Address,
            RoomType = !string.IsNullOrWhiteSpace(dto.RoomType) ? dto.RoomType : "private",
            District = !string.IsNullOrWhiteSpace(dto.District) ? dto.District : "Thai Nguyen City",
            DistanceToCampusKm = dto.DistanceToCampusKm,
            ThumbnailUrl = dto.ThumbnailUrl,
            IsVerified = dto.IsVerified,
            IsAvailable = dto.IsAvailable ?? true,
            Amenities = dto.Amenities is { Count: > 0 } ? dto.Amenities : [],
            CreatedAt = dto.CreatedAt ?? DateTimeOffset.UtcNow
        };
    }

    public static RoomSummaryDto ToSummaryDto(RoomListingApiDto dto)
    {
        var price = dto.MonthlyRent > 0 ? dto.MonthlyRent : (dto.Price ?? 0m);
        var area = dto.AreaSquareMeters > 0
            ? dto.AreaSquareMeters
            : (dto.AreaSqm ?? dto.Area ?? 0d);

        return new RoomSummaryDto(
            Id: dto.Id,
            Title: dto.Title,
            Price: price,
            Area: area,
            RoomType: dto.RoomType ?? string.Empty,
            IsVerified: dto.IsVerified,
            DistanceInKm: dto.DistanceToCampusKm,
            Address: dto.Address,
            ThumbnailUrl: dto.ThumbnailUrl,
            Amenities: dto.Amenities,
            CreatedAt: dto.CreatedAt);
    }
}
