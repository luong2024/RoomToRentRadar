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

public interface IProcessDepositWebhookUseCase
{
    Task<ProcessDepositWebhookResult> ExecuteAsync(
        ProcessDepositWebhookCommand command,
        CancellationToken cancellationToken = default);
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
