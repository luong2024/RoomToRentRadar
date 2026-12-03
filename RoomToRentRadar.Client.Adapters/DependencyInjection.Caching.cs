using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Abstractions.Rooms;
using RoomToRentRadar.Client.Adapters.Caching;
using RoomToRentRadar.Client.Adapters.Http;

namespace RoomToRentRadar.Client.Adapters;

public static partial class DependencyInjection
{
    /// <summary>
    /// Registers the on-device SQLite cache store and, when mocks are off, wraps
    /// room and campus gateways with cache-then-network / ETag decorators (ADR-004).
    /// </summary>
    public static IServiceCollection AddOfflineCache(
        this IServiceCollection services,
        ApiOptions apiOptions,
        CacheOptions cacheOptions)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(apiOptions);
        ArgumentNullException.ThrowIfNull(cacheOptions);
        cacheOptions.Validate();

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IConnectivity, AlwaysOnlineConnectivity>();
        services.AddSingleton(cacheOptions);
        services.AddSingleton<ICacheStore, SqliteCacheStore>();
        services.AddSingleton<IPendingOperationQueue, SqlitePendingOperationQueue>();
        services.AddSingleton<IPendingOperationReplayer, PendingOperationReplayer>();

        if (apiOptions.UseMocks)
        {
            return services;
        }

        AddApiHttpClient<HttpRoomGateway, HttpRoomGateway>(services, apiOptions);
        AddApiHttpClient<HttpCampusGateway, HttpCampusGateway>(services, apiOptions);
        AddApiHttpClient<HttpFavouriteGateway, HttpFavouriteGateway>(services, apiOptions);

        services.AddTransient(sp =>
        {
            var http = sp.GetRequiredService<HttpRoomGateway>();
            return new CachedRoomGateway(http, sp.GetRequiredService<ICacheStore>(), http);
        });
        services.AddTransient<IRoomGateway>(sp => sp.GetRequiredService<CachedRoomGateway>());
        services.AddTransient<IRoomSearchGateway>(sp => sp.GetRequiredService<CachedRoomGateway>());
        services.AddTransient<IRoomDetailGateway>(sp => sp.GetRequiredService<CachedRoomGateway>());
        services.AddTransient<IRoomComparisonGateway>(sp => sp.GetRequiredService<CachedRoomGateway>());
        services.AddTransient<IRoomTravelTimesGateway>(sp => sp.GetRequiredService<CachedRoomGateway>());
        services.AddTransient<ICachedRoomReader>(sp => sp.GetRequiredService<CachedRoomGateway>());

        services.AddTransient(sp => new CachedCampusGateway(
            sp.GetRequiredService<HttpCampusGateway>(),
            sp.GetRequiredService<ICacheStore>()));
        services.AddTransient<ICampusGateway>(sp => sp.GetRequiredService<CachedCampusGateway>());
        services.AddTransient<ICachedCampusReader>(sp => sp.GetRequiredService<CachedCampusGateway>());

        services.AddTransient(sp => new CachedFavouriteGateway(
            sp.GetRequiredService<HttpFavouriteGateway>(),
            sp.GetRequiredService<ICacheStore>(),
            sp.GetService<ILogger<CachedFavouriteGateway>>()));
        services.AddTransient<IFavouriteGateway>(sp => sp.GetRequiredService<CachedFavouriteGateway>());
        services.AddTransient<ICachedFavouritesReader>(sp => sp.GetRequiredService<CachedFavouriteGateway>());

        return services;
    }
}
