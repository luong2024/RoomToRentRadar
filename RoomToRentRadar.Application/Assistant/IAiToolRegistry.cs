using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Outbound.ExternalServices;

namespace RoomToRentRadar.Application.Assistant;

/// <summary>Security and schema metadata for a single AI Assistant tool (BR-AI-01, ADR-015).</summary>
public sealed record AiToolDescriptor(
    string Name,
    AssistantToolKind Kind,
    IReadOnlySet<AssistantEffectiveRole> AllowedRoles,
    AiToolDefinition Definition,
    bool RequiresConfirmation = false);

/// <summary>Role-scoped registry and RBAC gate for all AI Assistant tools (BR-AI-01).</summary>
public interface IAiToolRegistry
{
    IReadOnlyList<AiToolDescriptor> AllTools { get; }

    /// <summary>Returns only the tool schemas the caller's role is permitted to see and invoke.</summary>
    IReadOnlyList<AiToolDefinition> GetAllowedToolDefinitions(AiExecutionContext context);

    /// <summary>Defense-in-depth gate: returns the descriptor or throws <c>AiToolForbiddenException</c>.</summary>
    AiToolDescriptor EnsureToolAllowed(AiExecutionContext context, string toolName);

    /// <summary>Returns localized quick-prompt suggestions adapted to the caller's role (US17 AC1–AC4).</summary>
    IReadOnlyList<string> GetQuickPrompts(AiExecutionContext context);
}
