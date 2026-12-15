using CommunityToolkit.Maui;
using RoomToRentRadar.Abstractions.Alerts;
using RoomToRentRadar.Services.Api;

namespace RoomToRentRadar.Features.Alerts
{
    /// <summary>
    /// Self-contained DI &amp; Shell Route registration for US08 Saved Searches &amp; Alerts (T08.1 &amp; T08.2).
    /// </summary>
    public static class AlertsFeatureModule
    {
        public static IServiceCollection AddAlertsFeature(this IServiceCollection services)
        {
            // T08.2: alerts come from the backend Web API (T08.1) through the shared authenticated HttpClient.
            services.AddSingleton<ApiSavedSearchAlertRepository>();
            services.AddSingleton<ISavedSearchAlertRepository>(sp => sp.GetRequiredService<ApiSavedSearchAlertRepository>());
            services.AddTransientWithShellRoute<SearchAlertsPage, SearchAlertsPageModel>(Constants.Routes.SearchAlerts);
            return services;
        }
    }
}
