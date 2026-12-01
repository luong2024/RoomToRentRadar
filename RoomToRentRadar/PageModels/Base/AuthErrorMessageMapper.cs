using System.Globalization;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Resources.Strings;

namespace RoomToRentRadar.PageModels.Base;

/// <summary>
/// Maps authentication <see cref="ApiException"/> errors using <see cref="ErrorMessageMapper"/>
/// and preserves localized Auth fallbacks for 4xx auth codes outside <c>docs/ui-ux-spec.md</c> §6
/// (e.g., <c>INVALID_TOKEN</c>, <c>FORBIDDEN_ROLE</c>, <c>UNAUTHORIZED</c>).
/// </summary>
public static class AuthErrorMessageMapper
{
    public static string Map(ApiException apiException, string authFallbackKey, CultureInfo? culture = null)
    {
        ArgumentNullException.ThrowIfNull(apiException);
        ArgumentException.ThrowIfNullOrWhiteSpace(authFallbackKey);

        if (ErrorMessageMapper.TryMapKnown(apiException, culture, out var knownMessage))
        {
            return knownMessage;
        }

        var statusCode = (int)apiException.StatusCode;
        if (statusCode is >= 400 and < 500)
        {
            return AppResources.GetString(authFallbackKey, culture);
        }

        return ErrorMessageMapper.Map(apiException, culture);
    }
}
