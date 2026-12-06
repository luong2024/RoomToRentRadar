using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using RoomToRentRadar.Api.Configuration;
using RoomToRentRadar.Ports.Models.Payments;

namespace RoomToRentRadar.Api.Features.Payments;

public static class PaymentsRateLimitPolicy
{
    public const string Name = "payments";
}

public static class PaymentsCallbackRateLimitPolicy
{
    public const string Name = "payments-callback";
}

public static class PaymentsReadRateLimitPolicy
{
    public const string Name = "payments-read";
}

public static class PaymentsRateLimitingExtensions
{
    public static IServiceCollection AddPaymentsRateLimiting(this IServiceCollection services)
    {
        services.AddRateLimiter(rateLimiter =>
        {
            rateLimiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            rateLimiter.AddPolicy(PaymentsRateLimitPolicy.Name, context =>
            {
                var paymentsOptions = context.RequestServices
                    .GetRequiredService<IOptions<PaymentsOptions>>()
                    .Value;
                var partitionKey = context.User.FindFirstValue(ClaimTypes.NameIdentifier)
                    ?? context.Connection.RemoteIpAddress?.ToString()
                    ?? "unknown";
                return RateLimitPartition.GetFixedWindowLimiter(
                    partitionKey,
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = Math.Max(1, paymentsOptions.RateLimitPerMinute),
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0
                    });
            });
            rateLimiter.AddPolicy(PaymentsCallbackRateLimitPolicy.Name, context =>
            {
                var paymentsOptions = context.RequestServices
                    .GetRequiredService<IOptions<PaymentsOptions>>()
                    .Value;
                var partitionKey = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
                return RateLimitPartition.GetFixedWindowLimiter(
                    partitionKey,
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = Math.Max(1, paymentsOptions.CallbackRateLimitPerMinute),
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0
                    });
            });
            rateLimiter.AddPolicy(PaymentsReadRateLimitPolicy.Name, context =>
            {
                var paymentsOptions = context.RequestServices
                    .GetRequiredService<IOptions<PaymentsOptions>>()
                    .Value;
                var partitionKey = context.User.FindFirstValue(ClaimTypes.NameIdentifier)
                    ?? context.Connection.RemoteIpAddress?.ToString()
                    ?? "unknown";
                return RateLimitPartition.GetFixedWindowLimiter(
                    partitionKey,
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = Math.Max(1, paymentsOptions.ReadRateLimitPerMinute),
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0
                    });
            });
            rateLimiter.OnRejected = RateLimitResponseWriter.WriteRejectionAsync;
        });

        return services;
    }
}
