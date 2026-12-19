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

        // ADR-008: media files live on the API host's disk behind the two media ports.
        var effectiveMediaSettings = mediaSettings ?? new MediaSettings();
        services.AddSingleton(effectiveMediaSettings);
        services.AddSingleton<IPhotoStoragePort, LocalDiskPhotoStorageAdapter>();
        services.AddSingleton<IImageProcessorPort>(sp => new SkiaImageProcessorAdapter(sp.GetRequiredService<MediaSettings>()));
        services.AddSingleton<IMediaInventoryPort, LocalDiskMediaInventoryAdapter>();

        // ADR-007 / US09: clock & OpenRouteService routing (mock off by default per GUARDRAILS §1.5.4).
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

        // ADR-009 / T14.1: default no-op realtime chat notifier until T14.2 (SignalR) replaces it.
        services.TryAddSingleton<IRealtimeNotifierPort, NullRealtimeNotifierAdapter>();

        // ADR-010 / US07: in-process event channel + FCM / Mock push adapter (mock off by default per GUARDRAILS §1.5.4).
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

        // BR-AUTH-09 (T13.10): real SMTP email delivery only — no runtime mock adapter.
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

        // ADR-016 / T15.2: fail-closed payment provider until the SePay/Mock adapters arrive in T15.3.
        var effectivePaymentSettings = paymentSettings ?? new PaymentSettings();
        services.AddSingleton(effectivePaymentSettings);
        services.TryAddSingleton<IPaymentProviderPort, UnconfiguredPaymentProviderAdapter>();

        // No IRoomRepository fallback: SQLite is the only datastore (ADR-002).
        // InMemoryRoomRepository still lives in this (production) assembly but is deliberately NOT
        // registered here; only tests construct it directly.

        return services;
    }
}
