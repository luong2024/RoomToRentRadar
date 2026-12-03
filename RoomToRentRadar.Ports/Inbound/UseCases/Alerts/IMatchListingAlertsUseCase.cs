namespace RoomToRentRadar.Ports.Inbound.UseCases.Alerts;

/// <summary>Matches a newly published listing against active saved searches (UC-09, BR-ALR-02..06).</summary>
public interface IMatchListingAlertsUseCase
{
    Task<int> ExecuteAsync(string roomId, CancellationToken ct = default);
}
