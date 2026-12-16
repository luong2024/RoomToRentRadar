using RoomToRentRadar.Domain.Aggregates;

namespace RoomToRentRadar.Ports.Outbound.Repositories;

/// <summary>Persistence port for 2-phase AI confirmation actions (US17 AC5, BR-AI-02, docs/erd.md §4.23).</summary>
public interface IAssistantPendingActionRepository
{
    Task<AssistantPendingAction?> GetByIdAsync(string actionId, CancellationToken ct = default);

    Task<IReadOnlyDictionary<string, AssistantPendingAction>> GetByIdsAsync(
        IReadOnlyList<string> actionIds,
        CancellationToken ct = default);

    Task AddAsync(AssistantPendingAction action, CancellationToken ct = default);

    /// <summary>Updates the pending action using optimistic concurrency on Version (single-use atomic resolve).</summary>
    Task<bool> TryUpdateAsync(AssistantPendingAction action, int expectedVersion, CancellationToken ct = default);
}
