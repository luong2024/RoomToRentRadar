using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadar.Application.UseCases;

public sealed class RoomListingMapper
{
    public RoomListingDto ToListing(Room room, double? latitude, double? longitude) =>
        new RoomListingDto(
            Id: room.Id,
            Title: room.Title,
            MonthlyRent: room.Price,
            Currency: "VND",
            AreaSquareMeters: room.Area,
            DistanceToCampusKm: GeoDistanceCalculator.RoundedDistanceKm(latitude, longitude, room.Latitude, room.Longitude),
            IsVerified: room.IsVerified,
            Address: room.Address,
            ThumbnailUrl: room.ThumbnailUrl,
            CampusId: room.CampusId,
            RoomType: room.RoomType,
            Amenities: room.Amenities,
            CreatedAt: room.CreatedAt != default ? new DateTimeOffset(room.CreatedAt, TimeSpan.Zero) : DateTimeOffset.UtcNow
        );

    public static RoomSummaryDto ToSummary(RoomListingDto item) =>
        new RoomSummaryDto(
            Id: item.Id,
            Title: item.Title,
            Price: item.MonthlyRent,
            Area: item.AreaSquareMeters,
            RoomType: item.RoomType,
            IsVerified: item.IsVerified,
            DistanceInKm: item.DistanceToCampusKm,
            Address: item.Address,
            ThumbnailUrl: item.ThumbnailUrl,
            Amenities: item.Amenities,
            CreatedAt: item.CreatedAt);
}
