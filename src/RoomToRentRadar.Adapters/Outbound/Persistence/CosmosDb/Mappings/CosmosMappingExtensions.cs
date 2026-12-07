namespace RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Mappings;

using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.ValueObjects;
using ListingRoomStatus = RoomToRentRadar.Domain.Enums.RoomStatus;

public static class CosmosMappingExtensions
{
    public static RoomListing ToDomain(this RoomListingDocument doc)
    {
        return new RoomListing(
            id: doc.Id,
            title: doc.Title,
            description: doc.Description,
            monthlyRent: new Money(doc.MonthlyRentAmount, doc.MonthlyRentCurrency),
            areaSquareMeters: doc.AreaSquareMeters,
            address: doc.Address,
            location: new GeoLocation(doc.Latitude, doc.Longitude),
            status: (ListingRoomStatus)doc.Status,
            verificationStatus: (VerificationStatus)doc.VerificationStatus,
            campusId: doc.CampusId,
            thumbnailUrl: doc.ThumbnailUrl,
            createdAtUtc: doc.CreatedAtUtc,
            landlordId: doc.LandlordId,
            moderatedBy: doc.ModeratedBy,
            moderatedAt: doc.ModeratedAt,
            rejectionReason: doc.RejectionReason,
            roomType: doc.RoomType,
            amenities: doc.Amenities,
            isPublished: doc.IsPublished);
    }

    public static RoomListingDocument ToDocument(this RoomListing entity)
    {
        return new RoomListingDocument
        {
            Id = entity.Id,
            CampusId = entity.CampusId,
            Title = entity.Title,
            Description = entity.Description,
            MonthlyRentAmount = entity.MonthlyRent.Amount,
            MonthlyRentCurrency = entity.MonthlyRent.Currency,
            AreaSquareMeters = entity.AreaSquareMeters,
            Address = entity.Address,
            Latitude = entity.Location.Latitude,
            Longitude = entity.Location.Longitude,
            Location = new Microsoft.Azure.Cosmos.Spatial.Point(entity.Location.Longitude, entity.Location.Latitude),
            Status = (int)entity.Status,
            VerificationStatus = (int)entity.VerificationStatus,
            IsPublished = entity.IsPublished,
            RoomType = entity.RoomType,
            Amenities = entity.Amenities?.ToList() ?? [],
            ThumbnailUrl = entity.ThumbnailUrl,
            LandlordId = entity.LandlordId,
            ModeratedBy = entity.ModeratedBy,
            ModeratedAt = entity.ModeratedAt,
            RejectionReason = entity.RejectionReason,
            CreatedAtUtc = entity.CreatedAtUtc
        };
    }

    public static Campus ToDomain(this CampusDocument doc)
    {
        return new Campus(
            id: doc.Id,
            name: doc.Name,
            code: doc.Code,
            location: new GeoLocation(doc.Latitude, doc.Longitude),
            address: doc.Address);
    }

    public static CampusDocument ToDocument(this Campus entity)
    {
        return new CampusDocument
        {
            Id = entity.Id,
            Name = entity.Name,
            Code = entity.Code,
            Latitude = entity.Location.Latitude,
            Longitude = entity.Location.Longitude,
            Address = entity.Address
        };
    }
}
