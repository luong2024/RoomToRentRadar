using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Services.Notifications.Core;

namespace RoomToRentRadarUnitTests.Notifications;

/// <summary>
/// US14 AC2 / US07 / ADR-010: verifies push notification deep-link routing from FCM/inbox payloads.
/// </summary>
[TestFixture]
public class PushDeepLinkMapperTests
{
    [Test]
    public void TryBuildRoute_ConversationTarget_ReturnsEscapedConversationRoute()
    {
        var route = PushDeepLinkMapper.TryBuildRoute("Conversation", "conv 123");

        Assert.That(route, Is.EqualTo("chat/conversation?id=conv%20123"));
    }

    [Test]
    public void TryBuildRoute_RoomTargetWithAndWithoutCampus_ReturnsRoomDetailRoute()
    {
        var withCampus = PushDeepLinkMapper.TryBuildRoute(NotificationTargetType.Room, "room-1", "ICTU");
        var withoutCampus = PushDeepLinkMapper.TryBuildRoute(NotificationTargetType.Room, "room-1", null);

        Assert.Multiple(() =>
        {
            Assert.That(withCampus, Is.EqualTo("room/detail?roomId=room-1&campusId=ICTU"));
            Assert.That(withoutCampus, Is.EqualTo("room/detail?roomId=room-1"));
        });
    }

    [Test]
    public void TryBuildRoute_SavedSearchTarget_ReturnsSavedSearchesRoute()
    {
        var route = PushDeepLinkMapper.TryBuildRoute("savedsearch", null);

        Assert.That(route, Is.EqualTo("saved-searches"));
    }

    [TestCase(null, "conv-1")]
    [TestCase("", "conv-1")]
    [TestCase("UnknownTarget", "conv-1")]
    [TestCase("Conversation", null)]
    [TestCase("Conversation", "   ")]
    [TestCase("Room", "")]
    public void TryBuildRoute_InvalidOrMissingTarget_ReturnsNull(string? targetType, string? targetId)
    {
        Assert.That(PushDeepLinkMapper.TryBuildRoute(targetType, targetId), Is.Null);
    }

    [TestCase("room/detail?roomId=room-1", false, "room/detail?roomId=room-1")]
    [TestCase("room/detail?roomId=room-1&campusId=ICTU", false, "room/detail?roomId=room-1&campusId=ICTU")]
    [TestCase("chat/conversation?id=conv-1", false, null)]
    [TestCase("saved-searches", false, null)]
    [TestCase("chat/conversation?id=conv-1", true, "chat/conversation?id=conv-1")]
    [TestCase("saved-searches", true, "saved-searches")]
    [TestCase("  ", true, null)]
    [TestCase(null, false, null)]
    public void ResolvePendingRouteForSession_FiltersAuthOnlyRoutesForGuests(
        string? pendingRoute,
        bool isSignedIn,
        string? expectedRoute)
    {
        var resolved = PushDeepLinkMapper.ResolvePendingRouteForSession(pendingRoute, isSignedIn);

        Assert.That(resolved, Is.EqualTo(expectedRoute));
    }
}
