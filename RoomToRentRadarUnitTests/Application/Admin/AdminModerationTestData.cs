using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadarUnitTests.Application.Admin;

/// <summary>Small fixtures for the T08.4 moderation use-case tests (real aggregates, valid invariants).</summary>
internal static class AdminModerationTestData
{
    public static readonly DateTime Now = new(2026, 12, 3, 10, 0, 0, DateTimeKind.Utc);

    public static User Landlord(
        string id = "landlord-1",
        bool verified = true,
        string preferredLanguage = "en",
        DateTime? lockoutEndUtc = null,
        UserRole role = UserRole.Landlord,
        bool isLockedByAdmin = false) =>
        User.Reconstitute(
            id: id,
            email: $"{id}@example.com",
            fullName: "Nguyen Van Chu",
            passwordHash: "hash",
            role: role,
            authProvider: AuthProvider.Local,
            ssoSubjectId: null,
            phoneNumber: role == UserRole.Landlord ? "0912345678" : null,
            studentCode: null,
            isVerified: verified,
            failedLoginCount: 0,
            lockoutEndUtc: lockoutEndUtc,
            createdAtUtc: Now.AddDays(-2),
            updatedAtUtc: Now.AddDays(-1),
            preferredLanguage: preferredLanguage,
            isLockedByAdmin: isLockedByAdmin,
            adminLockReason: isLockedByAdmin ? "Admin locked this account." : null,
            adminLockedAtUtc: isLockedByAdmin ? Now.AddDays(-1) : null);

    public static Room NewRoom(
        string id = "room-1",
        string landlordId = "landlord-1",
        ListingStatus status = ListingStatus.PendingReview,
        int version = 2,
        bool needsReReview = false,
        DateTime? publishedAtUtc = null,
        string? statusReason = null,
        IReadOnlyList<SafetyFeature>? safetyFeatures = null) =>
        Room.Reconstitute(
            id: id,
            landlordId: landlordId,
            title: "Phong tro gan ICTU",
            roomType: RoomType.BoardingRoom,
            monthlyRentVnd: 1_800_000L,
            depositVnd: 1_800_000L,
            areaM2: 20.0,
            addressLine: "12 Duong Z115",
            ward: "Quyet Thang",
            district: "TP. Thai Nguyen",
            latitude: 21.5851,
            longitude: 105.8066,
            status: status,
            createdAtUtc: Now.AddDays(-3),
            lastUpdatedAtUtc: Now.AddDays(-1),
            version: version,
            statusReason: statusReason,
            needsReReview: needsReReview,
            publishedAtUtc: publishedAtUtc,
            safetyFeatures: (safetyFeatures ?? new[] { SafetyFeature.Cctv, SafetyFeature.FireSafety })
                .Select(feature => new RoomSafetyFeatureEntry(feature, IsConfirmed: false)));

    public static ModerationRoomRow Row(
        string? coverThumbPath = "rooms/2026/12/room-1/thumb.jpg",
        ListingStatus status = ListingStatus.PendingReview,
        bool needsReReview = false) =>
        new(
            Id: "room-1",
            Title: "Phong tro gan ICTU",
            Status: status,
            NeedsReReview: needsReReview,
            CoverThumbPath: coverThumbPath,
            LandlordId: "landlord-1",
            LandlordName: "Nguyen Van Chu",
            OpenReportCount: 2,
            CreatedAtUtc: Now.AddDays(-3),
            LastUpdatedAtUtc: Now.AddDays(-1));
}
