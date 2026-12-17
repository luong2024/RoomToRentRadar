using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Ports.Outbound.ExternalServices;

namespace RoomToRentRadar.Application.Assistant;

public interface IAiToolExecutor
{
    Task<AiToolExecutionResult> ExecuteAsync(
        AiExecutionContext context,
        AiToolCallRequest toolCall,
        string? conversationId,
        CancellationToken ct = default);

    Task<AiConfirmedWriteResult> ExecuteConfirmedWriteAsync(
        AiExecutionContext context,
        AssistantPendingAction action,
        CancellationToken ct = default);
}
