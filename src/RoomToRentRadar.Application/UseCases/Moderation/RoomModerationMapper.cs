using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Application.UseCases.Moderation;

internal sealed record LandlordModerationSnapshot(
    string? FullName,
    string? Email,
    string? PhoneNumber);

public static class RoomModerationMapper
{
    internal static PendingRoomModerationDto ToPendingDto(Room room, LandlordModerationSnapshot? landlord = null)
    {
        ArgumentNullException.ThrowIfNull(room);

        var createdAt = room.CreatedAt != default
            ? EnsureUtcOffset(room.CreatedAt)
            : DateTimeOffset.UtcNow;

        DateTimeOffset? lastUpdatedAt = room.LastUpdatedDate.HasValue
            ? EnsureUtcOffset(room.LastUpdatedDate.Value)
            : null;

        var resolvedPhone = !string.IsNullOrWhiteSpace(room.LandlordPhone)
            ? room.LandlordPhone
            : landlord?.PhoneNumber ?? string.Empty;

        var location = room.GetLocation();

        return new PendingRoomModerationDto(
            Id: room.Id,
            CampusId: room.CampusId,
            Title: room.Title,
            Description: room.Description,
            Price: room.Price,
            Deposit: room.Deposit,
            Currency: "VND",
            Area: room.Area,
            RoomType: room.RoomType,
            Address: room.Address,
            ThumbnailUrl: room.ThumbnailUrl ?? room.ImageUrls?.FirstOrDefault(),
            ImageUrls: room.ImageUrls?.ToList() ?? [],
            Amenities: room.Amenities?.ToList() ?? [],
            HouseRules: room.HouseRules?.ToList() ?? [],
            Latitude: location?.Latitude ?? room.Latitude,
            Longitude: location?.Longitude ?? room.Longitude,
            LandlordId: room.LandlordId,
            LandlordName: string.IsNullOrWhiteSpace(landlord?.FullName) ? null : landlord.FullName,
            LandlordEmail: string.IsNullOrWhiteSpace(landlord?.Email) ? null : landlord.Email,
            LandlordPhone: resolvedPhone,
            Status: room.Status.ToString(),
            ModerationStatus: room.ModerationStatus,
            CreatedAt: createdAt,
            LastUpdatedAt: lastUpdatedAt);
    }

    public static RoomModerationDecisionDto ToDecisionDto(Room room)
    {
        ArgumentNullException.ThrowIfNull(room);

        return new RoomModerationDecisionDto(
            RoomId: room.Id,
            CampusId: room.CampusId,
            Title: room.Title,
            Status: room.Status.ToString(),
            ModerationStatus: room.ModerationStatus,
            IsVerified: room.IsVerified,
            ModeratedBy: room.ModeratedBy ?? Guid.Empty,
            ModeratedAt: room.ModeratedAt ?? DateTimeOffset.UtcNow,
            RejectionReason: room.RejectionReason);
    }

    public static RemoveReportedListingResultDto ToRemovedResultDto(Room room, int resolvedReportsCount)
    {
        ArgumentNullException.ThrowIfNull(room);

        return new RemoveReportedListingResultDto(
            RoomId: room.Id,
            CampusId: room.CampusId,
            Title: room.Title,
            Status: room.Status.ToString(),
            ModerationStatus: room.ModerationStatus,
            IsVerified: room.IsVerified,
            IsPublished: room.IsPublished,
            RemovalReason: room.RemovalReason ?? string.Empty,
            RemovedByAdminId: room.RemovedByAdminId ?? room.ModeratedBy ?? Guid.Empty,
            RemovedAtUtc: room.RemovedAtUtc ?? room.ModeratedAt ?? DateTimeOffset.UtcNow,
            ResolvedReportsCount: resolvedReportsCount);
    }

    internal static AdminRoomDetailDto ToAdminDetailDto(Room room, LandlordModerationSnapshot? landlord = null)
    {
        ArgumentNullException.ThrowIfNull(room);

        var createdAt = room.CreatedAt != default
            ? EnsureUtcOffset(room.CreatedAt)
            : DateTimeOffset.UtcNow;

        DateTimeOffset? lastUpdatedAt = room.LastUpdatedDate.HasValue
            ? EnsureUtcOffset(room.LastUpdatedDate.Value)
            : null;

        var resolvedPhone = !string.IsNullOrWhiteSpace(room.LandlordPhone)
            ? room.LandlordPhone
            : landlord?.PhoneNumber ?? string.Empty;

        var location = room.GetLocation();

        return new AdminRoomDetailDto(
            Id: room.Id,
            CampusId: room.CampusId,
            Title: room.Title,
            Description: room.Description,
            Price: room.Price,
            Deposit: room.Deposit,
            Currency: "VND",
            Area: room.Area,
            RoomType: room.RoomType,
            Address: room.Address,
            ThumbnailUrl: room.ThumbnailUrl ?? room.ImageUrls?.FirstOrDefault(),
            ImageUrls: room.ImageUrls?.ToList() ?? [],
            Amenities: room.Amenities?.ToList() ?? [],
            HouseRules: room.HouseRules?.ToList() ?? [],
            Latitude: location?.Latitude ?? room.Latitude,
            Longitude: location?.Longitude ?? room.Longitude,
            LandlordId: room.LandlordId,
            LandlordName: string.IsNullOrWhiteSpace(landlord?.FullName) ? null : landlord.FullName,
            LandlordEmail: string.IsNullOrWhiteSpace(landlord?.Email) ? null : landlord.Email,
            LandlordPhone: resolvedPhone,
            Status: room.Status.ToString(),
            ModerationStatus: room.ModerationStatus,
            IsVerified: room.IsVerified,
            IsPublished: room.IsPublished,
            RequiresAdminApproval: room.RequiresAdminApproval,
            RejectionReason: room.RejectionReason,
            RemovalReason: room.RemovalReason,
            RemovedAtUtc: room.RemovedAtUtc,
            CreatedAt: createdAt,
            LastUpdatedAt: lastUpdatedAt);
    }

    private static DateTimeOffset EnsureUtcOffset(DateTime value)
    {
        var utc = value.Kind switch
        {
            DateTimeKind.Utc => value,
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
        };
        return new DateTimeOffset(utc, TimeSpan.Zero);
    }
}
