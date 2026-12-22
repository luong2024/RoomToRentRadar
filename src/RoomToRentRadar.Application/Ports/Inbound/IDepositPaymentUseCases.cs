using RoomToRentRadar.Application.DTOs;

namespace RoomToRentRadar.Application.Ports.Inbound;

public interface ICreateDepositTransactionUseCase
{
    Task<CreateDepositTransactionResult> ExecuteAsync(
        CreateDepositTransactionCommand command,
        CancellationToken cancellationToken = default);
}

public interface IGetDepositTransactionUseCase
{
    Task<DepositTransactionDto> ExecuteAsync(
        GetDepositTransactionQuery query,
        CancellationToken cancellationToken = default);
}

public interface IGetDepositPaymentDetailsUseCase
{
    Task<DepositPaymentDetailsDto> ExecuteAsync(
        Guid transactionId, Guid studentId, CancellationToken cancellationToken = default);
}

public interface IDepositLookupUseCase
{
    Task<DepositNotificationPage> GetNotificationsAsync(
        Guid recipientId, int pageSize, string? before, CancellationToken cancellationToken = default);

    Task<DepositHistoryPage> GetHistoryAsync(
        Guid studentId, int pageSize, DateTimeOffset? beforeCreatedAtUtc,
        Guid? beforeTransactionId, CancellationToken cancellationToken = default);

    Task<DepositTransactionDto?> GetActiveAsync(
        Guid studentId, string? roomId, CancellationToken cancellationToken = default);
}

public interface IProcessDepositWebhookUseCase
{
    Task<ProcessDepositWebhookResult> ExecuteAsync(
        ProcessDepositWebhookCommand command,
        CancellationToken cancellationToken = default);
}

public interface ICancelDepositTransactionUseCase
{
    Task<DepositTransactionDto> ExecuteAsync(
        Guid transactionId, Guid studentId, CancellationToken cancellationToken = default);
}

public interface IReconcileDepositTransactionUseCase
{
    Task<DepositTransactionDto> ExecuteAsync(
        ReconcileDepositTransactionCommand command,
        CancellationToken cancellationToken = default);
}

public interface IReconcilePendingDepositsUseCase
{
    Task<ReconcilePendingDepositsResult> ExecuteAsync(
        int maxBatchSize,
        TimeSpan minAgeBeforeReconcile,
        CancellationToken cancellationToken = default);
}
