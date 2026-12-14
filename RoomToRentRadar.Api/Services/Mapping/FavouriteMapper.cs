using RoomToRentRadar.Api.Models;
using RoomToRentRadar.Shared.Dtos;

namespace RoomToRentRadar.Api.Services.Mapping;

internal static class FavouriteMapper
{
    public static UserFavouritesDocument CreateEmptyDocument(string userId, DateTimeOffset now) => new()
    {
        Id = $"favourites-{userId}",
        UserId = userId,
        DocumentType = "Favourites",
        SyncVersion = 0,
        UpdatedAt = now,
        Items = []
    };

    public static FavouriteItemDto ToItemDto(FavouriteRecord record, ListingDocument? listing)
    {
        if (listing is null)
        {
            return new FavouriteItemDto
            {
                ListingId = record.ListingId,
                Title = "Phòng trọ không còn tồn tại",
                Rent = record.SavedRent,
                SavedRent = record.SavedRent,
                Status = "Unavailable",
                IsAvailable = false,
                IsVerified = false,
                SavedAt = record.SavedAt
            };
        }

        return new FavouriteItemDto
        {
            ListingId = record.ListingId,
            CampusId = listing.CampusId,
            Title = listing.Title,
            Rent = listing.Rent,
            SavedRent = record.SavedRent,
            Area = listing.Area,
            DistanceMeters = listing.DistanceMeters,
            RoomType = listing.RoomType,
            Address = listing.Address,
            ThumbnailUrl = listing.Photos
                .Where(p => !p.Is360)
                .OrderBy(p => p.Order)
                .Select(p => p.Url)
                .FirstOrDefault() ?? string.Empty,
            Status = listing.Status,
            IsAvailable = string.Equals(listing.Status, ListingAvailabilityStatus.Available, StringComparison.OrdinalIgnoreCase),
            Has360 = listing.Photos.Any(photo => photo.Is360),
            IsVerified = listing.IsVerified,
            SavedAt = record.SavedAt
        };
    }

    public static ToggleFavouriteResponse ToToggleResponse(
        UserFavouritesDocument doc,
        string listingId,
        bool isFavourited,
        string actionApplied,
        decimal? currentRent,
        string? currentStatus,
        FavouriteItemDto? item) => new()
        {
            UserId = doc.UserId,
            ListingId = listingId,
            IsFavourited = isFavourited,
            ActionApplied = actionApplied,
            TotalFavourites = doc.Items.Count,
            SyncVersion = doc.SyncVersion,
            SyncedAt = doc.UpdatedAt,
            CurrentRent = currentRent,
            CurrentStatus = currentStatus,
            Item = item
        };
}
