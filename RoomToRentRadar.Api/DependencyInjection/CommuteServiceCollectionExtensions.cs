using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using RoomToRentRadar.Api.Services.Commute;

namespace RoomToRentRadar.Api.DependencyInjection;

/// <summary>US09 / T09.1 — đăng ký adapter định tuyến (Google Distance Matrix + cache 24h) và service thời gian di chuyển.</summary>
public static class CommuteServiceCollectionExtensions
{
    public static IServiceCollection AddCommuteRouting(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<RoutingOptions>(configuration.GetSection(RoutingOptions.SectionName));
        services.AddMemoryCache();
        services.AddHttpClient<GoogleDistanceMatrixRoutingService>((sp, client) =>
            client.Timeout = TimeSpan.FromSeconds(sp.GetRequiredService<IOptions<RoutingOptions>>().Value.TimeoutSeconds));
        services.AddScoped<IRoutingService>(sp => new CachedRoutingService(
            sp.GetRequiredService<GoogleDistanceMatrixRoutingService>(),
            sp.GetRequiredService<IMemoryCache>(),
            sp.GetRequiredService<IOptions<RoutingOptions>>()));
        services.AddScoped<ICommuteService, CommuteService>();
        return services;
    }
}
