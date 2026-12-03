using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Services;
using RoomToRentRadar.Ports.Contracts.Responses.Favourites;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.Mappers;

/// <summary>
/// Maps <see cref="FavouriteRoomRow"/> projections to <see cref="FavouriteDto"/> (<c>US06 AC3</c>, <c>BR-FAV-04</c>).
/// </summary>
public static class FavouriteMapper
{
    public static FavouriteDto ToDto(
        FavouriteRoomRow row,
        Campus campus,
        IPhotoStoragePort photoStorage)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(campus);
        ArgumentNullException.ThrowIfNull(photoStorage);

        var distanceKm = HaversineDistanceCalculator.CalculateDistanceKm(
            row.Latitude,
            row.Longitude,
            campus.Latitude,
            campus.Longitude);

        var roomCard = new RoomCardDto(
            Id: row.RoomId,
            Title: row.Title,
            MonthlyRentVnd: row.MonthlyRentVnd,
            AreaM2: row.AreaM2,
            RoomType: row.RoomType,
            DistanceKm: distanceKm,
            IsVerified: row.IsVerified,
            Status: row.Status,
            CoverThumbUrl: row.CoverThumbPath is null ? null : photoStorage.GetPublicUrl(row.CoverThumbPath),
            Latitude: row.Latitude,
            Longitude: row.Longitude,
            PublishedAtUtc: row.PublishedAtUtc,
            IsFavourite: true,
            Furnishing: row.Furnishing);

        return new FavouriteDto(roomCard, row.SavedAtUtc);
    }
}
