using Microsoft.Extensions.Options;
using RoomToRentRadar.Ports.Models.Places;

namespace RoomToRentRadar.UseCases.Amenities;

/// <summary>
/// Configurable daily provider-call budget (US16 AC6). In-memory per process:
/// it bounds cost, it is not billing-grade accounting.
/// </summary>
public sealed class PlacesBudgetGuard(IOptions<PlacesOptions> options)
{
    private readonly object _gate = new();
    private DateOnly _day = DateOnly.FromDateTime(DateTime.UtcNow);
    private int _consumed;

    /// <summary>Reserves one provider call; false once the daily budget is spent.</summary>
    public bool TryConsume()
    {
        lock (_gate)
        {
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            if (today != _day)
            {
                _day = today;
                _consumed = 0;
            }

            var limit = Math.Max(0, options.Value.BudgetMaxProviderCallsPerDay);
            if (_consumed >= limit)
            {
                return false;
            }

            _consumed++;
            return true;
        }
    }
}
