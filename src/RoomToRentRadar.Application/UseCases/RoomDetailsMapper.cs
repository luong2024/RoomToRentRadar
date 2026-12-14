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

    public RoomDetailsDto ToDetails(
        Room room,
        bool isUserAuthenticated,
        IReadOnlyList<RoomPhoto>? galleryPhotos = null)
    {
        // Public visibility and listing availability both require Room.IsDisplayable so unpublished,
        // unverified-draft, admin-rejected, or rented/pending listings never leak addresses, photos, or contact PII.
        // Note: AvailableRoomCount == 0 on a displayable listing intentionally keeps IsAvailable = true
        // (consistent with Room.IsDisplayable, Explore/Search/Map, and RequestViewingUseCase) because
        // multi-room boarding houses with 0 current vacancies may advertise an upcoming AvailableFrom date.
        var isPubliclyVisible = room.IsDisplayable;
        var isAvailable = isPubliclyVisible;
        var location = isPubliclyVisible ? room.GetLocation() : null;
        var rawPhone = room.ContactInformation?.ContactPhone ?? room.LandlordPhone;

        var imageDtos = isPubliclyVisible
            ? BuildPublicImages(room, galleryPhotos)
            : new List<ListingImageDto>();
        var standardImageUrls = isPubliclyVisible
            ? (imageDtos.Count > 0
                ? imageDtos.Where(i => !i.Is360).Select(i => i.Url).ToList()
                : room.ImageUrls ?? [])
            : [];
        var coverImage = imageDtos.FirstOrDefault(i => i.IsCoverImage && !i.Is360)
            ?? imageDtos.FirstOrDefault(i => !i.Is360);

        return new RoomDetailsDto
        {
            Id = room.Id,
            Title = room.Title,
            Description = room.Description,
            Price = room.Price,
            FormattedPrice = $"{room.Price:N0} VNĐ",
            Deposit = room.Deposit,
            FormattedDeposit = room.Deposit.HasValue ? $"{room.Deposit.Value:N0} VNĐ" : string.Empty,
            Area = room.Area,
            FormattedArea = $"{room.Area} m²",
            Address = isPubliclyVisible ? room.Address : string.Empty,
            ThumbnailUrl = isPubliclyVisible ? (room.ThumbnailUrl ?? coverImage?.ThumbnailUrl) : null,
            CoverImageId = isPubliclyVisible ? (coverImage?.Id ?? room.CoverImageId) : null,
            CoverImageUrl = isPubliclyVisible ? (coverImage?.Url ?? room.ThumbnailUrl ?? standardImageUrls.FirstOrDefault()) : null,
            ImageUrls = standardImageUrls,
            Images = imageDtos,
            RoomType = room.RoomType,
            Bedrooms = room.Bedrooms,
            Bathrooms = room.Bathrooms,
            Amenities = room.Amenities ?? [],
            HouseRules = room.HouseRules ?? [],
            LandlordId = isPubliclyVisible ? room.LandlordId : null,
            LandlordPhone = isPubliclyVisible && !string.IsNullOrWhiteSpace(rawPhone)
                ? (isUserAuthenticated ? rawPhone : "*** (Yêu cầu xác thực để xem)")
                : string.Empty,
            LastUpdatedDate = room.LastUpdatedDate,
            Latitude = location?.Latitude,
            Longitude = location?.Longitude,
            IsVerified = room.IsVerified,
            IsPublished = room.IsPublished,
            Status = room.Status.ToString(),
            IsAvailable = isAvailable,
            UnavailableMessage = isAvailable ? null : "Phòng này hiện không khả dụng.",
            AvailableRoomCount = room.AvailableRoomCount,
            MaxOccupants = room.MaxOccupants,
            AvailableFrom = room.AvailableFrom?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            RentalFees = ListingDetailDtoMapper.ToDto(room.RentalFees),
            AdministrativeAddress = isPubliclyVisible
                ? ListingDetailDtoMapper.ToDto(room.AdministrativeAddress, _divisionCatalog)
                : null,
            ContactInformation = ListingDetailDtoMapper.ToPublicMaskedDto(room.ContactInformation, isPubliclyVisible, isUserAuthenticated),
            Facilities = ListingDetailDtoMapper.ToDto(room.Facilities),
            RentalRules = ListingDetailDtoMapper.ToDto(room.RentalRules)
        };
    }

    private static List<ListingImageDto> BuildPublicImages(Room room, IReadOnlyList<RoomPhoto>? galleryPhotos)
    {
        if (galleryPhotos is not null)
        {
            return ListingDetailDtoMapper.ToImageDtos(galleryPhotos).ToList();
        }

        if (room.ImageUrls is null || room.ImageUrls.Count == 0)
        {
            return [];
        }

        var urls = room.ImageUrls
            .Where(u => !string.IsNullOrWhiteSpace(u))
            .Select(u => u.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (urls.Count == 0)
        {
            return [];
        }

        var coverIndex = !string.IsNullOrWhiteSpace(room.ThumbnailUrl)
            ? urls.FindIndex(u => string.Equals(u, room.ThumbnailUrl.Trim(), StringComparison.Ordinal))
            : 0;
        if (coverIndex < 0) coverIndex = 0;

        var items = new List<ListingImageDto>(urls.Count);
        for (var i = 0; i < urls.Count; i++)
        {
            var url = urls[i];
            items.Add(new ListingImageDto(
                Id: RoomPhoto.CreateDeterministicLegacyId(url),
                Url: url,
                ThumbnailUrl: url,
                ImageType: ListingDetailDtoMapper.StandardImageType,
                Is360: false,
                IsCoverImage: i == coverIndex,
                DisplayOrder: i));
        }

        return items;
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
