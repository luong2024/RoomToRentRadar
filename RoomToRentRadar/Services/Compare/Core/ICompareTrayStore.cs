namespace RoomToRentRadar.Services.Compare.Core;

/// <summary>On-device persistence abstraction for the CompareTray table (BR-CPR-01, docs/erd.md §5).</summary>
public interface ICompareTrayStore
{
    Task<IReadOnlyList<CompareTrayItem>> LoadAsync(CancellationToken ct = default);

    Task SaveAsync(IReadOnlyList<CompareTrayItem> items, CancellationToken ct = default);
}
