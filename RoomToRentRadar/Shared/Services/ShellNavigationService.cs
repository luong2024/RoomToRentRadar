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

        if (Shell.Current is { } shell)
        {
            await NavigateAsync(shell, route);
        }
    }

    internal static Task NavigateAsync(Shell shell, string route)
    {
        // Shell keeps URI query strings on the page stack. Tab selection is for this navigation only.
        return route == AppRoutes.Explore
            ? shell.GoToAsync($"//{AppRoutes.RoomListings}", new ShellNavigationQueryParameters
            {
                [AppRoutes.RoomListingsTabQueryKey] = "explore"
            })
            : shell.GoToAsync(route);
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
