using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using RoomToRentRadar.Infrastructure.Auth;
using RoomToRentRadar.Infrastructure.BackgroundJobs;
using RoomToRentRadar.Infrastructure.Chat;
using RoomToRentRadar.Infrastructure.Email;
using RoomToRentRadar.Infrastructure.Payments;
using RoomToRentRadar.Infrastructure.Photos;
using RoomToRentRadar.Infrastructure.Places;
using RoomToRentRadar.Infrastructure.Travel;
using RoomToRentRadar.Ports.Models.Chat;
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
        services.Configure<ChatAiOptions>(configuration.GetSection(ChatAiOptions.SectionName));
        services.AddSingleton(sp => sp.GetRequiredService<IOptions<ChatAiOptions>>().Value);

        var chatAiOptions = configuration.GetSection(ChatAiOptions.SectionName).Get<ChatAiOptions>()
            ?? new ChatAiOptions();
        var chatTimeoutSeconds = Math.Clamp(chatAiOptions.TimeoutSeconds, 1, 120);
        var chatAttemptTimeout = TimeSpan.FromSeconds(chatTimeoutSeconds);

        services
            .AddHttpClient<IListingChatAiResponder, GeminiListingChatResponder>((serviceProvider, client) =>
            {
                var currentTimeoutSeconds = Math.Clamp(
                    serviceProvider.GetRequiredService<IOptions<ChatAiOptions>>().Value.TimeoutSeconds,
                    1,
                    120);
                client.BaseAddress = new Uri("https://generativelanguage.googleapis.com/");
                client.Timeout = TimeSpan.FromSeconds(currentTimeoutSeconds + 2);
            })
            .AddStandardResilienceHandler(resilience =>
            {
                resilience.AttemptTimeout.Timeout = chatAttemptTimeout;
                resilience.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(chatTimeoutSeconds + 1);
                resilience.Retry.MaxRetryAttempts = 1;
                resilience.CircuitBreaker.SamplingDuration = TimeSpan.FromSeconds(
                    Math.Max(30, chatTimeoutSeconds * 2));
            });

        services.Configure<PaymentsOptions>(configuration.GetSection(PaymentsOptions.SectionName));

        services.AddHttpClient(SePayPaymentGateway.HttpClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(5);
        });
        services.AddSingleton<IPaymentGateway, SePayPaymentGateway>();
        services.AddSingleton<IPaymentCheckoutGateway>(sp => sp.GetRequiredService<IPaymentGateway>());
        services.AddSingleton<IPaymentIpnVerifier>(sp => sp.GetRequiredService<IPaymentGateway>());
        services.AddSingleton<IPaymentStatusReader>(sp => sp.GetRequiredService<IPaymentGateway>());

        services.Configure<GooglePlacesOptions>(configuration.GetSection(NearbyOptions.SectionName));
        services.Configure<OsmOverpassOptions>(configuration.GetSection(NearbyOptions.SectionName));

        // Provider endpoints are validated here so a misconfigured URI fails at startup
        // instead of on the first nearby-amenities request.
        var nearbySection = configuration.GetSection(NearbyOptions.SectionName);
        var placesBaseUrl = nearbySection["PlacesApiBaseUrl"] ?? GooglePlacesOptions.DefaultBaseUrl;
        if (!Uri.TryCreate(placesBaseUrl, UriKind.Absolute, out _))
        {
            throw new InvalidOperationException(
                $"NearbyPlaces:PlacesApiBaseUrl '{placesBaseUrl}' is not a valid absolute URI.");
        }

        var overpassBaseUrl = nearbySection["OverpassApiBaseUrl"] ?? OsmOverpassOptions.DefaultBaseUrl;
        if (!Uri.TryCreate(overpassBaseUrl, UriKind.Absolute, out _))
        {
            throw new InvalidOperationException(
                $"NearbyPlaces:OverpassApiBaseUrl '{overpassBaseUrl}' is not a valid absolute URI.");
        }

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
                var baseUrl = serviceProvider.GetRequiredService<IOptions<GooglePlacesOptions>>()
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
                var overpassUrl = serviceProvider.GetRequiredService<IOptions<OsmOverpassOptions>>()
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
            var apiKey = serviceProvider.GetRequiredService<IOptions<GooglePlacesOptions>>()
                .Value.PlacesApiKey;
            return PlacesProviderSelector.UsesGoogleProvider(nearby.Provider, apiKey)
                ? serviceProvider.GetRequiredService<GooglePlacesProvider>()
                : serviceProvider.GetRequiredService<OsmPlacesProvider>();
        });

        services.AddHostedService<SavedSearchAlertWorker>();
        services.AddHostedService<PaymentExpiryWorker>();

        return services;
    }
}
