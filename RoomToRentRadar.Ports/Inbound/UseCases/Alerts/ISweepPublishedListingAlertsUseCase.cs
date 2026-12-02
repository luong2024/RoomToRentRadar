namespace RoomToRentRadar.Ports.Inbound.UseCases.Alerts;

/// <summary>5-minute safety sweep for recently published listings missing alert logs (UC-09, BR-ALR-03).</summary>
public interface ISweepPublishedListingAlertsUseCase
{
    Task<int> ExecuteAsync(CancellationToken ct = default);
}
