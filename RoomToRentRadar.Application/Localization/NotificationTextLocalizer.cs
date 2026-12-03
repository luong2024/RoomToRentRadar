using System.Globalization;
using System.Resources;
using RoomToRentRadar.Domain.Aggregates;

namespace RoomToRentRadar.Application.Localization;

/// <summary>
/// Renders server-generated notification titles and bodies in the recipient's <see cref="User.PreferredLanguage"/>
/// at creation time (BR-I18N-04, <c>docs/system-architecture.md</c> §7.6).
/// </summary>
internal static class NotificationTextLocalizer
{
    private static readonly ResourceManager ResourceManager = new(
        "RoomToRentRadar.Application.Resources.NotificationTexts",
        typeof(NotificationTextLocalizer).Assembly);

    public static (string Title, string Body) FormatNewListingMatch(
        string? preferredLanguage,
        string savedSearchName,
        string roomTitle,
        long monthlyRentVnd,
        double areaM2)
    {
        var culture = ResolveCulture(preferredLanguage);

        var titleTemplate = ResourceManager.GetString("NewListingMatch_Title", culture)
            ?? "New room matching \"{0}\"";
        var bodyTemplate = ResourceManager.GetString("NewListingMatch_Body", culture)
            ?? "{0} · {1} ₫/mo · {2} m²";

        var title = string.Format(culture, titleTemplate, savedSearchName);
        var formattedRent = monthlyRentVnd.ToString("N0", culture);
        var formattedArea = areaM2.ToString("0.#", culture);
        var body = string.Format(culture, bodyTemplate, roomTitle, formattedRent, formattedArea);

        return (title, body);
    }

    public static (string Title, string Body) FormatNewMessage(
        string? preferredLanguage,
        string senderDisplayName,
        string messagePreview)
    {
        var culture = ResolveCulture(preferredLanguage);

        var titleTemplate = ResourceManager.GetString("NewMessage_Title", culture)
            ?? "New message from {0}";
        var title = string.Format(culture, titleTemplate, senderDisplayName);

        return (title, messagePreview);
    }

    private static CultureInfo ResolveCulture(string? preferredLanguage) =>
        string.Equals(preferredLanguage, "vi", StringComparison.OrdinalIgnoreCase)
            ? CultureInfo.GetCultureInfo("vi-VN")
            : CultureInfo.GetCultureInfo("en-US");
}
