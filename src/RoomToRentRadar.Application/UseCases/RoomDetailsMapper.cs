using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Application.UseCases;

public sealed class RoomDetailsMapper
{
    public RoomDetailsDto ToDetails(Room room, bool isUserVerified)
    {
        var isAvailable = room.Status == RoomStatus.Available;
        var location = room.IsDisplayable ? room.GetLocation() : null;

        return new RoomDetailsDto
        {
            Id = room.Id,
            Title = room.Title,
            Description = room.Description,
            Price = room.Price,
            FormattedPrice = $"{room.Price:N0} VNĐ",
            Deposit = room.Deposit,
            FormattedDeposit = $"{room.Deposit:N0} VNĐ",
            Area = room.Area,
            FormattedArea = $"{room.Area} m²",
            Address = isAvailable ? room.Address : string.Empty,
            ThumbnailUrl = isAvailable ? room.ThumbnailUrl : null,
            ImageUrls = isAvailable ? room.ImageUrls ?? [] : [],
            RoomType = room.RoomType,
            Bedrooms = room.Bedrooms,
            Bathrooms = room.Bathrooms,
            Amenities = room.Amenities ?? [],
            HouseRules = room.HouseRules ?? [],
            LandlordPhone = isAvailable
                ? (isUserVerified ? room.LandlordPhone : "*** (Yêu cầu xác thực để xem)")
                : string.Empty,
            LastUpdatedDate = room.LastUpdatedDate,
            Latitude = location?.Latitude,
            Longitude = location?.Longitude,
            IsVerified = room.IsVerified,
            Status = room.Status.ToString(),
            IsAvailable = isAvailable,
            UnavailableMessage = isAvailable ? null : "Phòng này hiện không khả dụng."
        };
    }

    public SimilarRoomDto ToSimilarRoom(Room room) =>
        new SimilarRoomDto
        {
            Id = room.Id,
            Title = room.Title,
            Price = room.Price,
            FormattedPrice = $"{room.Price:N0} VNĐ",
            Area = room.Area,
            FormattedArea = $"{room.Area} m²",
            Address = room.Address,
            ThumbnailUrl = room.ThumbnailUrl,
            RoomType = room.RoomType,
            IsVerified = room.IsVerified
        };
}
