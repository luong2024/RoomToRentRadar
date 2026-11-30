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
            .ConfigureHttpClient(client =>
            {
                var baseUrl = DeviceInfo.Platform == DevicePlatform.Android
                    ? "http://10.0.2.2:5000"
                    : "http://localhost:5000";
                client.BaseAddress = new Uri(baseUrl);
                client.Timeout = TimeSpan.FromSeconds(timeoutSeconds);
            });

        return services;
    }
}
