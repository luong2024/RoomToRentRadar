using System.Globalization;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Chat.Core;
using static RoomToRentRadarUnitTests.Services.Chat.ChatTestData;

namespace RoomToRentRadarUnitTests.Services.Chat;

[TestFixture]
public class ConversationListItemTests
{
    [SetUp]
    public void SetUp() => LocalizedStrings.Instance.SetCulture(CultureInfo.GetCultureInfo("en-US"));

    [TearDown]
    public void TearDown() => LocalizedStrings.Instance.SetCulture(CultureInfo.GetCultureInfo("en-US"));

    [TestCase("Nguyễn Thị Hoa", "NH")]
    [TestCase("hoa", "H")]
    [TestCase("  ", "?")]
    [TestCase(null, "?")]
    public void Initials_UsesFirstAndLastWord(string? name, string expected) =>
        Assert.That(ChatNaming.Initials(name), Is.EqualTo(expected));

    [TestCase(0, "0")]
    [TestCase(7, "7")]
    [TestCase(99, "99")]
    [TestCase(100, "99+")]
    public void UnreadText_CapsAtNinetyNine(int unread, string expected)
    {
        var item = new ConversationListItem(Conversation(unread: unread));

        Assert.That(item.UnreadText, Is.EqualTo(expected));
    }

    [Test]
    public void PreviewText_WithoutMessages_ShowsPlaceholder()
    {
        var item = new ConversationListItem(Conversation(preview: null));

        Assert.That(item.PreviewText, Is.EqualTo(AppResources.GetString("Chat_NoMessagesYet")));
    }

    [Test]
    public void ApplyIncoming_UpdatesPreviewAndCountsUnreadOnlyWhenAsked()
    {
        var item = new ConversationListItem(Conversation(unread: 1));
        var msg = Message("m1", Other, DateTime.UtcNow, "  New message  ");

        item.ApplyIncoming(msg, countAsUnread: false);
        Assert.That(item.UnreadCount, Is.EqualTo(1));

        item.ApplyIncoming(msg, countAsUnread: true);
        Assert.Multiple(() =>
        {
            Assert.That(item.UnreadCount, Is.EqualTo(2));
            Assert.That(item.PreviewText, Is.EqualTo("New message"));
            Assert.That(item.HasUnread, Is.True);
        });
    }

    [Test]
    public void MarkRead_ClearsBadge()
    {
        var item = new ConversationListItem(Conversation(unread: 5));

        item.MarkRead();

        Assert.That(item.HasUnread, Is.False);
    }

    [TestCase("https://cdn.example/a.jpg", true)]
    [TestCase("/relative/a.jpg", false)]
    [TestCase("file:///data/a.jpg", false)]
    [TestCase(null, false)]
    public void HasCover_AcceptsOnlyAbsoluteHttpUrls(string? url, bool expected)
    {
        var item = new ConversationListItem(Conversation(cover: url));

        Assert.That(item.HasCover, Is.EqualTo(expected));
    }
}
