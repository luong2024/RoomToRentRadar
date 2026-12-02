namespace RoomToRentRadar.Services.Compare.Core;

/// <summary>
/// Manages the on-device compare tray of up to 3 rooms (US10 AC1, BR-CPR-01, UC-13).
/// Works identically for guests and signed-in users.
/// </summary>
public interface ICompareTrayService
{
    public const int MaxItems = 3;
    public const int MinCompareItems = 2;

    IReadOnlyList<CompareTrayItem> Items { get; }

    int Count { get; }

    bool IsFull { get; }

    bool Contains(string roomId);

    Task EnsureLoadedAsync(CancellationToken ct = default);

    Task<CompareAddResult> ToggleAsync(string roomId, string title, CancellationToken ct = default);

    Task<CompareAddResult> ReplaceAsync(string existingRoomId, string newRoomId, string newTitle, CancellationToken ct = default);

    Task RemoveAsync(string roomId, CancellationToken ct = default);

    Task ClearAsync(CancellationToken ct = default);

    event EventHandler? Changed;
}
