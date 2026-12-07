using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadarUnitTests.Domain;

/// <summary>
/// US14 / T14.1: invariant and domain-rule tests for <see cref="Conversation"/>,
/// <see cref="ConversationParticipant"/>, and <see cref="Message"/> (BR-CHT-01, -03, -04, -07).
/// </summary>
[TestFixture]
public class ChatEntitiesTests
{
    private static readonly DateTime FixedNow = new(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);

    [Test]
    public void ConversationCreate_ValidInputs_InitializesNormalizedEntity()
    {
        var conversation = Conversation.Create("  room-1  ", "  student-1 ", " landlord-1 ", FixedNow);

        Assert.Multiple(() =>
        {
            Assert.That(conversation.Id, Has.Length.EqualTo(32));
            Assert.That(conversation.RoomId, Is.EqualTo("room-1"));
            Assert.That(conversation.StudentId, Is.EqualTo("student-1"));
            Assert.That(conversation.LandlordId, Is.EqualTo("landlord-1"));
            Assert.That(conversation.CreatedAtUtc, Is.EqualTo(FixedNow));
            Assert.That(conversation.CreatedAtUtc.Kind, Is.EqualTo(DateTimeKind.Utc));
            Assert.That(conversation.LastMessageAtUtc, Is.Null);
            Assert.That(conversation.LastMessagePreview, Is.Null);
            Assert.That(conversation.IsParticipant("student-1"), Is.True);
            Assert.That(conversation.IsParticipant("landlord-1"), Is.True);
            Assert.That(conversation.IsParticipant("stranger"), Is.False);
            Assert.That(conversation.GetOtherParticipantId("student-1"), Is.EqualTo("landlord-1"));
            Assert.That(conversation.GetOtherParticipantId("landlord-1"), Is.EqualTo("student-1"));
        });
    }

    [TestCase("", "student-1", "landlord-1")]
    [TestCase("room-1", " ", "landlord-1")]
    [TestCase("room-1", "student-1", "")]
    [TestCase("room-1", "same-user", "same-user")]
    public void ConversationCreate_InvalidParticipantsOrRoom_ThrowsDomainValidationException(
        string roomId,
        string studentId,
        string landlordId)
    {
        Assert.Throws<DomainValidationException>(
            () => Conversation.Create(roomId, studentId, landlordId, FixedNow));
    }

    [Test]
    public void ConversationBuildPreview_LongBody_TruncatesTo100CharsWithEllipsis()
    {
        var longBody = new string('a', 150);
        var preview = Conversation.BuildPreview(longBody);

        Assert.Multiple(() =>
        {
            Assert.That(preview.Length, Is.EqualTo(Conversation.MaxLastMessagePreviewLength));
            Assert.That(preview.EndsWith('…'), Is.True);
        });
    }

    [Test]
    public void ConversationCanSendMessages_EnforcesBrCht07ThirtyDayWindow()
    {
        var changedAt = FixedNow;
        Assert.Multiple(() =>
        {
            Assert.That(Conversation.CanSendMessages(ListingStatus.Available, changedAt.AddDays(-90), changedAt), Is.True);
            Assert.That(Conversation.CanSendMessages(ListingStatus.Rented, changedAt, changedAt.AddDays(30)), Is.True);
            Assert.That(Conversation.CanSendMessages(ListingStatus.Unpublished, changedAt, changedAt.AddDays(30)), Is.True);
            Assert.That(Conversation.CanSendMessages(ListingStatus.Suspended, changedAt, changedAt.AddDays(29)), Is.True);
            Assert.That(Conversation.CanSendMessages(ListingStatus.Rented, changedAt, changedAt.AddDays(30).AddSeconds(1)), Is.False);
            Assert.That(Conversation.CanSendMessages(ListingStatus.PendingReview, changedAt, changedAt), Is.False);
            Assert.That(Conversation.CanSendMessages(ListingStatus.Rejected, changedAt, changedAt), Is.False);
        });
    }

    [Test]
    public void ConversationParticipantMarkRead_AdvancesMonotonically()
    {
        var participant = ConversationParticipant.Create("conv-1", "user-1");
        participant.MarkRead(FixedNow);
        participant.MarkRead(FixedNow.AddMinutes(-5));

        Assert.That(participant.LastReadAtUtc, Is.EqualTo(FixedNow));

        participant.MarkRead(FixedNow.AddMinutes(5));
        Assert.That(participant.LastReadAtUtc, Is.EqualTo(FixedNow.AddMinutes(5)));
    }

    [Test]
    public void MessageCreate_TrimsBodyAndNormalizesUuidClientMessageId()
    {
        var uuid = Guid.NewGuid();
        var message = Message.Create(
            "conv-1",
            "student-1",
            uuid.ToString("N").ToUpperInvariant(),
            "   Phòng còn trống không ạ?   ",
            FixedNow);

        Assert.Multiple(() =>
        {
            Assert.That(message.Id, Has.Length.EqualTo(32));
            Assert.That(message.ClientMessageId, Is.EqualTo(uuid.ToString("D")));
            Assert.That(message.Body, Is.EqualTo("Phòng còn trống không ạ?"));
            Assert.That(message.SentAtUtc, Is.EqualTo(FixedNow));
        });
    }

    [TestCase("not-a-uuid", "Xin chào")]
    [TestCase("", "Xin chào")]
    [TestCase("11111111-1111-1111-1111-111111111111", "   ")]
    public void MessageCreate_InvalidClientMessageIdOrEmptyBody_ThrowsDomainValidationException(
        string clientMessageId,
        string body)
    {
        Assert.Throws<DomainValidationException>(
            () => Message.Create("conv-1", "student-1", clientMessageId, body, FixedNow));
    }

    [Test]
    public void MessageCreate_BodyExceeding2000CharsAfterTrim_ThrowsDomainValidationException()
    {
        var overLimit = new string('x', Message.BodyMaxLength + 1);
        Assert.Throws<DomainValidationException>(
            () => Message.Create("conv-1", "student-1", Guid.NewGuid().ToString("D"), overLimit, FixedNow));
    }
}
