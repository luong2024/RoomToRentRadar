using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace RoomToRentRadar.Api.Services.Commute;

/// <summary>
/// Decorator cache 24h cho <see cref="IRoutingService"/> để tiết kiệm quota Google Maps.
/// Chỉ cache kết quả định tuyến thành công; lần fallback sau vẫn thử gọi lại nhà cung cấp.
/// </summary>
public sealed class CachedRoutingService(
    IRoutingService inner,
    IMemoryCache cache,
    IOptions<RoutingOptions> options) : IRoutingService
{
    public async Task<RouteEstimate?> GetRouteAsync(
        GeoCoordinate origin,
        GeoCoordinate destination,
        CancellationToken cancellationToken = default)
    {
        var key = $"route:{origin}->{destination}";
        if (cache.TryGetValue(key, out RouteEstimate? cached))
        {
            return cached;
        }

        var route = await inner.GetRouteAsync(origin, destination, cancellationToken);
        if (route is not null)
        {
            cache.Set(key, route, TimeSpan.FromHours(options.Value.CacheHours));
        }

        return route;
    }
}
