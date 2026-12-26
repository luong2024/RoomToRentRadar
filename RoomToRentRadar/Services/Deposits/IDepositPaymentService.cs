using RoomToRentRadar.Models.Deposits;

namespace RoomToRentRadar.Services.Deposits;

/// <summary>
/// Frontend API client abstraction for US21 / T21.1 Sandbox deposit payment endpoints.
/// Contains transport concerns only (serialization, headers, status/ProblemDetails mapping)
/// and never retries transaction creation with a new idempotency key.
/// </summary>
public interface IDepositPaymentService
{
    Task<CreateDepositResponse> CreateDepositTransactionAsync(
        string roomId,
        string idempotencyKey,
        CancellationToken cancellationToken = default);

    Task<DepositTransactionDto> GetDepositTransactionAsync(
        Guid transactionId,
        CancellationToken cancellationToken = default);

    Task<DepositNotificationsPageDto> GetNotificationsAsync(
        string? cursor, CancellationToken cancellationToken = default);

    Task<DepositHistoryPageDto> GetHistoryAsync(
        DepositHistoryCursor? cursor,
        CancellationToken cancellationToken = default);

    Task<DepositSummaryDto?> GetActiveDepositAsync(
        string roomId,
        CancellationToken cancellationToken = default);

    Task<DepositPaymentDetailsDto> GetPaymentDetailsAsync(
        Guid transactionId,
        CancellationToken cancellationToken = default);

    Task<DepositSummaryDto> CancelDepositAsync(
        Guid transactionId,
        CancellationToken cancellationToken = default);

    Task<DepositTransactionDto> ReconcilePaymentAsync(
        Guid transactionId,
        CancellationToken cancellationToken = default);
}
