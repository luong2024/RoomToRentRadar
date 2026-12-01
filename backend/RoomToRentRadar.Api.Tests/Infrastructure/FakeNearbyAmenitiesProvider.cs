using RoomToRentRadar.Ports.Models.Amenities;
using RoomToRentRadar.Ports.Outbound.Services;

namespace RoomToRentRadar.Api.Tests.Infrastructure;

public sealed class FakeNearbyAmenitiesProvider : INearbyAmenitiesProvider
{
    private readonly object _gate = new();
    private readonly List<Call> _calls = [];
    private int _callCount;

    public Func<
        double,
        double,
        IReadOnlyList<AmenitySearchPlan>,
        Task<IReadOnlyList<AmenityPlanResult>?>>? Handler { get; set; }

    public int CallCount => Volatile.Read(ref _callCount);

    public IReadOnlyList<Call> Calls
    {
        get
        {
            lock (_gate)
            {
                return _calls.ToArray();
            }
        }
    }

    public static IReadOnlyList<AmenityPlanResult> EmptyResults(
        IReadOnlyList<AmenitySearchPlan> plans)
        => plans.Select(plan => new AmenityPlanResult(plan, [])).ToArray();

    public async Task<IReadOnlyList<AmenityPlanResult>?> SearchAsync(
        double latitude,
        double longitude,
        IReadOnlyList<AmenitySearchPlan> plans,
        CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _callCount);
        lock (_gate)
        {
            _calls.Add(new Call(latitude, longitude, plans.ToArray()));
        }

        var handler = Handler;
        return handler is null
            ? EmptyResults(plans)
            : await handler(latitude, longitude, plans);
    }

    public void Reset()
    {
        lock (_gate)
        {
            _calls.Clear();
        }

        Interlocked.Exchange(ref _callCount, 0);
        Handler = null;
    }

    public sealed record Call(double Lat, double Lng, IReadOnlyList<AmenitySearchPlan> Plans);
}
