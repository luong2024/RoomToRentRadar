using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Services.Navigation.Core;

namespace RoomToRentRadar.Services.Notifications.Core;

/// <summary>
/// Maps FCM notification <c>data</c> payloads (<c>targetType</c>, <c>targetId</c>) to canonical Shell routes
/// (ADR-010, US07, US14). Pure C# so it can be unit-tested without an Android host.
/// </summary>
public static class PushDeepLinkMapper
{
    public static string? TryBuildRoute(string? targetType, string? targetId, string? campusId = null)
    {
        if (string.IsNullOrWhiteSpace(targetType) ||
            !Enum.TryParse<NotificationTargetType>(targetType.Trim(), ignoreCase: true, out var parsed))
        {
            return null;
        }

        return TryBuildRoute(parsed, targetId, campusId);
    }

    public static string? TryBuildRoute(NotificationTargetType? targetType, string? targetId, string? campusId = null)
    {
        var trimmedId = string.IsNullOrWhiteSpace(targetId) ? null : targetId.Trim();
        var trimmedCampus = string.IsNullOrWhiteSpace(campusId) ? null : campusId.Trim();

        return targetType switch
        {
            NotificationTargetType.Room when trimmedId is not null => trimmedCampus is null
                ? $"{AppRoutes.RoomDetail}?roomId={Uri.EscapeDataString(trimmedId)}"
                : $"{AppRoutes.RoomDetail}?roomId={Uri.EscapeDataString(trimmedId)}&campusId={Uri.EscapeDataString(trimmedCampus)}",
            NotificationTargetType.SavedSearch => AppRoutes.SavedSearches,
            NotificationTargetType.Conversation when trimmedId is not null =>
                $"{AppRoutes.ChatConversation}?id={Uri.EscapeDataString(trimmedId)}",
            _ => null
        };
    }
}
