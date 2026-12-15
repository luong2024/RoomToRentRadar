using System.Globalization;
using System.Resources;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Enums;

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

    public static (string Title, string Body) FormatListingApproved(
        string? preferredLanguage,
        string roomTitle)
    {
        var culture = ResolveCulture(preferredLanguage);

        var titleTemplate = ResourceManager.GetString("ListingApproved_Title", culture)
            ?? "Listing approved";
        var bodyTemplate = ResourceManager.GetString("ListingApproved_Body", culture)
            ?? "Your listing \"{0}\" has been approved and is now live.";

        return (
            titleTemplate,
            string.Format(culture, bodyTemplate, roomTitle));
    }

    public static (string Title, string Body) FormatListingRejected(
        string? preferredLanguage,
        string roomTitle,
        string reason)
    {
        var culture = ResolveCulture(preferredLanguage);

        var titleTemplate = ResourceManager.GetString("ListingRejected_Title", culture)
            ?? "Listing rejected";
        var bodyTemplate = ResourceManager.GetString("ListingRejected_Body", culture)
            ?? "Your listing \"{0}\" was rejected. Reason: {1}";

        return (
            titleTemplate,
            string.Format(culture, bodyTemplate, roomTitle, reason));
    }

    public static (string Title, string Body) FormatListingSuspended(
        string? preferredLanguage,
        string roomTitle,
        string reason)
    {
        var culture = ResolveCulture(preferredLanguage);

        var titleTemplate = ResourceManager.GetString("ListingSuspended_Title", culture)
            ?? "Listing suspended";
        var bodyTemplate = ResourceManager.GetString("ListingSuspended_Body", culture)
            ?? "Your listing \"{0}\" was suspended. Reason: {1}";

        return (
            titleTemplate,
            string.Format(culture, bodyTemplate, roomTitle, reason));
    }

    public static (string Title, string Body) FormatLandlordApproved(string? preferredLanguage)
    {
        var culture = ResolveCulture(preferredLanguage);

        var title = ResourceManager.GetString("LandlordApproved_Title", culture)
            ?? "Landlord account verified";
        var body = ResourceManager.GetString("LandlordApproved_Body", culture)
            ?? "Your landlord account has been verified. You can now publish room listings.";

        return (title, body);
    }

    public static (string Title, string Body) FormatLandlordRejected(
        string? preferredLanguage,
        string reason)
    {
        var culture = ResolveCulture(preferredLanguage);

        var title = ResourceManager.GetString("LandlordRejected_Title", culture)
            ?? "Landlord registration rejected";
        var bodyTemplate = ResourceManager.GetString("LandlordRejected_Body", culture)
            ?? "Your landlord registration was rejected. Reason: {0}";

        return (title, string.Format(culture, bodyTemplate, reason));
    }

    public static (string Title, string Body) FormatReportResolvedForReporter(
        string? preferredLanguage,
        string targetSummary,
        ReportResolution resolution,
        ReportTargetType targetType = ReportTargetType.Listing)
    {
        var culture = ResolveCulture(preferredLanguage);

        var titleTemplate = ResourceManager.GetString("ReportResolved_Reporter_Title", culture)
            ?? "Report reviewed";

        var (bodyKey, fallbackBody) = (targetType, resolution) switch
        {
            (ReportTargetType.User, ReportResolution.ActionTaken) => (
                "ReportResolved_Reporter_User_ActionTaken_Body",
                "Your report against \"{0}\" has been reviewed and action was taken."),
            (ReportTargetType.User, _) => (
                "ReportResolved_Reporter_User_Dismissed_Body",
                "Your report against \"{0}\" has been reviewed and dismissed."),
            (_, ReportResolution.ActionTaken) => (
                "ReportResolved_Reporter_ActionTaken_Body",
                "Your report for \"{0}\" has been reviewed and action was taken."),
            _ => (
                "ReportResolved_Reporter_Dismissed_Body",
                "Your report for \"{0}\" has been reviewed and dismissed.")
        };

        var bodyTemplate = ResourceManager.GetString(bodyKey, culture) ?? fallbackBody;

        return (
            titleTemplate,
            string.Format(culture, bodyTemplate, targetSummary));
    }

    public static (string Title, string Body) FormatReportWarningForReportedUser(
        string? preferredLanguage,
        string note)
    {
        var culture = ResolveCulture(preferredLanguage);

        var titleTemplate = ResourceManager.GetString("ReportResolved_UserWarning_Title", culture)
            ?? "Account moderation notice";
        var bodyTemplate = ResourceManager.GetString("ReportResolved_UserWarning_Body", culture)
            ?? "A report regarding your account was upheld. Note: {0}";

        return (
            titleTemplate,
            string.Format(culture, bodyTemplate, note));
    }

    public static (string Title, string Body) FormatReportUserLocked(
        string? preferredLanguage,
        string reason)
    {
        var culture = ResolveCulture(preferredLanguage);

        var titleTemplate = ResourceManager.GetString("ReportResolved_UserLocked_Title", culture)
            ?? "Account locked";
        var bodyTemplate = ResourceManager.GetString("ReportResolved_UserLocked_Body", culture)
            ?? "Your account was locked following a moderation report. Reason: {0}";

        return (
            titleTemplate,
            string.Format(culture, bodyTemplate, reason));
    }

    public static (string Title, string Body) FormatReportActionForLandlord(
        string? preferredLanguage,
        string roomTitle,
        string note)
    {
        var culture = ResolveCulture(preferredLanguage);

        var titleTemplate = ResourceManager.GetString("ReportResolved_LandlordFix_Title", culture)
            ?? "Action required on your listing";
        var bodyTemplate = ResourceManager.GetString("ReportResolved_LandlordFix_Body", culture)
            ?? "A report on \"{0}\" was upheld. Please review and update your listing. Note: {1}";

        return (
            titleTemplate,
            string.Format(culture, bodyTemplate, roomTitle, note));
    }

    private static CultureInfo ResolveCulture(string? preferredLanguage) =>
        string.Equals(preferredLanguage, "vi", StringComparison.OrdinalIgnoreCase)
            ? CultureInfo.GetCultureInfo("vi-VN")
            : CultureInfo.GetCultureInfo("en-US");
}
