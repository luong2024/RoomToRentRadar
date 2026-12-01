using System.Globalization;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Resources.Strings;

namespace RoomToRentRadar.PageModels.Base;

public static class ErrorMessageMapper
{
    private const string AccountLockedCode = "ACCOUNT_LOCKED";
    private const string TimePlaceholder = "{time}";

    public static string Map(Exception? exception, CultureInfo? culture) =>
        TryMapKnown(exception, culture, out var message) ? message : GetFallback(culture);

    /// <summary>
    /// Maps documented <see cref="ApiException"/> error codes and network errors without falling back to generic text.
    /// </summary>
    public static bool TryMapKnown(Exception? exception, CultureInfo? culture, out string message)
    {
        if (exception is not ApiException apiException)
        {
            message = string.Empty;
            return false;
        }

        if (apiException.IsNetworkError)
        {
            message = GetLocalized("Error_NETWORK_ERROR", culture);
            return true;
        }

        var code = apiException.ErrorCode;
        if (string.IsNullOrWhiteSpace(code))
        {
            message = string.Empty;
            return false;
        }

        if (string.Equals(code, AccountLockedCode, StringComparison.Ordinal))
        {
            var template = GetLocalized("Error_ACCOUNT_LOCKED", culture);
            var lockDuration = GetLocalized("Error_LockDuration", culture);
            message = template.Replace(TimePlaceholder, lockDuration, StringComparison.Ordinal);
            return true;
        }

        var localized = GetOptional("Error_" + code, culture);
        if (localized is not null)
        {
            message = localized;
            return true;
        }

        message = string.Empty;
        return false;
    }

    private static string GetFallback(CultureInfo? culture) =>
        GetLocalized("Error_Unexpected", culture);

    private static string GetLocalized(string key, CultureInfo? culture) =>
        GetOptional(key, culture) ?? AppResources.GetString(key, culture);

    private static string? GetOptional(string key, CultureInfo? culture) =>
        AppResources.ResourceManager.GetString(key, culture ?? AppResources.Culture);
}
