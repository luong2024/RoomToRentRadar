using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Common;

namespace RoomToRentRadar.Ports.Outbound.Repositories;

/// <summary>
/// Read-only Admin query port over <see cref="User"/> accounts (UC-40, UC-45; ISP — GUARDRAILS §1.6.4).
/// </summary>
public interface IAdminUserQueryRepository
{
    /// <summary>Lists Landlord accounts with <see cref="LandlordVerificationStatus.Pending"/>, oldest first.</summary>
    Task<PagedResult<User>> ListPendingLandlordsAsync(
        int pageNumber,
        int pageSize,
        CancellationToken ct = default);

    /// <summary>Lists users matching optional search/role/status filters, newest first.</summary>
    Task<PagedResult<User>> ListUsersAsync(
        string? search,
        UserRole? role,
        string? status,
        DateTime utcNow,
        int pageNumber,
        int pageSize,
        CancellationToken ct = default);
}
