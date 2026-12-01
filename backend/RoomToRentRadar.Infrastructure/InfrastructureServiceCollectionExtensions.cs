using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using RoomToRentRadar.Infrastructure.Auth;
using RoomToRentRadar.Infrastructure.BackgroundJobs;
using RoomToRentRadar.Infrastructure.Email;
using RoomToRentRadar.Infrastructure.Photos;
using RoomToRentRadar.Infrastructure.Places;
using RoomToRentRadar.Infrastructure.Travel;
using RoomToRentRadar.Ports.Models.Places;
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
        services.Configure<PlacesOptions>(configuration.GetSection(PlacesOptions.SectionName));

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

        services
            .AddHttpClient<IPlacesProvider, GooglePlacesProvider>((serviceProvider, client) =>
            {
                var placesOptions = serviceProvider
                    .GetRequiredService<IOptions<PlacesOptions>>()
                    .Value;
                // The base URL is configurable so tests and local E2E runs can
                // point the adapter at a stub instead of the real provider.
                var baseUrl = placesOptions.GooglePlacesBaseUrl;
                client.BaseAddress = new Uri(
                    baseUrl.EndsWith('/') ? baseUrl : baseUrl + "/",
                    UriKind.Absolute);
                client.Timeout = TimeSpan.FromSeconds(10);
            })
            .AddStandardResilienceHandler(resilience =>
            {
                resilience.AttemptTimeout.Timeout = TimeSpan.FromSeconds(3);
                resilience.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(8);
                resilience.Retry.MaxRetryAttempts = 1;
            });

        services.AddHostedService<SavedSearchAlertWorker>();

        return services;
    }
}
