using Microsoft.Extensions.DependencyInjection;
using RoomToRentRadar.Pages;

namespace RoomToRentRadar.Services.Navigation.Core;

// MAUI-side partial: kept out of Core/ so the pure-C# unit-test link-compile never sees Shell types.
public static partial class AppRoutes
{
    // Routes whose real page replaced the placeholder (registered in AppShell.xaml.cs).
    // MAUI 10 throws ArgumentException "Duplicated Route" when the same route is registered
    // twice with different factories, so the placeholder must not be registered at all.
    private static readonly HashSet<string> ReplacedRoutes = new(StringComparer.Ordinal)
    {
        RoomDetail,    // US02 / T02.2
        RoomGallery,   // US03 / T03.2
        SearchFilters, // US04 / T04.2
        SavedSearches, // US07 / T07.1
        Notifications, // US07 / T07.3
        Compare,       // US10 / T10.1
        AccountCampus, // US01 / T13.4
        ListingEditor,    // US08 / T08.1
        ChatConversation, // US14 / T14.2
        AdminReport       // US12 / T12.3
    };

    private static int _registered;

    /// <summary>
    /// Registers the 12 detail placeholder routes (T00.15). Each factory carries its catalog entry so
    /// the shared <see cref="PlaceholderPage"/> knows which screen it is. The my-listings and moderation
    /// tabs are ShellContent in AppShell.xaml and are deliberately not registered here.
    /// Guarded once per process so Android warm relaunches never trigger MAUI's Duplicated Route exception.
    /// </summary>
    public static void RegisterAll()
    {
        if (Interlocked.Exchange(ref _registered, 1) != 0)
        {
            return;
        }

        foreach (var entry in PlaceholderCatalog.All)
        {
            if (entry.Route is MyListings or Moderation || ReplacedRoutes.Contains(entry.Route))
            {
                continue;
            }

            Routing.RegisterRoute(entry.Route, new PlaceholderRouteFactory(entry));
        }
    }

    private sealed class PlaceholderRouteFactory : RouteFactory
    {
        private readonly PlaceholderEntry _entry;

        public PlaceholderRouteFactory(PlaceholderEntry entry) => _entry = entry;

        public override Page GetOrCreate() => GetOrCreate(IPlatformApplication.Current!.Services);

        public override Page GetOrCreate(IServiceProvider services)
        {
            var page = services.GetRequiredService<PlaceholderPage>();
            page.Configure(_entry);
            return page;
        }

        public override bool Equals(object? obj) =>
            obj is PlaceholderRouteFactory other &&
            string.Equals(_entry.Route, other._entry.Route, StringComparison.Ordinal);

        public override int GetHashCode() =>
            StringComparer.Ordinal.GetHashCode(_entry.Route);
    }
}