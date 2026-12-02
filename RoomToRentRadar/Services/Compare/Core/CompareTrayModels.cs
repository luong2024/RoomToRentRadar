namespace RoomToRentRadar.Services.Compare.Core;

/// <summary>One room held in the device compare tray (BR-CPR-01, docs/erd.md §5).</summary>
public sealed record CompareTrayItem(
    string RoomId,
    string Title,
    DateTime AddedAtUtc);

/// <summary>Resulting action of a compare tray mutation (BR-CPR-01, UC-13 A1).</summary>
public enum CompareAddOutcome
{
    Added,
    Removed,
    TrayFull,
    Replaced
}

/// <summary>Outcome and snapshot after attempting to add, toggle, or replace a compare item.</summary>
public sealed record CompareAddResult(
    CompareAddOutcome Outcome,
    IReadOnlyList<CompareTrayItem> Items);
