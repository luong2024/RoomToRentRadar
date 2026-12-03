namespace RoomToRentRadar.Services.Favourites.Core;

/// <summary>
/// Time-delay abstraction for deterministic unit testing of the 5-second undo window (BR-FAV-03).
/// </summary>
public interface IDelayProvider
{
    Task DelayAsync(TimeSpan delay, CancellationToken ct = default);
}

public sealed class SystemDelayProvider : IDelayProvider
{
    public Task DelayAsync(TimeSpan delay, CancellationToken ct = default) =>
        Task.Delay(delay, ct);
}
