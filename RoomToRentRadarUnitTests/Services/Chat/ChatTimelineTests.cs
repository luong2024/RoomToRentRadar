using RoomToRentRadar.Services.Chat.Core;
using static RoomToRentRadarUnitTests.Services.Chat.ChatTestData;

namespace RoomToRentRadarUnitTests.Services.Chat;

[TestFixture]
public class ChatTimelineTests
{
    private static readonly DateTime Day1 = new(2026, 3, 10, 9, 0, 0, DateTimeKind.Utc);

    private static ChatTimeline NewTimeline() => new(Me, static utc => utc);

    [Test]
    public void Reset_GroupsByDayAndShowsTimeOncePerRun()
    {
        var timeline = NewTimeline();
        timeline.Reset(Me,
        [
            Message("m1", Other, Day1),
            Message("m2", Me, Day1.AddMinutes(1)),
            Message("m3", Me, Day1.AddMinutes(2)),
            Message("m4", Me, Day1.AddDays(1))
        ]);

        var rows = timeline.Items;
        Assert.Multiple(() =>
        {
            Assert.That(rows.Select(r => r.IsSeparator), Is.EqualTo(new[] { true, false, false, false, true, false }));
            Assert.That(rows[1].IsMine, Is.False);
            Assert.That(rows[2].ShowMeta, Is.False, "m2 is followed by m3 from the same sender");
            Assert.That(rows[3].ShowMeta, Is.True, "last message of the run shows its time");
            Assert.That(rows[5].ShowMeta, Is.True);
        });
    }

    [Test]
    public void AppendIncoming_SameClientMessageIdTwice_ShowsOnce()
    {
        var timeline = NewTimeline();
        timeline.Reset(Me, []);
        var msg = Message("m1", Other, Day1);

        var first = timeline.AppendIncoming(msg);
        var second = timeline.AppendIncoming(msg);

        Assert.Multiple(() =>
        {
            Assert.That(first, Is.Not.Null);
            Assert.That(second, Is.Null);
            Assert.That(timeline.Items.Count(i => i.IsMessage), Is.EqualTo(1));
        });
    }

    [Test]
    public void AppendIncoming_EchoOfMyPendingMessage_PromotesInsteadOfDuplicating()
    {
        var timeline = NewTimeline();
        timeline.Reset(Me, []);
        var pending = timeline.AppendPending("c-1", "Hi", Day1);
        Assert.That(pending.Status, Is.EqualTo(ChatMessageStatus.Sending));

        var echoed = timeline.AppendIncoming(Message("srv-1", Me, Day1.AddSeconds(1), "Hi", clientId: "c-1"));

        Assert.Multiple(() =>
        {
            Assert.That(echoed, Is.SameAs(pending));
            Assert.That(pending.Status, Is.EqualTo(ChatMessageStatus.Sent));
            Assert.That(pending.Key, Is.EqualTo("srv-1"));
            Assert.That(timeline.Items.Count(i => i.IsMessage), Is.EqualTo(1));
        });
    }

    [Test]
    public void MarkNotSent_ThenRetry_KeepsTheSameClientMessageId()
    {
        // BR-CHT-04: a retry must reuse the client id so the server de-duplicates.
        var timeline = NewTimeline();
        timeline.Reset(Me, []);
        var item = timeline.AppendPending("c-1", "Hi", Day1);

        timeline.MarkNotSent("c-1");
        Assert.That(item.Status, Is.EqualTo(ChatMessageStatus.NotSent));
        Assert.That(item.IsNotSent, Is.True);

        timeline.MarkSending("c-1");
        Assert.Multiple(() =>
        {
            Assert.That(item.Status, Is.EqualTo(ChatMessageStatus.Sending));
            Assert.That(item.ClientMessageId, Is.EqualTo("c-1"));
        });
    }

    [Test]
    public void MarkNotSent_AfterSent_IsIgnored()
    {
        var timeline = NewTimeline();
        timeline.Reset(Me, []);
        var item = timeline.AppendPending("c-1", "Hi", Day1);
        timeline.MarkSent("c-1", Message("srv-1", Me, Day1, "Hi", clientId: "c-1"));

        timeline.MarkNotSent("c-1");

        Assert.That(item.Status, Is.EqualTo(ChatMessageStatus.Sent));
    }

    [Test]
    public void PrependOlder_SameDayAsTop_JoinsSeparatorsAndRuns()
    {
        var timeline = NewTimeline();
        timeline.Reset(Me, [Message("m3", Me, Day1.AddMinutes(10))]);

        var inserted = timeline.PrependOlder([Message("m1", Other, Day1), Message("m2", Me, Day1.AddMinutes(5))]);

        Assert.Multiple(() =>
        {
            Assert.That(timeline.Items.Count(i => i.IsSeparator), Is.EqualTo(1), "one day => one separator");
            Assert.That(timeline.Items[0].IsSeparator, Is.True);
            Assert.That(timeline.Items.Where(i => i.IsMessage).Select(i => i.Key), Is.EqualTo(new[] { "m1", "m2", "m3" }));
            Assert.That(timeline.Items.First(i => i.Key == "m2").ShowMeta, Is.False, "m2 and m3 are one run");
            Assert.That(inserted, Is.EqualTo(2));
        });
    }

    [Test]
    public void PrependOlder_PreviousDay_AddsItsOwnSeparatorAndReportsRowCount()
    {
        var timeline = NewTimeline();
        timeline.Reset(Me, [Message("m2", Me, Day1)]);

        var inserted = timeline.PrependOlder([Message("m1", Other, Day1.AddDays(-1))]);

        Assert.Multiple(() =>
        {
            Assert.That(inserted, Is.EqualTo(2), "one message + its separator");
            Assert.That(timeline.Items.Count(i => i.IsSeparator), Is.EqualTo(2));
        });
    }

    [Test]
    public void PrependOlder_AlreadyKnownMessages_AddsNothing()
    {
        var timeline = NewTimeline();
        var known = Message("m1", Me, Day1);
        timeline.Reset(Me, [known]);

        Assert.That(timeline.PrependOlder([known]), Is.Zero);
    }

    [Test]
    public void MarkReadUpTo_MarksOnlyMySentMessagesUpToThatTime()
    {
        var timeline = NewTimeline();
        timeline.Reset(Me,
        [
            Message("m1", Me, Day1),
            Message("m2", Other, Day1.AddMinutes(1)),
            Message("m3", Me, Day1.AddMinutes(10))
        ]);

        timeline.MarkReadUpTo(Day1.AddMinutes(5));

        var mine = timeline.Items.Where(i => i.IsMineMessage).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(mine[0].IsRead, Is.True);
            Assert.That(mine[1].IsRead, Is.False);
            Assert.That(timeline.Items.First(i => i.Key == "m2").IsRead, Is.False);
        });
    }
}
