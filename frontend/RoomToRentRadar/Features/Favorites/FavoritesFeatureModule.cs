using CommunityToolkit.Maui;

namespace RoomToRentRadar.Features.Favorites
{
    /// <summary>
    /// Self-contained DI &amp; Shell Route registration for US07 Favorites (T07.1 &amp; T07.2).
    /// </summary>
    public static class FavoritesFeatureModule
    {
        public static IServiceCollection AddFavoritesFeature(this IServiceCollection services)
        {
            // T07.2 (Hieu): favorites go through the backend Web API (FavoritesController of T07.1, per account via JWT)
            // instead of the local InMemoryFavoriteRepository, so every device sees the same list (US07 AC2).
            // Singleton: the heart on room cards and the favorites screen share one client.
            services.AddSingleton<IFavoriteRepository, RoomToRentRadar.Services.Api.ApiFavoriteRepository>();

            // T07.2 (Hieu): favorites screen with the 5-second undo (route "favorites").
            services.AddTransientWithShellRoute<FavoritesPage, FavoritesPageModel>(Constants.Routes.Favorites);
            return services;
        }
    }
}
