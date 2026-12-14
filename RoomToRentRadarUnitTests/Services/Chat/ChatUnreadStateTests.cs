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

    [Test]
    public void TryGetUnread_UntrackedConversation_ReturnsFalse()
    {
        var state = new ChatUnreadState();

        var found = state.TryGetUnread("missing", out var count);

        Assert.Multiple(() =>
        {
            Assert.That(found, Is.False);
            Assert.That(count, Is.Zero);
        });
    }

    [Test]
    public void TryGetUnread_AfterSetMarkReadAndClear_TracksKnownStateExplicitly()
    {
        var state = new ChatUnreadState();
        state.Set("a", 3);
        state.MarkRead("a");
        state.SetAll([new("b", 0), new("c", 2)]);

        var foundA = state.TryGetUnread("a", out var countA);
        var foundB = state.TryGetUnread("b", out var countB);
        var foundC = state.TryGetUnread("c", out var countC);

        Assert.Multiple(() =>
        {
            Assert.That(foundA, Is.False, "SetAll replaced the tracked snapshot");
            Assert.That(countA, Is.Zero);
            Assert.That(foundB, Is.True);
            Assert.That(countB, Is.Zero);
            Assert.That(foundC, Is.True);
            Assert.That(countC, Is.EqualTo(2));
        });

        state.MarkRead("c");
        var foundCAfterRead = state.TryGetUnread("c", out var countCAfterRead);
        Assert.Multiple(() =>
        {
            Assert.That(foundCAfterRead, Is.True);
            Assert.That(countCAfterRead, Is.Zero);
        });

        state.Clear();
        Assert.That(state.TryGetUnread("c", out _), Is.False);
    }
}
