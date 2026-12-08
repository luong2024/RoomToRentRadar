using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Ports.Contracts.Responses.Admin;

/// <summary>Matches <c>AdminUserSummaryDto</c> in <c>docs/api/openapi.yaml</c> 1:1 (UC-45).</summary>
public sealed record AdminUserSummaryDto(
    string Id,
    string Email,
    string FullName,
    UserRole Role,
    string? PhoneNumber,
    bool IsVerified,
    LandlordVerificationStatus? LandlordVerificationStatus,
    bool IsLocked,
    bool IsLockedByAdmin,
    DateTime CreatedAtUtc,
    int Version);
