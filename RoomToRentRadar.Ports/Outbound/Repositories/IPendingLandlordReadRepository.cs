namespace RoomToRentRadar.Ports.Outbound.Repositories;

/// <summary>
/// One row of the Admin pending-landlord queue projection (UC-40, BR-AUTH-03); no domain behaviour and
/// no credentials or SSO identifiers (GUARDRAILS 1.5.6).
/// </summary>
public sealed record PendingLandlordRow(
    string Id,
    string FullName,
    string Email,
    string PhoneNumber,
    DateTime CreatedAtUtc);

/// <summary>One page of pending-landlord rows plus the unpaged total for the same filter.</summary>
public sealed record PagedPendingLandlordRows(
    IReadOnlyList<PendingLandlordRow> Items,
    int TotalCount,
    int PageNumber,
    int PageSize);

/// <summary>CQRS read port for landlords awaiting approval (UC-40, BR-AUTH-03).</summary>
public interface IPendingLandlordReadRepository
{
    Task<PagedPendingLandlordRows> ListPendingAsync(int pageNumber, int pageSize, CancellationToken ct = default);
}
