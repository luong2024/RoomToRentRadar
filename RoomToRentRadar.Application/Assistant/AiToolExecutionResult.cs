using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Ports.Contracts.Responses.Assistant;

namespace RoomToRentRadar.Application.Assistant;

public sealed record AiToolExecutionResult(
    string ToolOutputJson,
    AssistantClientActionDto? ClientAction = null,
    AssistantPendingAction? ProposedPendingAction = null);

public sealed record AiConfirmedWriteResult(
    string Reply,
    IReadOnlyList<AssistantClientActionDto> ClientActions);
