using Microsoft.Extensions.DependencyInjection;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Http;
using RoomToRentRadar.Client.Adapters.Mocks;
using RoomToRentRadar.Client.Adapters.Realtime;
using RoomToRentRadar.Client.Adapters.Session;

namespace RoomToRentRadar.Client.Adapters;

public static partial class DependencyInjection
{
    public static IServiceCollection AddClientAdapters(this IServiceCollection services, ApiOptions options)
        => AddClientAdapters(services, options, ClientBuildInfo.IsDebugBuild);

    internal static IServiceCollection AddClientAdapters(this IServiceCollection services, ApiOptions options, bool isDebugBuild)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        MockGuard.EnsureAllowed(options.UseMocks, isDebugBuild);

        services.AddSingleton(options);
        services.AddSingleton<SessionEvents>();
        services.AddSingleton<ISessionEvents>(sp => sp.GetRequiredService<SessionEvents>());
        services.AddSingleton<TokenRefreshCoordinator>();
        services.AddTransient<AuthTokenHandler>();
        services.AddTransient<NetworkErrorHandler>();

        services.AddHttpClient(ApiClientNames.Refresh, client =>
        {
            client.BaseAddress = options.BaseUrl;
            client.Timeout = options.Timeout + TimeSpan.FromSeconds(5);
        }).AddHttpMessageHandler<NetworkErrorHandler>();

        AddApiHttpClient<IAuthGateway, HttpAuthGateway>(services, options);
        AddFeatureGateways(services, options);
        services.AddSingleton<IChatRealtimeConnection, SignalRChatConnection>();

        return services;
    }

    private static void EnsureApiHttpClient<TService, TImpl>(IServiceCollection services, ApiOptions options)
        where TService : class
        where TImpl : class, TService
    {
        if (services.Any(descriptor => descriptor.ServiceType == typeof(TService)))
        {
            return;
        }

        AddApiHttpClient<TService, TImpl>(services, options);
    }

    private static IHttpClientBuilder AddApiHttpClient<TService, TImpl>(IServiceCollection services, ApiOptions options)
        where TService : class
        where TImpl : class, TService
    {
        return services.AddHttpClient<TService, TImpl>(client =>
            {
                client.BaseAddress = options.BaseUrl;
                client.Timeout = options.Timeout + TimeSpan.FromSeconds(5);
            })
            .AddHttpMessageHandler<NetworkErrorHandler>()
            .AddHttpMessageHandler<AuthTokenHandler>();
    }
}
