using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Ports.Contracts.Responses.Admin;

namespace RoomToRentRadar.Application.Mappers;

internal static class AdminUserMapper
{
    public static PendingLandlordDto ToPendingLandlordDto(User user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return new PendingLandlordDto(
            Id: user.Id,
            FullName: user.FullName,
            Email: user.Email.Value,
            PhoneNumber: user.PhoneNumber ?? string.Empty,
            CreatedAtUtc: user.CreatedAtUtc,
            Version: user.Version);
    }

    public static AdminUserSummaryDto ToSummaryDto(User user, DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(user);

        return new AdminUserSummaryDto(
            Id: user.Id,
            Email: user.Email.Value,
            FullName: user.FullName,
            Role: user.Role,
            PhoneNumber: user.PhoneNumber,
            IsVerified: user.IsVerified,
            LandlordVerificationStatus: user.LandlordVerificationStatus,
            IsLocked: user.IsLockedOut(utcNow),
            IsLockedByAdmin: user.IsLockedByAdmin,
            CreatedAtUtc: user.CreatedAtUtc,
            Version: user.Version);
    }

    public static AdminUserDetailDto ToDetailDto(User user, DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(user);

        return new AdminUserDetailDto(
            Id: user.Id,
            Email: user.Email.Value,
            FullName: user.FullName,
            Role: user.Role,
            AuthProvider: user.AuthProvider,
            PhoneNumber: user.PhoneNumber,
            StudentCode: user.StudentCode,
            IsVerified: user.IsVerified,
            LandlordVerificationStatus: user.LandlordVerificationStatus,
            LandlordRejectionReason: user.LandlordRejectionReason,
            IsLocked: user.IsLockedOut(utcNow),
            IsLockedByAdmin: user.IsLockedByAdmin,
            AdminLockReason: user.AdminLockReason,
            AdminLockedAtUtc: user.AdminLockedAtUtc,
            LockoutEndUtc: user.LockoutEndUtc,
            FailedLoginCount: user.FailedLoginCount,
            PreferredLanguage: user.PreferredLanguage,
            CreatedAtUtc: user.CreatedAtUtc,
            UpdatedAtUtc: user.UpdatedAtUtc,
            Version: user.Version);
    }
}
