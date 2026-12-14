using CommunityToolkit.Maui;
using RoomToRentRadar.Abstractions.HouseRules;
using RoomToRentRadar.Data;

namespace RoomToRentRadar.Features.Rooms
{
    /// <summary>
    /// Self-contained DI &amp; Shell Route registration for US02, US03, US04, US05, US12 Room screens &amp; services.
    /// Edit this file instead of MauiProgram.cs to avoid merge conflicts.
    /// </summary>
    public static class RoomsFeatureModule
    {
        public static IServiceCollection AddRoomsFeature(this IServiceCollection services)
        {
            // T02.2 (Hieu): the frontend reads rooms from the backend Web API (GET /api/rooms, ETag cache) instead of
            // the local SQLite RoomListingRepository of T02.1, which now runs inside the backend (Docker).
            // T03.2 added the room detail calls (GET /api/rooms/{id} and /similar).
            // T05.2 added the filtered search (GET /api/rooms/search of T05.1).
            // Methods not yet implemented by T09.1 raise a clear "chưa có API" error (no fake data).
            services.AddSingleton<IRoomListingRepository, RoomToRentRadar.Services.Api.ApiRoomListingRepository>();

            // T02.2 (Hieu): listing screen with room cards and infinite scroll.
            services.AddTransientWithShellRoute<RoomListPage, RoomListPageModel>(Constants.Routes.RoomList);
            // T03.2 (Nam): room detail screen, opened with "room-detail?roomId={id}" (US03).
            services.AddTransientWithShellRoute<RoomDetailPage, RoomDetailPageModel>(Constants.Routes.RoomDetail);
            // T04.2 (Hieu): photo gallery + 360° viewer, opened with "room-gallery-360?roomId={id}[&tab=360]" (US04).
            // ApiPhotoGalleryClient reads GET /api/rooms/{id}/photos (T04.1); singleton so its gallery cache is shared.
            services.AddSingleton<RoomToRentRadar.Services.Api.ApiPhotoGalleryClient>();
            services.AddTransientWithShellRoute<PhotoGallery360Page, PhotoGallery360PageModel>(Constants.Routes.RoomGallery360);
            // T05.2 (Nam): search + filter screen "room-filter" (US05), opened from the room list's filter bar.
            services.AddTransientWithShellRoute<RoomFilterModalPage, RoomFilterPageModel>(Constants.Routes.RoomFilter);
            // T12.1 (Nam): SQLite HouseRuleRepository cho nội quy nhà trọ (US12).
            services.AddSingleton<IHouseRuleRepository, HouseRuleRepository>();
            return services;
        }
    }
}
