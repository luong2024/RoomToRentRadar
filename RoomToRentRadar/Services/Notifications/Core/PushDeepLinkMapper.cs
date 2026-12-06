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
            default:
                return null;
        }
    }
}
