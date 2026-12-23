using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Outbound.ExternalServices;

namespace RoomToRentRadar.Application.Assistant;

public sealed record AiToolDescriptor(
    string Name,
    AssistantToolKind Kind,
    IReadOnlySet<AssistantEffectiveRole> AllowedRoles,
    AiToolDefinition Definition,
    bool RequiresConfirmation = false);

public interface IAiToolRegistry
{
    IReadOnlyList<AiToolDescriptor> AllTools { get; }

    IReadOnlyList<AiToolDefinition> GetAllowedToolDefinitions(AiExecutionContext context);

    AiToolDescriptor EnsureToolAllowed(AiExecutionContext context, string toolName);

    IReadOnlyList<string> GetQuickPrompts(AiExecutionContext context);
}
