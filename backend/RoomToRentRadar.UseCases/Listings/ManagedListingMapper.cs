using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Shared.Listings;

namespace RoomToRentRadar.UseCases.Listings;

internal static class ManagedListingMapper
{
    internal static ManagedListingDto ToManaged(Listing listing) => new(
        listing.Id,
        listing.Title,
        listing.Description,
        listing.Price,
        listing.Deposit,
        listing.AreaM2,
        listing.RoomType,
        listing.Bedrooms,
        listing.Address,
        listing.Lat,
        listing.Lng,
        listing.Status,
        listing.CreatedAt,
        listing.UpdatedAt,
        listing.Amenities
            .OrderBy(amenity => amenity.SortOrder)
            .ThenBy(amenity => amenity.Id)
            .Select(amenity => amenity.Code)
            .ToList(),
        listing.Rules
            .OrderBy(rule => rule.SortOrder)
            .ThenBy(rule => rule.Id)
            .Select(rule => rule.Text)
            .ToList(),
        listing.LandlordName,
        listing.Photos
            .OrderByDescending(photo => photo.IsCover)
            .ThenBy(photo => photo.SortOrder)
            .ThenBy(photo => photo.Id)
            .Select(photo => new ListingPhotoDto(
                photo.Id,
                photo.ListingId,
                photo.Url,
                photo.ThumbUrl,
                photo.Width,
                photo.Height,
                photo.Kind,
                photo.Alt,
                photo.SortOrder,
                photo.IsCover))
            .ToList(),
        listing.HouseRules is null
            ? null
            : new HouseRulesDto(
                listing.HouseRules.QuietHours,
                listing.HouseRules.GuestPolicy,
                listing.HouseRules.CookingRules,
                listing.HouseRules.ParkingRules,
                listing.HouseRules.Version,
                listing.HouseRules.UpdatedAt));
}
