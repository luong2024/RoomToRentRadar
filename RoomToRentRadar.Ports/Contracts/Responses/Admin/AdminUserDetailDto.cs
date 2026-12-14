using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Ports.Contracts.Responses.Admin;

/// <summary>
/// Matches <c>AdminUserDetailDto</c> in <c>docs/api/openapi.yaml</c> 1:1 (UC-40, UC-45).
/// Never projects PasswordHash, RefreshTokens or SsoSubjectId (GUARDRAILS 1.5.6).
/// </summary>
public sealed record AdminUserDetailDto(
    string Id,
    string Email,
    string FullName,
    UserRole Role,
    AuthProvider AuthProvider,
    string? PhoneNumber,
    string? StudentCode,
    bool IsVerified,
    LandlordVerificationStatus? LandlordVerificationStatus,
    string? LandlordRejectionReason,
    bool IsLocked,
    bool IsLockedByAdmin,
    string? AdminLockReason,
    DateTime? AdminLockedAtUtc,
    DateTime? LockoutEndUtc,
    int FailedLoginCount,
    string PreferredLanguage,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    int Version);
