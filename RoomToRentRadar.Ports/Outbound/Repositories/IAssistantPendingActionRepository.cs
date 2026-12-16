using RoomToRentRadar.Domain.Aggregates;

namespace RoomToRentRadar.Ports.Outbound.Repositories;

public interface IAssistantPendingActionRepository
{
    Task<AssistantPendingAction?> GetByIdAsync(string actionId, CancellationToken ct = default);

    Task<IReadOnlyDictionary<string, AssistantPendingAction>> GetByIdsAsync(
        IReadOnlyList<string> actionIds,
        CancellationToken ct = default);

    Task AddAsync(AssistantPendingAction action, CancellationToken ct = default);

    Task<bool> TryUpdateAsync(AssistantPendingAction action, int expectedVersion, CancellationToken ct = default);
}
