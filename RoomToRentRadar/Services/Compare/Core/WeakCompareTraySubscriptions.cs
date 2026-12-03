namespace RoomToRentRadar.Services.Compare.Core;

/// <summary>
/// Subscribes a transient target weakly to <see cref="ICompareTrayService.Changed"/>
/// so the singleton tray service never roots transient PageModels.
/// </summary>
public sealed class WeakCompareTraySubscription<TTarget> where TTarget : class
{
    private readonly WeakReference<TTarget> _target;
    private readonly ICompareTrayService _trayService;
    private readonly Action<TTarget> _onChanged;

    public WeakCompareTraySubscription(
        TTarget target,
        ICompareTrayService trayService,
        Action<TTarget> onChanged)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(trayService);
        ArgumentNullException.ThrowIfNull(onChanged);

        _target = new WeakReference<TTarget>(target);
        _trayService = trayService;
        _onChanged = onChanged;
        _trayService.Changed += OnTrayChanged;
    }

    private void OnTrayChanged(object? sender, EventArgs e)
    {
        if (_target.TryGetTarget(out var target))
        {
            _onChanged(target);
            return;
        }

        _trayService.Changed -= OnTrayChanged;
    }
}
