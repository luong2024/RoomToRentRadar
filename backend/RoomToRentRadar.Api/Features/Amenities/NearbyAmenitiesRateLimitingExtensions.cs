using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using RoomToRentRadar.Api.Configuration;
using RoomToRentRadar.Ports.Models.Amenities;

namespace RoomToRentRadar.Api.Features.Amenities;

public static class NearbyAmenitiesRateLimitingExtensions
{
    public static IServiceCollection AddNearbyAmenitiesRateLimiting(
        this IServiceCollection services)
    {
        services.AddRateLimiter(rateLimiter =>
        {
            rateLimiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            rateLimiter.AddPolicy(NearbyAmenitiesRateLimitPolicy.Name, context =>
            {
                var options = context.RequestServices
                    .GetRequiredService<IOptions<NearbyAmenitiesOptions>>()
                    .Value;

                // Signed-in callers are limited per account; anonymous callers per IP.
                var partitionKey = context.User.Identity?.IsAuthenticated == true
                    ? context.User.FindFirstValue(ClaimTypes.NameIdentifier)
                    : null;
                partitionKey ??= context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

                return RateLimitPartition.GetFixedWindowLimiter(
                    partitionKey,
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = Math.Max(1, options.RateLimitPerMinute),
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0
                    });
            });
            rateLimiter.OnRejected = RateLimitResponseWriter.WriteRejectionAsync;
        });

        return services;
    }
}
