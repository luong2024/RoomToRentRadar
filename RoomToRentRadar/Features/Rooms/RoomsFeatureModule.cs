using CommunityToolkit.Maui;
using Microsoft.Extensions.DependencyInjection;

namespace RoomToRentRadar.Features.Rooms
{
    /// <summary>
    /// Registration for room-related pages and services.
    /// </summary>
    public static class RoomsFeatureModule
    {
        public static IServiceCollection AddRoomsFeature(
            this IServiceCollection services)
        {
            // T03.2 - Liễu Hải Nam: Room Detail page
            services.AddTransientWithShellRoute<
                RoomDetailPage,
                RoomDetailPageModel>(Constants.Routes.RoomDetail);

            return services;
        }
    }
}