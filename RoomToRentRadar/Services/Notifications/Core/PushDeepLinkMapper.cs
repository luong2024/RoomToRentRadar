using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Services.Navigation.Core;

namespace RoomToRentRadar.Services.Notifications.Core;

/// <summary>
/// Maps push notification / inbox payloads to Shell navigation routes (ADR-010, US07, US14 AC2).
/// Pure C# for unit testing without MAUI/Android runtime dependencies.
/// </summary>
public static class PushDeepLinkMapper
{
    public static string? TryBuildRoute(string? targetTypeRaw, string? targetId, string? campusId = null)
    {
        if (string.IsNullOrWhiteSpace(targetTypeRaw) ||
            !Enum.TryParse<NotificationTargetType>(targetTypeRaw.Trim(), ignoreCase: true, out var targetType))
        {
            return null;
        }

        return TryBuildRoute(targetType, targetId, campusId);
    }

    public static string? TryBuildRoute(NotificationTargetType? targetType, string? targetId, string? campusId = null)
    {
        switch (targetType)
        {
            case NotificationTargetType.Room when !string.IsNullOrWhiteSpace(targetId):
            {
                var escapedRoom = Uri.EscapeDataString(targetId.Trim());
                return string.IsNullOrWhiteSpace(campusId)
                    ? $"{AppRoutes.RoomDetail}?roomId={escapedRoom}"
                    : $"{AppRoutes.RoomDetail}?roomId={escapedRoom}&campusId={Uri.EscapeDataString(campusId.Trim())}";
            }
            case NotificationTargetType.SavedSearch:
                return AppRoutes.SavedSearches;
            case NotificationTargetType.Conversation when !string.IsNullOrWhiteSpace(targetId):
                return $"{AppRoutes.ChatConversation}?id={Uri.EscapeDataString(targetId.Trim())}";
            case NotificationTargetType.Report:
                return string.IsNullOrWhiteSpace(targetId)
                    ? AppRoutes.MyReports
                    : $"{AppRoutes.MyReports}?reportId={Uri.EscapeDataString(targetId.Trim())}";
            default:
                return null;
        }
    }

    /// <summary>
    /// Filters a cold-start pending deep-link route by session state so guests can still open
    /// public room details while auth-only destinations are dropped instead of lingering statically.
    /// </summary>
    public static string? ResolvePendingRouteForSession(string? pendingRoute, bool isSignedIn)
    {
        if (string.IsNullOrWhiteSpace(pendingRoute))
        {
            return null;
        }

        var normalized = pendingRoute.Trim();
        if (isSignedIn)
        {
            return normalized;
        }

        return IsGuestAccessibleRoute(normalized) ? normalized : null;
    }

    private static bool IsGuestAccessibleRoute(string route) =>
        string.Equals(route, AppRoutes.RoomDetail, StringComparison.Ordinal) ||
        route.StartsWith(AppRoutes.RoomDetail + "?", StringComparison.Ordinal);
}
