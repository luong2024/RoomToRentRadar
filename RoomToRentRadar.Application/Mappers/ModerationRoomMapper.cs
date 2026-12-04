using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Ports.Contracts.Responses.Admin;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.Mappers;

/// <summary>
/// Maps the moderation read model to <see cref="ModerationRoomSummaryDto"/> and reuses
/// <see cref="LandlordListingMapper"/> for the base <c>MyListingDetailDto</c> fields of
/// <see cref="ModerationRoomDto"/> (UC-41, openapi <c>getModerationRoom</c>).
/// </summary>
public static class ModerationRoomMapper
{
    public static ModerationRoomSummaryDto ToSummary(ModerationRoomRow row, IPhotoStoragePort storage)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(storage);

        return new ModerationRoomSummaryDto(
            Id: row.Id,
            Title: row.Title,
            Status: row.Status,
            NeedsReReview: row.NeedsReReview,
            CoverThumbUrl: row.CoverThumbPath is null ? null : storage.GetPublicUrl(row.CoverThumbPath),
            LandlordId: row.LandlordId,
            LandlordName: row.LandlordName,
            OpenReportCount: row.OpenReportCount,
            CreatedAtUtc: row.CreatedAtUtc,
            LastUpdatedAtUtc: row.LastUpdatedAtUtc);
    }

    public static ModerationRoomDto ToDetail(
        Room room,
        IReadOnlyList<RoomPhoto> photos,
        User landlord,
        IPhotoStoragePort storage)
    {
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(photos);
        ArgumentNullException.ThrowIfNull(landlord);
        ArgumentNullException.ThrowIfNull(storage);

        var baseDetail = LandlordListingMapper.ToDetail(room, photos, storage);

        return new ModerationRoomDto(
            Id: baseDetail.Id,
            Status: baseDetail.Status,
            StatusReason: baseDetail.StatusReason,
            NeedsReReview: baseDetail.NeedsReReview,
            IsVerified: baseDetail.IsVerified,
            IsSafetyVerified: baseDetail.IsSafetyVerified,
            Version: baseDetail.Version,
            Listing: baseDetail.Listing,
            Photos: baseDetail.Photos,
            HouseRules: baseDetail.HouseRules,
            PublishedAtUtc: baseDetail.PublishedAtUtc,
            LastUpdatedAtUtc: baseDetail.LastUpdatedAtUtc,
            CreatedAtUtc: baseDetail.CreatedAtUtc,
            Landlord: new ModerationLandlordDto(
                Id: landlord.Id,
                FullName: landlord.FullName,
                Email: landlord.Email.Value,
                PhoneNumber: landlord.PhoneNumber ?? string.Empty,
                IsVerified: landlord.IsVerified));
    }
}
