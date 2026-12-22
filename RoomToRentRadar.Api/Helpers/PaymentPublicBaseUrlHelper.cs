using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;

namespace RoomToRentRadar.Api.Helpers;

public static class PaymentPublicBaseUrlHelper
{
    private const string PublicBaseUrlKey = "Payments:PublicBaseUrl";
    private const string DefaultPublicBaseUrl = "http://localhost:5000";

    public static string Resolve(IConfiguration configuration, HttpContext? httpContext)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var configured = configuration[PublicBaseUrlKey];
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured.Trim().TrimEnd('/');
        }

        if (httpContext is not null &&
            !string.IsNullOrWhiteSpace(httpContext.Request.Scheme) &&
            httpContext.Request.Host.HasValue)
        {
            return $"{httpContext.Request.Scheme}://{httpContext.Request.Host}".TrimEnd('/');
        }

        return DefaultPublicBaseUrl;
    }
}
