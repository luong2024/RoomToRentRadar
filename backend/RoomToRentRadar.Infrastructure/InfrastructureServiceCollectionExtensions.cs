using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using RoomToRentRadar.Infrastructure.Auth;
using RoomToRentRadar.Infrastructure.BackgroundJobs;
using RoomToRentRadar.Infrastructure.Email;
using RoomToRentRadar.Infrastructure.Payments;
using RoomToRentRadar.Infrastructure.Photos;
using RoomToRentRadar.Infrastructure.Places;
using RoomToRentRadar.Infrastructure.Travel;
using RoomToRentRadar.Ports.Models.Nearby;
using RoomToRentRadar.Ports.Models.Payments;
using RoomToRentRadar.Ports.Models.SavedSearches;
using RoomToRentRadar.Ports.Models.Travel;
using RoomToRentRadar.Ports.Outbound.Services;

namespace RoomToRentRadar.Infrastructure;

public static class InfrastructureServiceCollectionExtensions
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddSingleton<IPasswordHasher, PasswordHasher>();
        services.AddSingleton<ITokenGenerator, TokenGenerator>();
        services.AddSingleton<IOtpGenerator, OtpGenerator>();
        services.AddSingleton<IEmailSender>(serviceProvider =>
            serviceProvider.GetRequiredService<SmtpEmailOptions>().IsConfigured
                ? ActivatorUtilities.CreateInstance<SmtpEmailSender>(serviceProvider)
                : ActivatorUtilities.CreateInstance<FileEmailSender>(serviceProvider));

        services.AddSingleton(serviceProvider => PhotoStorageOptions.Resolve(
            configuration[PhotoStorageOptions.ConfigKey],
            serviceProvider.GetRequiredService<IHostEnvironment>().ContentRootPath));
        services.AddSingleton<IPhotoStorage, PhotoStorage>();
        services.AddSingleton<IPhotoProcessor, PhotoProcessor>();

        services.Configure<AlertsOptions>(configuration.GetSection(AlertsOptions.SectionName));
        services.Configure<TravelOptions>(configuration.GetSection(TravelOptions.SectionName));
        services.Configure<NearbyOptions>(configuration.GetSection(NearbyOptions.SectionName));
        services.Configure<PaymentsOptions>(configuration.GetSection(PaymentsOptions.SectionName));

        services.AddHttpClient(SePayPaymentGateway.HttpClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(5);
        });
        services.AddSingleton<IPaymentGateway, SePayPaymentGateway>();

        services
            .AddHttpClient<IRoutingEstimatesProvider, GoogleRoutesEstimatesProvider>(client =>
            {
                client.BaseAddress = new Uri("https://routes.googleapis.com/");
                client.Timeout = TimeSpan.FromSeconds(10);
            })
            .AddStandardResilienceHandler(resilience =>
            {
                resilience.AttemptTimeout.Timeout = TimeSpan.FromSeconds(3);
                resilience.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(8);
                resilience.Retry.MaxRetryAttempts = 1;
            });

        services.AddSingleton<PlacesQuotaGuard>();
        services
            .AddHttpClient<IPlacesProvider, GooglePlacesProvider>(client =>
            {
                client.BaseAddress = new Uri("https://places.googleapis.com/");
                client.Timeout = TimeSpan.FromSeconds(10);
            })
            .AddStandardResilienceHandler(resilience =>
            {
                resilience.AttemptTimeout.Timeout = TimeSpan.FromSeconds(3);
                resilience.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(8);
                resilience.Retry.MaxRetryAttempts = 1;
            });

        services.AddHostedService<SavedSearchAlertWorker>();
        services.AddHostedService<PaymentExpiryWorker>();

        return services;
    }
}
