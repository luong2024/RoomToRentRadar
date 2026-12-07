namespace RoomToRentRadar.Application.UseCases.RoomListings;

using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;

internal static class LandlordListingMapper
{
    public static string ResolveModerationState(Room room)
    {
        if (room.IsDisplayable)
        {
            return "Verified";
        }

        if (room.Status == RoomStatus.Pending && !room.IsVerified)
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
        Location: room.GetLocation());

    public static LandlordListingDetail ToDetail(Room room, IAdministrativeDivisionCatalog? divisionCatalog = null)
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
            ImageUrls: room.ImageUrls.ToList(),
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
            RentalRules: room.RentalRules);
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
