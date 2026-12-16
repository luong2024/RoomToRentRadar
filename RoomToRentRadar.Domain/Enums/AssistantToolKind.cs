namespace RoomToRentRadar.Domain.Enums;

/// <summary>Execution category of an AI Assistant tool (US17, ADR-015).</summary>
public enum AssistantToolKind
{
    /// <summary>Read-only server query executed inside the orchestration loop.</summary>
    ServerRead = 1,

    /// <summary>Mutating server action; Phase 1 creates a PendingAction, Phase 2 executes after confirmation.</summary>
    ServerWrite = 2,

    /// <summary>Safe UI navigation, filter pre-fill, or form draft dispatched on the MAUI client.</summary>
    ClientAction = 3
}
