using RoomToRentRadar.Ports.Inbound.UseCases.Alerts;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.Alerts;

/// <summary>
/// 5-minute safety sweep for listings published in the last 30 minutes without alert logs (BR-ALR-03, ADR-010).
/// </summary>
public sealed class SweepPublishedListingAlertsUseCase : ISweepPublishedListingAlertsUseCase
{
    public static readonly TimeSpan DefaultLookback = TimeSpan.FromMinutes(30);

    private readonly IAlertMatchingQueryRepository _queryRepository;
    private readonly IMatchListingAlertsUseCase _matchUseCase;
    private readonly IClock _clock;
    private readonly TimeSpan _lookback;

    public SweepPublishedListingAlertsUseCase(
        IAlertMatchingQueryRepository queryRepository,
        IMatchListingAlertsUseCase matchUseCase,
        IClock clock,
        AlertSweepOptions? sweepOptions = null)
    {
        ArgumentNullException.ThrowIfNull(queryRepository);
        ArgumentNullException.ThrowIfNull(matchUseCase);
        ArgumentNullException.ThrowIfNull(clock);

        _queryRepository = queryRepository;
        _matchUseCase = matchUseCase;
        _clock = clock;
        _lookback = sweepOptions is { Lookback: var lookback } && lookback > TimeSpan.Zero
            ? lookback
            : DefaultLookback;
    }

    public async Task<int> ExecuteAsync(CancellationToken ct = default)
    {
        var cutoffUtc = _clock.UtcNow.Subtract(_lookback);
        var roomIds = await _queryRepository.ListRecentlyPublishedRoomIdsAsync(cutoffUtc, ct).ConfigureAwait(false);

        var totalMatched = 0;
        foreach (var roomId in roomIds)
        {
            totalMatched += await _matchUseCase.ExecuteAsync(roomId, ct).ConfigureAwait(false);
        }

        return totalMatched;
    }
}
