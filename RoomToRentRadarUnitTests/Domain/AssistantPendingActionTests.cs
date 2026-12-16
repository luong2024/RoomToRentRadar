using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadarUnitTests.Domain;

[TestFixture]
public sealed class AssistantPendingActionTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

    private static AssistantPendingAction CreateSampleAction(
        string userId = "landlord-1",
        TimeSpan? ttl = null) =>
        AssistantPendingAction.Create(
            id: "act-1",
            conversationId: "conv-1",
            userId: userId,
            effectiveRole: AssistantEffectiveRole.Landlord,
            toolName: "change_listing_status",
            argumentsJson: "{\"roomId\":\"room-1\",\"targetStatus\":\"Rented\"}",
            previewTitle: "Mark room as Rented",
            previewSummary: "Change Room A from Available to Rented.",
            changesJson: "[{\"field\":\"status\",\"oldValue\":\"Available\",\"newValue\":\"Rented\"}]",
            targetEntityId: "room-1",
            targetConcurrencyToken: "3",
            createdAtUtc: BaseTime,
            ttl: ttl);

    [Test]
    public void Create_GuestRole_ThrowsAiToolForbiddenException()
    {
        // BR-AI-01 / BR-AI-02: Guests can never create mutating AI actions.
        Assert.Throws<AiToolForbiddenException>(() =>
            AssistantPendingAction.Create(
                "act-guest",
                "conv-1",
                "guest-1",
                AssistantEffectiveRole.Guest,
                "change_listing_status",
                "{}",
                "Title",
                "Summary",
                "[]",
                "room-1",
                null,
                BaseTime));
    }

    [Test]
    public void Confirm_ValidOwnerBeforeExpiry_TransitionsToConfirmedAndIncrementsVersion()
    {
        var action = CreateSampleAction();

        action.Confirm("landlord-1", BaseTime.AddMinutes(2));

        Assert.That(action.Status, Is.EqualTo(AssistantPendingActionStatus.Confirmed));
        Assert.That(action.Version, Is.EqualTo(2));
        Assert.That(action.ConcurrencyToken, Is.EqualTo("2"));
        Assert.That(action.ResolvedAtUtc, Is.EqualTo(BaseTime.AddMinutes(2)));
    }

    [Test]
    public void Confirm_DifferentUser_ThrowsAiToolForbiddenException()
    {
        // BR-AI-02 / Anti-IDOR: only creator may confirm.
        var action = CreateSampleAction(userId: "landlord-1");

        Assert.Throws<AiToolForbiddenException>(() =>
            action.Confirm("landlord-2", BaseTime.AddMinutes(1)));
        Assert.That(action.Status, Is.EqualTo(AssistantPendingActionStatus.Pending));
    }

    [Test]
    public void Confirm_AfterExpiry_ThrowsAiActionExpiredException()
    {
        // BR-AI-02: 5-minute TTL.
        var action = CreateSampleAction(ttl: TimeSpan.FromMinutes(5));

        Assert.Throws<AiActionExpiredException>(() =>
            action.Confirm("landlord-1", BaseTime.AddMinutes(5).AddSeconds(1)));
    }

    [Test]
    public void Confirm_AlreadyConfirmed_ThrowsAiActionAlreadyResolvedException()
    {
        // BR-AI-02: single-use (anti-replay).
        var action = CreateSampleAction();
        action.Confirm("landlord-1", BaseTime.AddMinutes(1));

        Assert.Throws<AiActionAlreadyResolvedException>(() =>
            action.Confirm("landlord-1", BaseTime.AddMinutes(2)));
    }

    [Test]
    public void Cancel_ValidOwner_TransitionsToCancelled()
    {
        var action = CreateSampleAction();

        action.Cancel("landlord-1", BaseTime.AddMinutes(1));

        Assert.That(action.Status, Is.EqualTo(AssistantPendingActionStatus.Cancelled));
        Assert.That(action.Version, Is.EqualTo(2));
    }

    [Test]
    public void Cancel_DifferentUser_ThrowsAiToolForbiddenException()
    {
        var action = CreateSampleAction(userId: "landlord-1");

        Assert.Throws<AiToolForbiddenException>(() =>
            action.Cancel("landlord-other", BaseTime.AddMinutes(1)));
    }

    [Test]
    public void AssistantConversation_CreateAndTouch_UpdatesTimestampAndConcurrencyToken()
    {
        var conv = AssistantConversation.Create("conv-1", "student-1", "Tìm phòng gần ICTU", BaseTime);
        Assert.That(conv.ConcurrencyToken, Is.EqualTo("1"));

        conv.Touch(BaseTime.AddMinutes(3));

        Assert.That(conv.UpdatedAtUtc, Is.EqualTo(BaseTime.AddMinutes(3)));
        Assert.That(conv.ConcurrencyToken, Is.EqualTo("2"));
    }
}
