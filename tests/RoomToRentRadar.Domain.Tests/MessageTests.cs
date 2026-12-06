using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Domain.Tests;

[TestFixture]
public sealed class MessageTests
{
    [Test]
    public void Create_WhenContentIsValid_ShouldBuildDeterministicId()
    {
        var senderId = Guid.NewGuid();
        var message = Message.Create("conversation-001", senderId, " client-001 ", "Hello", 1, DateTimeOffset.UtcNow);

        Assert.Multiple(() =>
        {
            Assert.That(message.ClientMessageId, Is.EqualTo("client-001"));
            Assert.That(message.Id, Is.EqualTo(Message.BuildId("conversation-001", senderId, "client-001")));
        });
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    public void Create_WhenContentIsEmpty_ShouldRejectIt(string? content)
    {
        Assert.Throws<InvalidMessageException>(() =>
            Message.Create("conversation-001", Guid.NewGuid(), "client-001", content!, 1, DateTimeOffset.UtcNow));
    }

    [Test]
    public void Create_WhenContentExceedsMaximum_ShouldRejectIt()
    {
        Assert.Throws<InvalidMessageException>(() =>
            Message.Create("conversation-001", Guid.NewGuid(), "client-001", new string('x', Message.MaxContentLength + 1), 1, DateTimeOffset.UtcNow));
    }
}
