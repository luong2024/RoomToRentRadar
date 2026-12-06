using RoomToRentRadar.Ports.Models.Nearby;
using RoomToRentRadar.Ports.Outbound.Services;

namespace RoomToRentRadar.Api.Tests.Infrastructure;

public sealed class FakePlacesProvider : IPlacesProvider
{
    private readonly object _gate = new();
    private readonly List<PlacesSearchRequest> _calls = [];

    public string ProviderKey { get; set; } = "google";

    public string Attribution { get; set; } = "Powered by Google";

    public Func<PlacesSearchRequest, PlacesSearchResult?>? Handler { get; set; }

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
                return _calls.ToList();
            }
        }
    }

    public Task<PlacesSearchResult?> SearchAsync(
        PlacesSearchRequest request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            _calls.Add(request);
        }

        return Task.FromResult(Handler?.Invoke(request));
    }

    public void Reset()
    {
        lock (_gate)
        {
            _calls.Clear();
        }

        Handler = null;
    }
}
