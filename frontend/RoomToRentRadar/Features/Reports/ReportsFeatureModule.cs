using CommunityToolkit.Maui;
using RoomToRentRadar.Services.Api;

namespace RoomToRentRadar.Features.Reports
{
    /// <summary>
    /// Self-contained DI &amp; Shell Route registration for US13 Listing Reports &amp; Moderation (T13.1 &amp; T13.2).
    /// </summary>
    public static class ReportsFeatureModule
    {
        public static IServiceCollection AddReportsFeature(this IServiceCollection services)
        {
            // T13.2: reports go to the backend Web API (T13.1) through the shared authenticated HttpClient.
            services.AddSingleton<IListingReportRepository, ApiListingReportRepository>();
            services.AddTransientWithShellRoute<ReportListingModalPage, ReportListingPageModel>(Constants.Routes.ReportListing);
            return services;
        }
    }
}
