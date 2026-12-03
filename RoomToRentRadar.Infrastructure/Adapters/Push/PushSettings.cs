namespace RoomToRentRadar.Infrastructure.Adapters.Push;

/// <summary>
/// Configuration for FCM push notifications and alert matching (<c>docs/system-architecture.md</c> §7.5, ADR-010).
/// </summary>
public sealed class PushSettings
{
    public const string SectionName = "Push";

    public string? FirebaseCredentialsPath { get; set; }

    public bool UseMock { get; set; }

    public bool MatcherEnabled { get; set; } = true;

    public int MatcherSweepIntervalMinutes { get; set; } = 5;

    public int MatcherLookbackMinutes { get; set; } = 30;
}
