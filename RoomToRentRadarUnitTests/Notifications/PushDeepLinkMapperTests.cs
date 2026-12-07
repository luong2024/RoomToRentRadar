using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Services.Navigation.Core;
using RoomToRentRadar.Services.Notifications.Core;

namespace RoomToRentRadarUnitTests.Notifications;

/// <summary>
/// US07 / ADR-010: FCM notification deep-link routing from <c>targetType</c>/<c>targetId</c>.
/// </summary>
[TestFixture]
public class PushDeepLinkMapperTests
{
    [Test]
    public void TryBuildRoute_RoomWithCampus_IncludesEncodedRoomAndCampusQuery()
    {
        var route = PushDeepLinkMapper.TryBuildRoute("Room", "room 42", "ICTU");

        Assert.That(route, Is.EqualTo($"{AppRoutes.RoomDetail}?roomId=room%2042&campusId=ICTU"));
    }

    [Test]
    public void TryBuildRoute_RoomWithoutCampus_IncludesRoomIdOnly()
    {
        var route = PushDeepLinkMapper.TryBuildRoute(NotificationTargetType.Room, "room-1", campusId: null);

        Assert.That(route, Is.EqualTo($"{AppRoutes.RoomDetail}?roomId=room-1"));
    }

    [Test]
    public void TryBuildRoute_SavedSearch_ReturnsSavedSearchesRoute()
    {
        var route = PushDeepLinkMapper.TryBuildRoute("savedsearch", targetId: null);

        Assert.That(route, Is.EqualTo(AppRoutes.SavedSearches));
    }

    [Test]
    public void TryBuildRoute_Conversation_ReturnsConversationRoute()
    {
        var route = PushDeepLinkMapper.TryBuildRoute("Conversation", "conv-99");

        Assert.That(route, Is.EqualTo($"{AppRoutes.ChatConversation}?id=conv-99"));
    }

    [TestCase(null, "room-1")]
    [TestCase("", "room-1")]
    [TestCase("UnknownType", "room-1")]
    [TestCase("Room", null)]
    [TestCase("Room", "   ")]
    [TestCase("Conversation", "")]
    public void TryBuildRoute_InvalidOrMissingTarget_ReturnsNull(string? targetType, string? targetId)
    {
        var route = PushDeepLinkMapper.TryBuildRoute(targetType, targetId);

        Assert.That(route, Is.Null);
    }
}
