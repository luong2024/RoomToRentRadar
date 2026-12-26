using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RoomToRentRadar.Infrastructure.Adapters.Ai;
using RoomToRentRadar.Infrastructure.Adapters.Events;
using RoomToRentRadar.Infrastructure.Adapters.Mail;
using RoomToRentRadar.Infrastructure.Adapters.Media;
using RoomToRentRadar.Infrastructure.Adapters.Mocks;
using RoomToRentRadar.Infrastructure.Adapters.Notifications;
using RoomToRentRadar.Infrastructure.Adapters.Payments;
using RoomToRentRadar.Infrastructure.Adapters.Push;
using RoomToRentRadar.Infrastructure.Adapters.Routing;
using RoomToRentRadar.Infrastructure.Adapters.Security;
using RoomToRentRadar.Infrastructure.Adapters.Time;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Infrastructure;

public static class DependencyInjection
{
    private static readonly HttpClient SharedRoutingHttpClient = new(new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(5)
    });

    private static readonly HttpClient SharedSepayHttpClient = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5)
    })
    {
        Timeout = TimeSpan.FromSeconds(10)
    };

    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        JwtSettings? jwtSettings = null,
        MediaSettings? mediaSettings = null,
        bool useMockRouting = false,
        RoutingSettings? routingSettings = null,
        bool useMockPush = false,
        PushSettings? pushSettings = null,
        bool useMockGoogleAuth = false,
        GoogleAuthSettings? googleAuthSettings = null,
        MailSettings? mailSettings = null,
        AiAssistantSettings? aiAssistantSettings = null,
        PaymentSettings? paymentSettings = null)
    {
        if (jwtSettings != null)
        {
            services.AddSingleton(jwtSettings);
            services.AddSingleton<IJwtTokenServicePort, JwtTokenServiceAdapter>();
        }

        services.AddSingleton<IPasswordHasherPort, Pbkdf2PasswordHasherAdapter>();
        services.AddSingleton<ISecurityAuditLoggerPort>(sp =>
            new SecurityAuditLoggerAdapter(scopeFactory: sp.GetService<IServiceScopeFactory>()));

        var effectiveGoogleAuthSettings = googleAuthSettings ?? new GoogleAuthSettings();
        services.AddSingleton(effectiveGoogleAuthSettings);
        services.TryAddSingleton<IGoogleJwksProvider>(sp =>
            new GoogleJwksKeyProvider(SharedRoutingHttpClient, sp.GetRequiredService<GoogleAuthSettings>()));
        if (useMockGoogleAuth)
        {
            services.AddSingleton<IGoogleIdTokenVerifierPort, MockGoogleIdTokenVerifierAdapter>();
        }
        else
        {
            services.AddSingleton<IGoogleIdTokenVerifierPort, GoogleIdTokenVerifierAdapter>();
        }

        services.AddSingleton<InMemoryUserRepository>();
        services.TryAddScoped<IUserRepository>(sp => sp.GetRequiredService<InMemoryUserRepository>());
        services.TryAddScoped<ISsoUserLookupRepository>(sp => sp.GetRequiredService<InMemoryUserRepository>());
        services.AddSingleton<InMemoryAuditLogRepository>();
        services.TryAddScoped<IAuditLogRepository>(sp => sp.GetRequiredService<InMemoryAuditLogRepository>());

        var effectiveMediaSettings = mediaSettings ?? new MediaSettings();
        services.AddSingleton(effectiveMediaSettings);
        services.AddSingleton<IPhotoStoragePort, LocalDiskPhotoStorageAdapter>();
        services.AddSingleton<IImageProcessorPort>(sp => new SkiaImageProcessorAdapter(sp.GetRequiredService<MediaSettings>()));
        services.AddSingleton<IMediaInventoryPort, LocalDiskMediaInventoryAdapter>();

        services.TryAddSingleton<IClock, SystemClock>();
        var effectiveRoutingSettings = routingSettings ?? new RoutingSettings();
        services.AddSingleton(effectiveRoutingSettings);
        if (useMockRouting)
        {
            services.TryAddSingleton<ITravelTimePort, MockTravelTimeAdapter>();
            services.TryAddSingleton<IDirectionsPort, MockDirectionsAdapter>();
        }
        else
        {
            services.TryAddSingleton<ITravelTimePort>(sp =>
                new OpenRouteServiceTravelTimeAdapter(SharedRoutingHttpClient, sp.GetRequiredService<RoutingSettings>()));
            services.TryAddSingleton<IDirectionsPort>(sp =>
                new OpenRouteServiceDirectionsAdapter(SharedRoutingHttpClient, sp.GetRequiredService<RoutingSettings>()));
        }

        services.TryAddSingleton<IRealtimeNotifierPort, NullRealtimeNotifierAdapter>();

        services.TryAddSingleton<ChannelDomainEventPublisher>();
        services.TryAddSingleton<IDomainEventPublisher>(sp => sp.GetRequiredService<ChannelDomainEventPublisher>());
        services.TryAddSingleton<IDomainEventChannel>(sp => sp.GetRequiredService<ChannelDomainEventPublisher>());

        var effectivePushSettings = pushSettings ?? new PushSettings();
        services.AddSingleton(effectivePushSettings);
        if (useMockPush)
        {
            services.TryAddSingleton<IPushNotificationPort, MockPushNotificationAdapter>();
        }
        else
        {
            services.TryAddSingleton<IPushNotificationPort, FcmPushNotificationAdapter>();
        }

        var effectiveMailSettings = mailSettings ?? new MailSettings();
        services.AddSingleton(effectiveMailSettings);
        services.TryAddSingleton<IEmailSenderPort, SmtpEmailSenderAdapter>();

        var effectiveAiSettings = aiAssistantSettings ?? new AiAssistantSettings();
        services.AddSingleton(effectiveAiSettings);
        if (effectiveAiSettings.IsMockProvider)
        {
            services.TryAddSingleton<IAiAssistantProviderPort, MockAiAssistantProviderAdapter>();
        }
        else if (string.Equals(effectiveAiSettings.Provider?.Trim(), AiAssistantSettings.GeminiProvider, StringComparison.OrdinalIgnoreCase))
        {
            services.TryAddSingleton<IAiAssistantProviderPort>(sp =>
                new GeminiAiAssistantProviderAdapter(SharedRoutingHttpClient, sp.GetRequiredService<AiAssistantSettings>()));
        }
        else if (string.Equals(effectiveAiSettings.Provider?.Trim(), AiAssistantSettings.OpenAiCompatibleProvider, StringComparison.OrdinalIgnoreCase))
        {
            services.TryAddSingleton<IAiAssistantProviderPort>(sp =>
                new OpenAiCompatibleAiAssistantProviderAdapter(SharedRoutingHttpClient, sp.GetRequiredService<AiAssistantSettings>()));
        }
        else
        {
            services.TryAddSingleton<IAiAssistantProviderPort>(
                new UnconfiguredAiAssistantProviderAdapter(effectiveAiSettings.Provider ?? "Unknown"));
        }

        var effectivePaymentSettings = paymentSettings ?? new PaymentSettings();
        services.AddSingleton(effectivePaymentSettings);
        if (effectivePaymentSettings.UseMockProvider)
        {
            services.TryAddSingleton<MockPaymentScenarioStore>();
        }

        services.TryAddSingleton<IPaymentProviderPort>(sp =>
        {
            var settings = sp.GetRequiredService<PaymentSettings>();
            if (settings.UseMockProvider)
            {
                return new MockPaymentProviderAdapter(
                    settings,
                    sp.GetRequiredService<MockPaymentScenarioStore>());
            }

            if (settings.IsConfigured)
            {
                return new SepayPaymentGatewayAdapter(SharedSepayHttpClient, settings);
            }

            return new UnconfiguredPaymentProviderAdapter();
        });

        return services;
    }
}
