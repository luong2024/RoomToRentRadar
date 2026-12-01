using RoomToRentRadar.Core.Interfaces;

namespace RoomToRentRadar.Services.RoomListings;

public sealed class FavouritesCoordinator : IFavouritesCoordinator
{
    private readonly IFavouritesService _favouritesService;
    private readonly IAuthenticationSessionService _sessionService;
    private readonly HashSet<(FavouriteSessionStamp Session, string RoomId)> _mutationsInFlight = [];
    private readonly object _gate = new();

    public FavouritesCoordinator(IFavouritesService favouritesService, IAuthenticationSessionService sessionService)
    {
        _favouritesService = favouritesService ?? throw new ArgumentNullException(nameof(favouritesService));
        _sessionService = sessionService ?? throw new ArgumentNullException(nameof(sessionService));
        _sessionService.CurrentUserChanged += (_, _) =>
        {
            lock (_gate)
            {
                _mutationsInFlight.RemoveWhere(entry => !IsCurrentSession(entry.Session));
            }
        };
    }

    public FavouriteSessionStamp CaptureSession() =>
        new(_sessionService.SessionEpoch, _sessionService.CurrentUser?.Id);

    public bool IsCurrentSession(FavouriteSessionStamp session) =>
        _sessionService.IsAuthenticated &&
        _sessionService.SessionEpoch == session.Epoch &&
        _sessionService.CurrentUser?.Id == session.UserId;

    public bool IsMutationInFlight(string roomId)
    {
        lock (_gate)
        {
            return _mutationsInFlight.Contains((CaptureSession(), roomId));
        }
    }

    public async Task<bool> SetFavouriteAsync(string roomId, bool isFavourite, FavouriteSessionStamp session)
    {
        if (!IsCurrentSession(session))
        {
            return false;
        }

        lock (_gate)
        {
            if (!_mutationsInFlight.Add((session, roomId)))
            {
                return false;
            }
        }

        try
        {
            if (isFavourite)
            {
                await _favouritesService.AddFavouriteAsync(roomId);
            }
            else
            {
                await _favouritesService.RemoveFavouriteAsync(roomId);
            }

            return IsCurrentSession(session);
        }
        finally
        {
            lock (_gate)
            {
                _mutationsInFlight.Remove((session, roomId));
            }
        }
    }
}
