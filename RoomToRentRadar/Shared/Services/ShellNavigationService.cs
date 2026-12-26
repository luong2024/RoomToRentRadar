using System.Diagnostics;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Core.Localization;

namespace RoomToRentRadar.Shared.Services;

/// <summary>
/// Default <see cref="INavigationService"/> implementation backed by <see cref="Shell.Current"/>.
/// </summary>
public sealed class ShellNavigationService : INavigationService
{
    public async Task GoToAsync(string route)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(route);

        const string conversationPrefix = AppRoutes.Conversation + "?id=";
        if (Shell.Current is AppShell appShell &&
            route.StartsWith(conversationPrefix, StringComparison.Ordinal) &&
            await appShell.TryOpenChatAsync(Uri.UnescapeDataString(route[conversationPrefix.Length..])))
        {
            return;
        }

        if (Shell.Current is { } shell)
        {
            await NavigateAsync(shell, route);
        }
    }

    internal static Task NavigateAsync(Shell shell, string route, IDictionary<string, object>? parameters = null)
    {
        var (targetRoute, targetParameters) = GetNavigationTarget(route, parameters);
        return targetParameters switch
        {
            null => shell.GoToAsync(targetRoute),
            ShellNavigationQueryParameters singleUse => shell.GoToAsync(targetRoute, singleUse),
            _ => shell.GoToAsync(targetRoute, targetParameters)
        };
    }

    internal static (string Route, IDictionary<string, object>? Parameters) GetNavigationTarget(
        string route, IDictionary<string, object>? parameters)
    {
        if (route != AppRoutes.Explore)
        {
            return (route, parameters);
        }

        // Shell retains URI queries on the stack. Apply Explore selection once, including any caller data.
        var query = new ShellNavigationQueryParameters();
        if (parameters is not null)
        {
            foreach (var (key, value) in parameters)
            {
                query[key] = value;
            }
        }

        query[AppRoutes.RoomListingsTabQueryKey] = AppRoutes.ExploreTab;
        return ($"//{AppRoutes.RoomListings}", query);
    }

    public async Task GoToAsync(string route, IDictionary<string, object> parameters)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(route);
        ArgumentNullException.ThrowIfNull(parameters);

        if (Shell.Current is { } shell)
        {
            await NavigateAsync(shell, route, parameters);
        }
    }

    internal static string? ResolveBottomTabRoute(string? tab) => tab switch
    {
        AppRoutes.ExploreTab => AppRoutes.Explore,
        AppRoutes.FavoritesTab => $"//{AppRoutes.RoomListings}",
        AppRoutes.MapSearch => $"//{AppRoutes.MapSearch}",
        AppRoutes.MyListings => "//my-listings",
        AppRoutes.AdminModerationShell => $"//{AppRoutes.AdminModerationShell}",
        AppRoutes.Profile => $"//{AppRoutes.Profile}",
        _ => null
    };

    internal static IAsyncRelayCommand CreateBottomTabCommand(IAsyncRelayCommand? listingSectionCommand = null)
    {
        var isNavigating = false;
        return new AsyncRelayCommand<string>(async tab =>
        {
            if (isNavigating || Shell.Current is not { } shell)
            {
                return;
            }

            var isListingTab = tab is AppRoutes.ExploreTab or AppRoutes.FavoritesTab;
            var sectionCommand = isListingTab ? listingSectionCommand : null;
            isNavigating = sectionCommand is null;
            try
            {
                if (sectionCommand is not null)
                {
                    if (sectionCommand.CanExecute(tab))
                    {
                        await sectionCommand.ExecuteAsync(tab);
                    }
                    return;
                }

                switch (tab)
                {
                    case AppRoutes.ExploreTab:
                        await NavigateAsync(shell, AppRoutes.Explore);
                        break;
                    case AppRoutes.FavoritesTab:
                        await NavigateAsync(shell, $"//{AppRoutes.RoomListings}", new ShellNavigationQueryParameters
                        {
                            [AppRoutes.RoomListingsTabQueryKey] = AppRoutes.FavoritesTab
                        });
                        break;
                    case AppRoutes.MapSearch:
                        await NavigateAsync(shell, $"//{AppRoutes.MapSearch}");
                        break;
                    case AppRoutes.MyListings when shell is AppShell appShell:
                        await appShell.OpenManageRoomsAsync();
                        break;
                    case AppRoutes.AdminModerationShell when shell is AppShell appShell:
                        await appShell.OpenAdminModerationAsync();
                        break;
                    case AppRoutes.AdminModerationShell:
                        await NavigateAsync(shell, $"//{AppRoutes.AdminModerationShell}");
                        break;
                    case AppRoutes.Profile when shell is AppShell appShell:
                        await appShell.OpenAccountAsync();
                        break;
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex);
                var strings = LocalizationResourceManager.Instance;
                await shell.DisplayAlertAsync(strings["BottomNav_ErrorTitle"], strings["BottomNav_ErrorMessage"], "OK");
            }
            finally
            {
                if (sectionCommand is null)
                {
                    isNavigating = false;
                }
            }
        }, AsyncRelayCommandOptions.AllowConcurrentExecutions);
    }

    public void OpenFlyout()
    {
        if (Shell.Current is not null)
        {
            Shell.Current.FlyoutIsPresented = true;
        }
    }
}
