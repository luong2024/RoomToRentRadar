using System.Globalization;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Application.UseCases;

public sealed class RoomDetailsMapper
{
    private readonly IAdministrativeDivisionCatalog? _divisionCatalog;

    // Parameterless constructor retained for legacy unit tests; DI registers RoomDetailsMapper(IAdministrativeDivisionCatalog).
    public RoomDetailsMapper()
    {
    }

    public RoomDetailsMapper(IAdministrativeDivisionCatalog divisionCatalog)
    {
        _divisionCatalog = divisionCatalog ?? throw new ArgumentNullException(nameof(divisionCatalog));
    }

    public RoomDetailsDto ToDetails(Room room, bool isUserVerified)
    {
        var isAvailable = room.Status == RoomStatus.Available;
        var location = room.IsDisplayable ? room.GetLocation() : null;
        var rawPhone = room.ContactInformation?.ContactPhone ?? room.LandlordPhone;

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
                ? (isUserVerified ? rawPhone : "*** (Yêu cầu xác thực để xem)")
                : string.Empty,
            LastUpdatedDate = room.LastUpdatedDate,
            Latitude = location?.Latitude,
            Longitude = location?.Longitude,
            IsVerified = room.IsVerified,
            Status = room.Status.ToString(),
            IsAvailable = isAvailable,
            UnavailableMessage = isAvailable ? null : "Phòng này hiện không khả dụng.",
            AvailableRoomCount = room.AvailableRoomCount,
            MaxOccupants = room.MaxOccupants,
            AvailableFrom = room.AvailableFrom?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            RentalFees = ListingDetailDtoMapper.ToDto(room.RentalFees),
            AdministrativeAddress = isAvailable
                ? ListingDetailDtoMapper.ToDto(room.AdministrativeAddress, _divisionCatalog)
                : null,
            ContactInformation = ListingDetailDtoMapper.ToPublicMaskedDto(room.ContactInformation, isAvailable, isUserVerified),
            Facilities = ListingDetailDtoMapper.ToDto(room.Facilities),
            RentalRules = ListingDetailDtoMapper.ToDto(room.RentalRules)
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
