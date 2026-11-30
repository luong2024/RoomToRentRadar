using RoomToRentRadar.Core.Interfaces;

namespace RoomToRentRadar.Shared.Services;

/// <summary>
/// Default <see cref="INavigationService"/> implementation backed by <see cref="Shell.Current"/>.
/// </summary>
public sealed class ShellNavigationService : INavigationService
{
    public async Task GoToAsync(string route)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(route);

        if (Shell.Current is not null)
        {
            await Shell.Current.GoToAsync(route);
        }
    }

    public async Task GoToAsync(string route, IDictionary<string, object> parameters)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(route);
        ArgumentNullException.ThrowIfNull(parameters);

        if (Shell.Current is not null)
        {
            await Shell.Current.GoToAsync(route, parameters);
        }
    }

    public void OpenFlyout()
    {
        if (Shell.Current is not null)
        {
            Shell.Current.FlyoutIsPresented = true;
        }
    }
}
