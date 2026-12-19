using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;

namespace RoomToRentRadar.Api.Helpers;

/// <summary>
/// Resolves the public API base URL used to mint payment launch and return URLs (ADR-016 §8, BR-PAY-05):
/// configured <c>Payments:PublicBaseUrl</c>, then the current request origin, then the local default.
/// </summary>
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
