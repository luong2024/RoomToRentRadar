using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Responses.Payments;

namespace RoomToRentRadar.Ports.Outbound.Repositories;

public interface IPaymentOrderRepository
{
    Task<PaymentOrder?> GetByIdAsync(string id, CancellationToken ct = default);

    Task<PaymentOrder?> GetOwnedByIdAsync(string id, string payerUserId, CancellationToken ct = default);

    Task<PaymentOrder?> GetByIdempotencyAsync(string payerUserId, string idempotencyKey, CancellationToken ct = default);

    Task<PaymentOrder?> GetByLaunchTokenHashAsync(string launchTokenHash, CancellationToken ct = default);

    Task<PaymentOrder?> GetByProviderOrderRefAsync(string providerOrderRef, CancellationToken ct = default);

    Task<PaymentOrder?> GetByProviderTransactionRefAsync(string providerTransactionRef, CancellationToken ct = default);

    Task<bool> HasActiveOrderForRoomAsync(string roomId, string? excludePaymentOrderId, CancellationToken ct = default);

    Task<bool> HasActiveOrderForPayerAsync(string payerUserId, CancellationToken ct = default);

    Task AddAsync(PaymentOrder order, CancellationToken ct = default);

    Task UpdateAsync(PaymentOrder order, CancellationToken ct = default);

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

    Task<IReadOnlyList<PaymentOrder>> ListActiveAsync(
        int maxCount,
        PaymentReconciliationCursor? after = null,
        PaymentProvider? provider = null,
        CancellationToken ct = default);
}
