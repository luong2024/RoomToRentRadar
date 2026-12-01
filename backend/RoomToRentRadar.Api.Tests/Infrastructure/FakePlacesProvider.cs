using RoomToRentRadar.Ports.Models.Places;
using RoomToRentRadar.Ports.Outbound.Services;

namespace RoomToRentRadar.Api.Tests.Infrastructure;

public sealed class FakePlacesProvider : IPlacesProvider
{
    private readonly object _gate = new();
    private readonly List<PlacesSearchRequest> _calls = [];

    public string Attribution => "Powered by TestPlaces";

    public string ProviderName => "fake_places";

    public Func<PlacesSearchRequest, IReadOnlyList<PlaceResult>>? Handler { get; set; }

    public PlacesProviderException? Failure { get; set; }

    public TimeSpan Delay { get; set; }

    public int CallCount
    {
        get
        {
            lock (_gate)
            {
                return _calls.Count;
            }
        }
    }

    public IReadOnlyList<PlacesSearchRequest> Calls
    {
        get
        {
            lock (_gate)
            {
                return _calls.ToArray();
            }
        }
    }

    public void Reset()
    {
        lock (_gate)
        {
            _calls.Clear();
        }

        Handler = null;
        Failure = null;
        Delay = TimeSpan.Zero;
    }

    public async Task<IReadOnlyList<PlaceResult>> SearchNearbyAsync(
        PlacesSearchRequest request,
        CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _calls.Add(request);
        }

        if (Delay > TimeSpan.Zero)
        {
            await Task.Delay(Delay, cancellationToken);
        }

        if (Failure is not null)
        {
            throw Failure;
        }

        return Handler?.Invoke(request) ?? [];
    }
}
