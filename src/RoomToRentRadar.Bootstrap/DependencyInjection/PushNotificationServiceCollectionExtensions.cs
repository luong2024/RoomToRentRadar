using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using RoomToRentRadar.Adapters.Inbound.Background;
using RoomToRentRadar.Adapters.Outbound.Notifications;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Application.UseCases.Notifications;

namespace RoomToRentRadar.Bootstrap.DependencyInjection;

public static class PushNotificationServiceCollectionExtensions
{
    public static IServiceCollection AddPushNotificationsFeature(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.Configure<PushNotificationsOptions>(
            configuration.GetSection(PushNotificationsOptions.SectionName));

        services.AddSingleton<IPushDeviceRepository, CosmosPushDeviceRepository>();
        services.AddSingleton<IUserNotificationSettingsRepository, CosmosUserNotificationSettingsRepository>();
        services.AddSingleton<IListingAlertCheckpointRepository, CosmosListingAlertCheckpointRepository>();
        services.AddScoped<IRecentDisplayableRoomsReader, RecentDisplayableRoomsReader>();
        services.AddSingleton<IAlertNotificationPayloadBuilder, AlertNotificationPayloadBuilder>();

        var pushOptions = configuration
            .GetSection(PushNotificationsOptions.SectionName)
            .Get<PushNotificationsOptions>() ?? new PushNotificationsOptions();

        var hasFcmServiceAccount = !string.IsNullOrWhiteSpace(pushOptions.FcmServiceAccountJsonPath);
        var hasStaticFcmToken = !string.IsNullOrWhiteSpace(pushOptions.FcmProjectId) &&
                                !string.IsNullOrWhiteSpace(pushOptions.FcmAccessToken);

        if (string.Equals(pushOptions.Provider, "Fcm", StringComparison.OrdinalIgnoreCase) &&
            (hasFcmServiceAccount || hasStaticFcmToken))
        {
            services.AddHttpClient<IFcmAccessTokenProvider, FcmAccessTokenProvider>(client =>
            {
                client.Timeout = TimeSpan.FromSeconds(Math.Clamp(pushOptions.TimeoutSeconds, 2, 60));
            });

            services.AddHttpClient<IPushNotificationSender, FcmPushNotificationSender>((sp, client) =>
            {
                var opts = sp.GetRequiredService<IOptions<PushNotificationsOptions>>().Value;
                var baseUrl = string.IsNullOrWhiteSpace(opts.FcmBaseUrl)
                    ? "https://fcm.googleapis.com/"
                    : opts.FcmBaseUrl;
                client.BaseAddress = new Uri(baseUrl, UriKind.Absolute);
                client.Timeout = TimeSpan.FromSeconds(Math.Clamp(opts.TimeoutSeconds, 2, 60));
            });
        }
        else
        {
            services.AddSingleton<IPushNotificationSender, FallbackPushNotificationSender>();
        }

        services.AddScoped<IGetPushDeviceOwnershipVersionUseCase, GetPushDeviceOwnershipVersionUseCase>();
        services.AddScoped<IRegisterPushDeviceUseCase, RegisterPushDeviceUseCase>();
        services.AddScoped<IUnregisterPushDeviceUseCase, UnregisterPushDeviceUseCase>();
        services.AddScoped<IGetNotificationSettingsUseCase, GetNotificationSettingsUseCase>();
        services.AddScoped<IUpdateNotificationSettingsUseCase, UpdateNotificationSettingsUseCase>();
        services.AddScoped<IGetMyAlertHistoryUseCase, GetMyAlertHistoryUseCase>();
        services.AddScoped<IDispatchListingAlertsUseCase, DispatchListingAlertsUseCase>();

        services.AddHostedService<ListingAlertBackgroundService>();

        return services;
    }
}
