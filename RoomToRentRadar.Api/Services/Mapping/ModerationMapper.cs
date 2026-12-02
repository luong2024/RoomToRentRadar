using RoomToRentRadar.Api.Models;
using RoomToRentRadar.Shared.Dtos;

namespace RoomToRentRadar.Api.Services.Mapping;

internal static class ModerationMapper
{
    public static ModerationListingItemDto ToModerationItem(ListingDocument listing, string? latestNote) => new()
    {
        ListingId = listing.Id,
        CampusId = listing.CampusId,
        Title = listing.Title,
        LandlordId = listing.Landlord.Id,
        LandlordName = listing.Landlord.Name,
        Rent = listing.Rent,
        Area = listing.Area,
        RoomType = listing.RoomType,
        Address = listing.Address,
        Status = listing.Status,
        IsVerified = listing.IsVerified,
        ModerationStatus = listing.ModerationStatus,
        PhotoCount = listing.Photos.Count,
        LatestModerationNote = latestNote,
        UpdatedAt = listing.UpdatedAt
    };

    public static ModerationAuditLogDto ToAuditDto(ModerationAuditDocument doc) => new()
    {
        Id = doc.Id,
        ListingId = doc.ListingId,
        ModeratorId = doc.ModeratorId,
        Action = doc.Action,
        PreviousModerationStatus = doc.PreviousModerationStatus,
        NewModerationStatus = doc.NewModerationStatus,
        PreviousStatus = doc.PreviousStatus,
        NewStatus = doc.NewStatus,
        Note = doc.Note,
        CreatedAt = doc.CreatedAt
    };
}
