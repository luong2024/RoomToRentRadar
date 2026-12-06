namespace RoomToRentRadar.Ports.Models.Payments;

public sealed class PaymentsOptions
{
    public const string SectionName = "Payments";

    public bool WorkerEnabled { get; set; } = true;

    public int HoldMinutes { get; set; } = 15;

    public int ExpirySweepIntervalMinutes { get; set; } = 1;

    public int ExpirySweepBatchSize { get; set; } = 200;

    public int RateLimitPerMinute { get; set; } = 10;

    public int CallbackRateLimitPerMinute { get; set; } = 120;

    public int ReadRateLimitPerMinute { get; set; } = 60;
}
