using RoomToRentRadar.Services.Navigation.Core;

namespace RoomToRentRadar.Services.Favourites.Core;

/// <summary>
/// Subscribes a transient target weakly to <see cref="IFavouriteCoordinator.FavouriteChanged"/>
/// so the singleton coordinator never roots transient PageModels.
/// </summary>
public sealed class WeakFavouriteChangedSubscription<TTarget> where TTarget : class
{
    private readonly WeakReference<TTarget> _target;
    private readonly IFavouriteCoordinator _coordinator;
    private readonly Action<TTarget, FavouriteChangedEventArgs> _onChanged;

    public WeakFavouriteChangedSubscription(
        TTarget target,
        IFavouriteCoordinator coordinator,
        Action<TTarget, FavouriteChangedEventArgs> onChanged)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(coordinator);
        ArgumentNullException.ThrowIfNull(onChanged);

        _target = new WeakReference<TTarget>(target);
        _coordinator = coordinator;
        _onChanged = onChanged;
        _coordinator.FavouriteChanged += OnFavouriteChanged;
    }

    private void OnFavouriteChanged(object? sender, FavouriteChangedEventArgs e)
    {
        if (_target.TryGetTarget(out var target))
        {
            _onChanged(target, e);
            return;
        }

        _coordinator.FavouriteChanged -= OnFavouriteChanged;
    }
}

/// <summary>
/// Subscribes a transient target weakly to <see cref="IAppSession.RoleChanged"/>
/// so the singleton session never roots transient PageModels.
/// </summary>
public sealed class WeakSessionRoleSubscription<TTarget> where TTarget : class
{
    private readonly WeakReference<TTarget> _target;
    private readonly IAppSession _session;
    private readonly Action<TTarget> _onRoleChanged;

    public WeakSessionRoleSubscription(
        TTarget target,
        IAppSession session,
        Action<TTarget> onRoleChanged)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(onRoleChanged);

        _target = new WeakReference<TTarget>(target);
        _session = session;
        _onRoleChanged = onRoleChanged;
        _session.RoleChanged += OnRoleChanged;
    }

    private void OnRoleChanged(object? sender, EventArgs e)
    {
        if (_target.TryGetTarget(out var target))
        {
            _onRoleChanged(target);
            return;
        }

        _session.RoleChanged -= OnRoleChanged;
    }
}
