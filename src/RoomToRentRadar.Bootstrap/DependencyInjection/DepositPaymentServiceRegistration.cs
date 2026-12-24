using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using RoomToRentRadar.Adapters.Inbound.WebApi.Contracts;
using RoomToRentRadar.Adapters.Outbound.Payments;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Configurations;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Context;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Application.UseCases.Payments;

namespace RoomToRentRadar.Bootstrap.DependencyInjection;

/// <summary>
/// Isolated composition root registrations for US21 / T21.1 Sandbox Deposit Payments.
/// Keeps all deposit persistence, gateway, rate-limiting, and reconciliation registrations self-contained.
/// </summary>
public static class DepositPaymentServiceRegistration
{
    public static IServiceCollection AddDepositPaymentFeature(
        this IServiceCollection services,
        IConfiguration configuration,
        IWebHostEnvironment? environment = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var mode = configuration["DepositPayment:Mode"] ?? "Gateway";
        if (mode != "Gateway" && !(mode == "Demo" && environment?.EnvironmentName == "Development"))
            throw new InvalidOperationException("DepositPayment:Mode must be Gateway, or Demo in Development.");

        services.TryAddSingleton(TimeProvider.System);

        services.AddSingleton<IValidateOptions<DepositPaymentOptions>, DepositPaymentOptionsValidator>();
        services
            .AddOptions<DepositPaymentOptions>()
            .Bind(configuration.GetSection(DepositPaymentOptions.SectionName))
            .ValidateOnStart();

        services.TryAddSingleton<IDepositTransactionsContainerProvider>(sp =>
        {
            var cosmosOptions = sp.GetRequiredService<IOptions<CosmosDbOptions>>();
            var depositOptions = sp.GetRequiredService<IOptions<DepositPaymentOptions>>().Value;
            return new CosmosDepositTransactionsContainerProvider(cosmosOptions, sp, depositOptions.ContainerName);
        });

        services.TryAddSingleton(sp => new DepositCancellationReconciliationPolicy(TimeSpan.FromHours(
            sp.GetRequiredService<IOptions<DepositPaymentOptions>>().Value.CancelledReconciliationWindowHours)));
        services.TryAddScoped<IDepositTransactionRepository, CosmosDepositTransactionRepository>();

        // Never disable TLS certificate validation on outbound payment gateway calls.
        if (mode == "Demo")
            services.AddScoped<IDepositPaymentGateway, DevelopmentDemoGateway>();
        else
            services.AddHttpClient<IDepositPaymentGateway, MoMoSandboxPaymentGateway>((_, client) =>
        {
            client.Timeout = Timeout.InfiniteTimeSpan;
        });

        services.TryAddScoped<ICreateDepositTransactionUseCase, CreateDepositTransactionUseCase>();
        services.TryAddScoped<IGetDepositTransactionUseCase, GetDepositTransactionUseCase>();
        services.TryAddSingleton(sp =>
        {
            var options = sp.GetRequiredService<IOptions<DepositPaymentOptions>>().Value;
            return new DepositPaymentDetailsSettings(options.Enabled, options.SandboxBankName,
                options.SandboxBankAccountNumber, options.SandboxBankAccountHolder);
        });
        services.TryAddScoped<IGetDepositPaymentDetailsUseCase, GetDepositPaymentDetailsUseCase>();
        services.TryAddScoped<IDepositLookupUseCase, DepositLookupUseCase>();
        services.TryAddScoped<IProcessDepositWebhookUseCase, ProcessDepositWebhookUseCase>();
        services.TryAddScoped<ReconcileDepositTransactionUseCase>();
        services.TryAddScoped<IReconcileDepositTransactionUseCase>(sp =>
            sp.GetRequiredService<ReconcileDepositTransactionUseCase>());
        services.TryAddScoped<IReconcilePendingDepositsUseCase, ReconcilePendingDepositsUseCase>();
        services.TryAddScoped<ICancelDepositTransactionUseCase, CancelDepositTransactionUseCase>();

        services.AddHostedService<DepositReconciliationBackgroundService>();

        services.AddRateLimiter(limiterOptions =>
        {
            AddUserFixedWindowPolicy(
                limiterOptions,
                DepositRateLimitingPolicies.CreateDeposit,
                o => (o.CreatePermitLimit, o.CreateWindowSeconds, 10, 60));

            AddUserFixedWindowPolicy(
                limiterOptions,
                DepositRateLimitingPolicies.ReconcileDeposit,
                o => (o.ReconcilePermitLimit, o.ReconcileWindowSeconds, 10, 60));

            AddIpFixedWindowPolicy(
                limiterOptions,
                DepositRateLimitingPolicies.PaymentWebhook,
                o => (o.WebhookPermitLimit, o.WebhookWindowSeconds, 60, 60));
        });

        return services;
    }

    private static void AddUserFixedWindowPolicy(
        RateLimiterOptions limiterOptions,
        string policyName,
        Func<DepositPaymentOptions, (int PermitLimit, int WindowSeconds, int DefaultPermitLimit, int DefaultWindowSeconds)> selector)
    {
        limiterOptions.AddPolicy(policyName, httpContext =>
        {
            var options = httpContext.RequestServices.GetRequiredService<IOptions<DepositPaymentOptions>>().Value;
            var (rawPermit, rawWindow, defaultPermit, defaultWindow) = selector(options);
            var permitLimit = rawPermit > 0 ? rawPermit : defaultPermit;
            var windowSeconds = rawWindow > 0 ? rawWindow : defaultWindow;

            var claim = httpContext.User.FindFirst("sub")?.Value
                ?? httpContext.User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            var partitionKey = Guid.TryParse(claim, out var userId) && userId != Guid.Empty
                ? $"user:{userId:N}"
                : $"ip:{httpContext.Connection.RemoteIpAddress?.ToString() ?? "local-client"}";

            return RateLimitPartition.GetFixedWindowLimiter(
                partitionKey,
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = permitLimit,
                    Window = TimeSpan.FromSeconds(windowSeconds),
                    QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                    QueueLimit = 0,
                    AutoReplenishment = true
                });
        });
    }

    private static void AddIpFixedWindowPolicy(
        RateLimiterOptions limiterOptions,
        string policyName,
        Func<DepositPaymentOptions, (int PermitLimit, int WindowSeconds, int DefaultPermitLimit, int DefaultWindowSeconds)> selector)
    {
        limiterOptions.AddPolicy(policyName, httpContext =>
        {
            var options = httpContext.RequestServices.GetRequiredService<IOptions<DepositPaymentOptions>>().Value;
            var (rawPermit, rawWindow, defaultPermit, defaultWindow) = selector(options);
            var permitLimit = rawPermit > 0 ? rawPermit : defaultPermit;
            var windowSeconds = rawWindow > 0 ? rawWindow : defaultWindow;
            var partitionKey = $"ip:{httpContext.Connection.RemoteIpAddress?.ToString() ?? "local-client"}";

            return RateLimitPartition.GetFixedWindowLimiter(
                partitionKey,
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = permitLimit,
                    Window = TimeSpan.FromSeconds(windowSeconds),
                    QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                    QueueLimit = 0,
                    AutoReplenishment = true
                });
        });
    }
}
