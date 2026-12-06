using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using RoomToRentRadar.Api.Configuration;
using RoomToRentRadar.Ports.Models.Chat;

namespace RoomToRentRadar.Api.Features.Chat;

public static class ChatRateLimitingExtensions
{
    public static IServiceCollection AddChatRateLimiting(this IServiceCollection services)
    {
        services.AddRateLimiter(rateLimiter =>
        {
            rateLimiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            rateLimiter.AddPolicy(ChatRateLimitPolicy.Name, context =>
            {
                var chatOptions = context.RequestServices
                    .GetRequiredService<IOptions<ChatAiOptions>>()
                    .Value;

                var userId = context.User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
                var partitionKey = string.IsNullOrEmpty(userId)
                    ? $"ip:{context.Connection.RemoteIpAddress?.ToString() ?? "unknown"}"
                    : $"user:{userId}";

                return RateLimitPartition.GetFixedWindowLimiter(
                    partitionKey,
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = Math.Max(1, chatOptions.RateLimitPerMinute),
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0
                    });
            });
            rateLimiter.OnRejected = RateLimitResponseWriter.WriteRejectionAsync;
        });

        return services;
    }
}
