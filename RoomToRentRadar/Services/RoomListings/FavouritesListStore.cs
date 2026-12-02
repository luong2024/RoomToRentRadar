using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Models.RoomListings;

namespace RoomToRentRadar.Services.RoomListings;

public sealed record FavouritesLoadResult(bool Loaded, Exception? Error = null);

/// <summary>Owns the per-list favourites cache and the lifetime of its API reads.</summary>
public sealed class FavouritesListStore
{
    private readonly IFavouritesService _favouritesService;
    private readonly IAuthenticationSessionService _sessionService;
    private readonly IFavouritesCoordinator _coordinator;
    private CancellationTokenSource? _loadCts;
    private Task<FavouritesLoadResult>? _loadTask;
    private long _sessionGeneration;
    private bool _loaded;

    public FavouritesListStore(
        IFavouritesService favouritesService,
        IAuthenticationSessionService sessionService,
        IFavouritesCoordinator coordinator,
        FavouritesCache cache)
    {
        _favouritesService = favouritesService ?? throw new ArgumentNullException(nameof(favouritesService));
        _sessionService = sessionService ?? throw new ArgumentNullException(nameof(sessionService));
        _coordinator = coordinator ?? throw new ArgumentNullException(nameof(coordinator));
        Cache = cache ?? throw new ArgumentNullException(nameof(cache));
    }

    public FavouritesCache Cache { get; }
    public bool IsLoading => _loadCts is not null;

    public void Reset()
    {
        _sessionGeneration++;
        _loadCts?.Cancel();
        _loadCts = null;
        _loadTask = null;
        _loaded = false;
        Cache.Clear();
    }

    public Task<FavouritesLoadResult> LoadAsync(bool forceRefresh = false)
    {
        if (!forceRefresh && _loaded)
        {
            return Task.FromResult(new FavouritesLoadResult(false));
        }

        if (_loadTask is { IsCompleted: false } inFlightTask)
        {
            return inFlightTask;
        }

        if (!_sessionService.IsAuthenticated)
        {
            Cache.Clear();
            _loaded = true;
            return Task.FromResult(new FavouritesLoadResult(false));
        }

        var requestCts = new CancellationTokenSource();
        var generation = _sessionGeneration;
        var session = _coordinator.CaptureSession();
        _loadCts = requestCts;
        _loadTask = LoadCoreAsync(requestCts, generation, session);
        return _loadTask;
    }

    private async Task<FavouritesLoadResult> LoadCoreAsync(
        CancellationTokenSource requestCts,
        long generation,
        FavouriteSessionStamp session)
    {
        try
        {
            IReadOnlyList<RoomListItemModel> favourites;
            long mutationVersion;
            do
            {
                mutationVersion = Cache.MutationVersion;
                favourites = await _favouritesService.GetMyFavouritesAsync(requestCts.Token);
                if (!IsCurrentRequest(requestCts, generation, session))
                {
                    return new FavouritesLoadResult(false);
                }
            }
            while (mutationVersion != Cache.MutationVersion);

            Cache.Replace(favourites);
            _loaded = true;
            return new FavouritesLoadResult(true);
        }
        catch (Exception ex)
        {
            return IsCurrentRequest(requestCts, generation, session)
                ? new FavouritesLoadResult(false, ex)
                : new FavouritesLoadResult(false);
        }
        finally
        {
            if (ReferenceEquals(_loadCts, requestCts))
            {
                _loadCts = null;
                _loadTask = null;
            }
            requestCts.Dispose();
        }
    }

    private bool IsCurrentRequest(CancellationTokenSource requestCts, long generation, FavouriteSessionStamp session) =>
        !requestCts.IsCancellationRequested &&
        generation == _sessionGeneration &&
        _coordinator.IsCurrentSession(session);
}
