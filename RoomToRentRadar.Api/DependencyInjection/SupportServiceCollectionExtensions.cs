using RoomToRentRadar.Api.Repositories;
using RoomToRentRadar.Api.Services.Support;

namespace RoomToRentRadar.Api.DependencyInjection;

/// <summary>US15 / T15.2 — đăng ký góp ý / FAQ / hộp thư hỗ trợ.</summary>
public static class SupportServiceCollectionExtensions
{
    public static IServiceCollection AddSupportFeedback(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<SupportOptions>(configuration.GetSection(SupportOptions.SectionName));
        services.AddSingleton<ISupportFeedbackRepository, InMemorySupportFeedbackRepository>();
        services.AddSingleton<ISupportInboxSender, LoggingSupportInboxSender>();
        services.AddScoped<ISupportFeedbackService, SupportFeedbackService>();
        return services;
    }
}
