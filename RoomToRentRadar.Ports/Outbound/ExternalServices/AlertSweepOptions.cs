namespace RoomToRentRadar.Ports.Outbound.ExternalServices;

/// <summary>Lookback window for periodic published-listing alert sweeps (BR-ALR-03, ADR-010).</summary>
public sealed record AlertSweepOptions(TimeSpan Lookback)
{
    public static AlertSweepOptions Default { get; } = new(TimeSpan.FromMinutes(30));
}
