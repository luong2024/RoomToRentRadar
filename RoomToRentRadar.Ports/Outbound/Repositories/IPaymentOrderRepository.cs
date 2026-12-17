using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Responses.Payments;

namespace RoomToRentRadar.Ports.Outbound.Repositories;

/// <summary>
/// Persistence and read projections for the <see cref="PaymentOrder"/> aggregate (US15, ADR-016, BR-PAY-02..15).
/// </summary>
public interface IPaymentOrderRepository
{
    Task<PaymentOrder?> GetByIdAsync(string id, CancellationToken ct = default);

    /// <summary>Ownership-scoped read (anti-IDOR, GUARDRAILS §1.5.6): returns null when the order belongs to another payer.</summary>
    Task<PaymentOrder?> GetOwnedByIdAsync(string id, string payerUserId, CancellationToken ct = default);

    Task<PaymentOrder?> GetByIdempotencyAsync(string payerUserId, string idempotencyKey, CancellationToken ct = default);

    Task<PaymentOrder?> GetByLaunchTokenHashAsync(string launchTokenHash, CancellationToken ct = default);

    Task<PaymentOrder?> GetByProviderOrderRefAsync(string providerOrderRef, CancellationToken ct = default);

    Task<PaymentOrder?> GetByProviderTransactionRefAsync(string providerTransactionRef, CancellationToken ct = default);

    Task<bool> HasActiveOrderForRoomAsync(string roomId, string? excludePaymentOrderId, CancellationToken ct = default);

    Task<bool> HasActiveOrderForPayerAsync(string payerUserId, CancellationToken ct = default);

    Task AddAsync(PaymentOrder order, CancellationToken ct = default);

    /// <summary>
    /// Persists the aggregate including owned attempts; enforces optimistic concurrency against
    /// <see cref="PaymentOrder.LoadedVersion"/> and throws <c>ConcurrencyConflictException</c> on a version race.
    /// </summary>
    Task UpdateAsync(PaymentOrder order, CancellationToken ct = default);

    /// <summary>
    /// Persists only one attempt row (launch/failure/status) without rewriting the order row or its <c>Version</c>
    /// (attempt-level terminal failure keeps the order and hold unchanged, BR-PAY-07).
    /// </summary>
    Task UpdateAttemptOnlyAsync(string paymentOrderId, PaymentAttempt attempt, CancellationToken ct = default);

    Task<PagedResult<PaymentOrderSummaryDto>> ListByPayerAsync(
        string payerUserId,
        int pageNumber,
        int pageSize,
        CancellationToken ct = default);

    Task<PagedResult<LandlordDepositReceiptDto>> ListLandlordReceiptsAsync(
        string landlordUserId,
        int pageNumber,
        int pageSize,
        CancellationToken ct = default);

    Task<PagedResult<AdminPaymentOrderSummaryDto>> ListAdminAsync(
        PaymentOrderStatus? status,
        int pageNumber,
        int pageSize,
        CancellationToken ct = default);

    /// <summary>Active (<c>Created</c>/<c>Pending</c>) orders for the reconciliation sweep, capped by <paramref name="maxCount"/>.</summary>
    Task<IReadOnlyList<PaymentOrder>> ListActiveAsync(int maxCount, CancellationToken ct = default);
}
