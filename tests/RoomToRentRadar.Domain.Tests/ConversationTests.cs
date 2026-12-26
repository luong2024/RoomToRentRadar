using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Domain.Tests;

[TestFixture]
public sealed class ConversationTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 11, 30, 10, 0, 0, TimeSpan.Zero);

    [Test]
    public void Create_WhenTenantAndLandlordAreDistinct_ShouldBuildDeterministicConversation()
    {
        var tenantId = Guid.Parse("cbe4ee8c-bf21-4473-9986-ef9382e3d8d9");
        var landlordId = Guid.Parse("a7a16d87-4714-4dae-aa65-5381114e54a8");

        var conversation = Conversation.Create(" room-001 ", tenantId, landlordId, FixedNow);

        Assert.Multiple(() =>
        {
            Assert.That(conversation.RoomId, Is.EqualTo("room-001"));
            Assert.That(conversation.Id, Is.EqualTo(Conversation.BuildId("ROOM-001", tenantId, landlordId)));
            Assert.That(conversation.IsParticipant(tenantId), Is.True);
            Assert.That(conversation.GetOtherParticipant(tenantId), Is.EqualTo(landlordId));
            Assert.That(conversation.LastSequence, Is.Zero);
        });
    }

    [Test]
    public void Create_WhenParticipantIsTheSame_ShouldRejectSelfConversation()
    {
        var userId = Guid.NewGuid();

        Assert.Throws<InvalidConversationException>(() =>
            Conversation.Create("room-001", userId, userId, FixedNow));
    }

    [Test]
    public void UpdateLastMessageAndMarkAsRead_ShouldAdvanceSequenceAndKeepReadPositionMonotonic()
    {
        var tenantId = Guid.NewGuid();
        var landlordId = Guid.NewGuid();
        var conversation = Conversation.Create("room-001", tenantId, landlordId, FixedNow);
        var message = Message.Create(conversation.Id, tenantId, "client-001", "Hello", 1, FixedNow.AddMinutes(1));

        conversation.UpdateLastMessage(message, FixedNow.AddMinutes(1));
        conversation.MarkAsRead(landlordId, 1, FixedNow.AddMinutes(2));
        conversation.MarkAsRead(landlordId, 0, FixedNow.AddMinutes(3));

        Assert.Multiple(() =>
        {
            Assert.That(conversation.LastSequence, Is.EqualTo(1));
            Assert.That(conversation.LastMessageContent, Is.EqualTo("Hello"));
            Assert.That(conversation.UpdatedAt, Is.EqualTo(FixedNow.AddMinutes(2)));
            Assert.That(conversation.GetLastReadSequence(landlordId), Is.EqualTo(1));
        });
    }

    [Test]
    public void MarkAsRead_WhenSequenceExceedsLastMessage_ShouldRejectIt()
    {
        var conversation = Conversation.Create("room-001", Guid.NewGuid(), Guid.NewGuid(), FixedNow);

        Assert.Throws<InvalidConversationException>(() =>
            conversation.MarkAsRead(conversation.TenantId, 1, FixedNow));
    }
}
