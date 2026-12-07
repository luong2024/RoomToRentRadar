using CommunityToolkit.Maui;
using RoomToRentRadar.Infrastructure.Services;

namespace RoomToRentRadar.Features.Map
{
    /// <summary>
    /// Self-contained DI &amp; Shell Route registration for US06 Interactive Campus Map (T06.1 &amp; T06.2).
    /// </summary>
    public static class MapFeatureModule
    {
        public static IServiceCollection AddMapFeature(this IServiceCollection services)
        {
            // T06.1 (Hieu): Map SDK service + RoomMapPage
            services.AddSingleton<CampusMapService>();
            services.AddTransientWithShellRoute<RoomMapPage, RoomMapPageModel>(Constants.Routes.RoomMap);
            return services;
        }
    }
}
