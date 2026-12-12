using CommunityToolkit.Maui;
using Microsoft.Extensions.Logging;
using Microsoft.Maui.Devices.Sensors;
using RoomToRentRadar.Features.Map.Guide;
using RoomToRentRadar.Services.Api;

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
            services.AddSingleton<IGeolocation>(_ => Geolocation.Default);
            services.AddSingleton<ApiRoomReviewClient>();
            services.AddSingleton<ApiRoomMapClient>();
            services.AddSingleton<ApiRentalIssueClient>();
            services.AddKeyedSingleton<HttpClient>(ApiMapPublishClient.Transport, (sp, _) =>
            {
                var handler = new AuthTokenHandler(sp.GetRequiredService<AuthTokenStore>(),
                    sp.GetRequiredService<ILogger<AuthTokenHandler>>()) { InnerHandler = new HttpClientHandler() };
                return new HttpClient(handler) { BaseAddress = ApiEndpoint.BaseAddress, Timeout = TimeSpan.FromMinutes(2) };
            });
            services.AddSingleton<ApiMapPublishClient>();
            services.AddTransient<MapPublishPageModel>();
            services.AddTransient<MapPublishPage>();
            services.AddTransient<MapListingManagementPageModel>();
            services.AddTransient<MapListingManagementPage>();
            services.AddTransient<RentalGuidePage>();
            services.AddTransientWithShellRoute<RoomMapPage, RoomMapPageModel>(Constants.Routes.RoomMap);
            return services;
        }
    }
}
