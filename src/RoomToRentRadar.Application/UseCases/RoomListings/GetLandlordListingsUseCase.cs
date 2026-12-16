namespace RoomToRentRadar.Application.UseCases.RoomListings;

using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;

internal static class LandlordListingMapper
{
    public static string ResolveModerationState(Room room)
    {
        if (room.ModerationStatus == ModerationStatus.Removed)
        {
            return "Removed";
        }

        if (room.ModerationStatus == ModerationStatus.Rejected)
        {
            return "Rejected";
        }

        if (room.ModerationStatus == ModerationStatus.Unpublished)
        {
            return "Unpublished";
        }

        if (room.IsDisplayable)
        {
            return room.IsVerified ? "Verified" : "Published";
        }

        if (room.Status == RoomToRentRadar.Domain.Entities.RoomStatus.Pending && !room.IsVerified)
        {
            return "PendingReview";
        }

        return room.Status.ToString();
    }

    public static LandlordListingSummary ToSummary(Room room) => new(
        ListingId: room.Id,
        Title: room.Title,
        Address: room.Address,
        MonthlyRentVnd: room.Price,
        DepositVnd: room.Deposit ?? 0m,
        AreaM2: room.Area,
        RoomType: room.RoomType,
        Status: room.Status.ToString(),
        ModerationState: ResolveModerationState(room),
        IsVerified: room.IsVerified,
        IsPubliclyVisible: room.IsDisplayable,
        ThumbnailUrl: room.ThumbnailUrl ?? room.ImageUrls.FirstOrDefault(),
        PhotoCount: room.ImageUrls.Count,
        CreatedAtUtc: room.CreatedAt,
        LastUpdatedUtc: room.LastUpdatedDate,
        Location: room.GetLocation(),
        CanPublish: !room.IsDisplayable &&
                    !room.IsVerified &&
                    room.ModerationStatus != ModerationStatus.Rejected &&
                    !room.RequiresAdminApproval);

    public static LandlordListingDetail ToDetail(
        Room room,
        IAdministrativeDivisionCatalog? divisionCatalog = null,
        IReadOnlyList<RoomPhoto>? galleryPhotos = null)
    {
        AdministrativeAddressDetail? adminAddressDetail = null;
        if (room.AdministrativeAddress is { } admin)
        {
            var provinceName = string.Empty;
            var wardName = string.Empty;
            if (divisionCatalog is not null &&
                divisionCatalog.TryResolve(admin.ProvinceCode, admin.WardCode, out var resolved))
            {
                provinceName = resolved.ProvinceName;
                wardName = resolved.WardName;
            }

            adminAddressDetail = new AdministrativeAddressDetail(
                admin.ProvinceCode,
                provinceName,
                admin.WardCode,
                wardName,
                admin.StreetAddress);
        }

        var imageDtos = BuildListingImages(room, galleryPhotos);
        var standardImageUrls = imageDtos.Count > 0
            ? imageDtos.Where(i => !i.Is360).Select(i => i.Url).ToList()
            : room.ImageUrls.ToList();
        var coverImage = imageDtos.FirstOrDefault(i => i.IsCoverImage && !i.Is360)
            ?? imageDtos.FirstOrDefault(i => !i.Is360);

        return new(
            ListingId: room.Id,
            Title: room.Title,
            Address: room.Address,
            MonthlyRentVnd: room.Price,
            DepositVnd: room.Deposit ?? 0m,
            AreaM2: room.Area,
            RoomType: room.RoomType,
            Description: room.Description,
            Status: room.Status.ToString(),
            ModerationState: ResolveModerationState(room),
            IsVerified: room.IsVerified,
            IsPubliclyVisible: room.IsDisplayable,
            ImageUrls: standardImageUrls,
            CreatedAtUtc: room.CreatedAt,
            LastUpdatedUtc: room.LastUpdatedDate,
            Location: room.GetLocation(),
            AvailableRoomCount: room.AvailableRoomCount,
            MaxOccupants: room.MaxOccupants,
            AvailableFrom: room.AvailableFrom,
            RentalFees: room.RentalFees,
            AdministrativeAddress: adminAddressDetail,
            ContactInformation: room.ContactInformation,
            Amenities: room.Amenities.ToList(),
            Facilities: room.Facilities,
            RentalRules: room.RentalRules,
            CoverImageId: coverImage?.Id ?? room.CoverImageId,
            CoverImageUrl: coverImage?.Url ?? room.ThumbnailUrl ?? standardImageUrls.FirstOrDefault(),
            Images: imageDtos);
    }

    private static IReadOnlyList<ListingImageDto> BuildListingImages(Room room, IReadOnlyList<RoomPhoto>? galleryPhotos)
    {
        if (galleryPhotos is not null)
        {
            return ListingDetailDtoMapper.ToImageDtos(galleryPhotos);
        }

        if (room.ImageUrls is null || room.ImageUrls.Count == 0)
        {
            return Array.Empty<ListingImageDto>();
        }

        var urls = room.ImageUrls
            .Where(u => !string.IsNullOrWhiteSpace(u))
            .Select(u => u.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (urls.Count == 0)
        {
            return Array.Empty<ListingImageDto>();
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
}

public sealed class GetLandlordListingsUseCase : IGetLandlordListingsUseCase
{
    private readonly ILandlordRoomReader _landlordRoomReader;

    public GetLandlordListingsUseCase(ILandlordRoomReader landlordRoomReader)
    {
        _landlordRoomReader = landlordRoomReader ?? throw new ArgumentNullException(nameof(landlordRoomReader));
    }

    public async Task<IReadOnlyList<LandlordListingSummary>> ExecuteAsync(Guid ownerId, CancellationToken cancellationToken = default)
    {
        if (ownerId == Guid.Empty)
        {
            throw new RequestValidationException("ownerId", "A valid landlord identity is required.");
        }

        var rooms = await _landlordRoomReader.GetByLandlordIdAsync(ownerId, cancellationToken);
        return rooms
            .Where(room => room.LandlordId == ownerId)
            .OrderByDescending(room => room.LastUpdatedDate ?? room.CreatedAt)
            .ThenByDescending(room => room.CreatedAt)
            .ThenBy(room => room.Id, StringComparer.Ordinal)
            .Select(LandlordListingMapper.ToSummary)
            .ToList();
    }
}
