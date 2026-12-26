namespace RoomToRentRadar.Application.Ports.Outbound;

/// <summary>
/// Outbound port for persisting the background listing-alert worker's last successful scan checkpoint,
/// ensuring rooms published during server downtime longer than LookbackMinutes are never missed (US07 / P1).
/// </summary>
public interface IListingAlertCheckpointRepository
{
    Task<DateTimeOffset?> GetLastScanUtcAsync(CancellationToken cancellationToken = default);

    Task SaveLastScanUtcAsync(DateTimeOffset lastScanUtc, CancellationToken cancellationToken = default);
}
