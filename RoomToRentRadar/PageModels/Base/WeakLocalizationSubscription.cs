using System.ComponentModel;
using RoomToRentRadar.Resources.Strings;

namespace RoomToRentRadar.PageModels.Base;

/// <summary>
/// Subscribes a target instance weakly to <see cref="LocalizedStrings.Instance"/> changes
/// so singleton localization events never root transient PageModels or UI controls.
/// </summary>
public sealed class WeakLocalizationSubscription<TTarget> where TTarget : class
{
    private readonly WeakReference<TTarget> _target;
    private readonly Action<TTarget> _onChanged;

    public WeakLocalizationSubscription(TTarget target, Action<TTarget> onChanged)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(onChanged);

        _target = new WeakReference<TTarget>(target);
        _onChanged = onChanged;
        LocalizedStrings.Instance.PropertyChanged += OnPropertyChanged;
    }

    private void OnPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_target.TryGetTarget(out var target))
        {
            _onChanged(target);
        }
        else
        {
            LocalizedStrings.Instance.PropertyChanged -= OnPropertyChanged;
        }
    }
}
