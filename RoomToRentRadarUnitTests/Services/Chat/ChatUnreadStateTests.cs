using RoomToRentRadar.Services.Chat.Core;

namespace RoomToRentRadarUnitTests.Services.Chat;

[TestFixture]
public class ChatUnreadStateTests
{
    [Test]
    public void SetAll_SumsAndRaisesChangedOnce()
    {
        var state = new ChatUnreadState();
        var raised = 0;
        state.Changed += (_, _) => raised++;

        state.SetAll([new("a", 2), new("b", 3), new("c", 0)]);

        Assert.Multiple(() =>
        {
            Assert.That(state.TotalUnread, Is.EqualTo(5));
            Assert.That(raised, Is.EqualTo(1));
        });
    }

    [Test]
    public void MarkRead_RemovesOnlyThatConversationsShare()
    {
        var state = new ChatUnreadState();
        state.SetAll([new("a", 2), new("b", 3)]);

        state.MarkRead("a");

        Assert.That(state.TotalUnread, Is.EqualTo(3));
    }

    [Test]
    public void Increment_AddsOneAndUnchangedValueDoesNotRaise()
    {
        var state = new ChatUnreadState();
        var raised = 0;
        state.Changed += (_, _) => raised++;

        state.Increment("a");
        state.Increment("a");
        state.Set("a", 2);

        Assert.Multiple(() =>
        {
            Assert.That(state.TotalUnread, Is.EqualTo(2));
            Assert.That(raised, Is.EqualTo(2), "the Set that changes nothing raises nothing");
        });
    }

    [Test]
    public void Clear_ResetsToZero()
    {
        var state = new ChatUnreadState();
        state.SetAll([new("a", 4)]);

        state.Clear();

        Assert.That(state.TotalUnread, Is.Zero);
    }
}
