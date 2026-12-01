using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using RoomToRentRadar.Api.Configuration;
using RoomToRentRadar.Ports.Models.Nearby;

namespace RoomToRentRadar.Api.Features.Nearby;

public static class NearbyRateLimitingExtensions
{
    public static IServiceCollection AddNearbyRateLimiting(this IServiceCollection services)
    {
        services.AddRateLimiter(rateLimiter =>
        {
            rateLimiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            rateLimiter.AddPolicy(NearbyRateLimitPolicy.Name, context =>
            {
                var nearbyOptions = context.RequestServices
                    .GetRequiredService<IOptions<NearbyOptions>>()
                    .Value;

                // Optional authentication: signed-in callers get their own bucket so
                // devices behind one NAT do not share a single quota.
                var userId = context.User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
                var partitionKey = string.IsNullOrEmpty(userId)
                    ? $"ip:{context.Connection.RemoteIpAddress?.ToString() ?? "unknown"}"
                    : $"user:{userId}";

                return RateLimitPartition.GetFixedWindowLimiter(
                    partitionKey,
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = Math.Max(1, nearbyOptions.RateLimitPerMinute),
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0
                    });
            });
            rateLimiter.OnRejected = RateLimitResponseWriter.WriteRejectionAsync;
        });

        return services;
    }
}
