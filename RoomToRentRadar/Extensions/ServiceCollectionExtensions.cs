using Refit;

namespace RoomToRentRadar.Extensions;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddRadarRefitClient<TApi>(
        this IServiceCollection services,
        int timeoutSeconds = 5)
        where TApi : class
    {
        services
            .AddRefitClient<TApi>()
            .ConfigureHttpClient((provider, client) =>
            {
                client.BaseAddress = provider.GetRequiredService<RadarApiEndpoint>().BaseAddress;
                client.Timeout = TimeSpan.FromSeconds(timeoutSeconds);
            })
            .AddHttpMessageHandler<AuthHeaderHandler>();

        return services;
    }
}
