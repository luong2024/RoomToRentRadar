namespace RoomToRentRadar.Services.Moderation.Core;

/// <summary>
/// Marks the moderation queues stale after a mutation elsewhere (e.g. approve/reject on SCR-ADM-02),
/// so reopening SCR-ADM-01 reloads instead of showing the previous counts (US08/T08.5).
/// </summary>
public interface IModerationRefreshSignal
{
    void MarkDirty();

    /// <summary>Returns whether a reload is pending and clears the flag atomically.</summary>
    bool ConsumeDirty();
}

/// <summary>Singleton, thread-safe flag shared by the moderation screens.</summary>
public sealed class ModerationRefreshSignal : IModerationRefreshSignal
{
    private int _isDirty;

    public void MarkDirty() => Interlocked.Exchange(ref _isDirty, 1);

    public bool ConsumeDirty() => Interlocked.Exchange(ref _isDirty, 0) == 1;
}
