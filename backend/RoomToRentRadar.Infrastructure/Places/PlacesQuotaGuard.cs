using Microsoft.Extensions.Options;
using RoomToRentRadar.Ports.Models.Nearby;

namespace RoomToRentRadar.Infrastructure.Places;

/// <summary>
/// In-process protection for the paid Places quota: a one-minute sliding window plus a
/// UTC daily call budget. State lives in this singleton so transient typed HttpClients
/// share the same counters. A multi-instance deployment would need a shared store.
/// </summary>
public sealed class PlacesQuotaGuard(IOptions<NearbyOptions> options)
{
    private readonly object _sync = new();
    private readonly Queue<DateTime> _recentCalls = new();
    private DateTime _budgetDayUtc;
    private int _callsToday;

    public bool TryAcquire(DateTime nowUtc)
    {
        var perMinute = Math.Max(1, options.Value.RateLimitPerMinute);
        var dailyBudget = Math.Max(1, options.Value.DailyCallBudget);

        lock (_sync)
        {
            var windowStart = nowUtc.AddMinutes(-1);
            while (_recentCalls.Count > 0 && _recentCalls.Peek() <= windowStart)
            {
                _recentCalls.Dequeue();
            }

            if (_recentCalls.Count >= perMinute)
            {
                return false;
            }

            var day = nowUtc.Date;
            if (day != _budgetDayUtc)
            {
                _budgetDayUtc = day;
                _callsToday = 0;
            }

            if (_callsToday >= dailyBudget)
            {
                return false;
            }

            _recentCalls.Enqueue(nowUtc);
            _callsToday++;
            return true;
        }
    }
}
