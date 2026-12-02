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
using RoomToRentRadar.Ports.Models.Nearby;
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
            .AddHttpClient<GooglePlacesProvider>((serviceProvider, client) =>
            {
                var baseUrl = serviceProvider.GetRequiredService<IOptions<NearbyOptions>>()
                    .Value.PlacesApiBaseUrl;
                client.BaseAddress = new Uri(baseUrl.EndsWith('/') ? baseUrl : baseUrl + "/");
                client.Timeout = TimeSpan.FromSeconds(10);
            })
            .AddStandardResilienceHandler(resilience =>
            {
                resilience.AttemptTimeout.Timeout = TimeSpan.FromSeconds(3);
                resilience.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(8);
                resilience.Retry.MaxRetryAttempts = 1;
            });

        services
            .AddHttpClient<OsmPlacesProvider>((serviceProvider, client) =>
            {
                var overpassUrl = serviceProvider.GetRequiredService<IOptions<NearbyOptions>>()
                    .Value.OverpassApiBaseUrl;
                client.BaseAddress = new Uri(overpassUrl);
                client.Timeout = TimeSpan.FromSeconds(35);
                client.DefaultRequestHeaders.UserAgent.ParseAdd(OsmPlacesProvider.UserAgent);
            })
            .AddStandardResilienceHandler(resilience =>
            {
                resilience.AttemptTimeout.Timeout = TimeSpan.FromSeconds(25);
                resilience.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(30);
                resilience.Retry.MaxRetryAttempts = 1;
                // The standard handler requires a sampling duration of at least double the attempt
                // timeout; the 30 s default would fail startup validation for a 25 s attempt.
                resilience.CircuitBreaker.SamplingDuration = TimeSpan.FromSeconds(60);
            });

        services.AddTransient<IPlacesProvider>(serviceProvider =>
        {
            var nearby = serviceProvider.GetRequiredService<IOptions<NearbyOptions>>().Value;
            return nearby.UsesGoogleProvider
                ? serviceProvider.GetRequiredService<GooglePlacesProvider>()
                : serviceProvider.GetRequiredService<OsmPlacesProvider>();
        });

        services.AddHostedService<SavedSearchAlertWorker>();

        return services;
    }
}
