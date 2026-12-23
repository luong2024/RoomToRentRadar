using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Application.Tests.Payments;

[TestFixture]
public sealed class DepositSettlementNotificationCursorTests
{
    [Test]
    public void IsValidCursor_AcceptsServerGeneratedOrderKeysForSameTimestamp()
    {
        var createdAt = new DateTimeOffset(2026, 12, 23, 9, 45, 0, TimeSpan.Zero);
        var first = new DepositSettlementNotification(
            Guid.Parse("11111111-1111-1111-1111-111111111111"), "DEP-1", "Room", DepositTransactionStatus.Succeeded, createdAt);
        var second = new DepositSettlementNotification(
            Guid.Parse("22222222-2222-2222-2222-222222222222"), "DEP-2", "Room", DepositTransactionStatus.Expired, createdAt);

        Assert.Multiple(() =>
        {
            Assert.That(DepositSettlementNotification.IsValidCursor(first.OrderKey), Is.True);
            Assert.That(DepositSettlementNotification.IsValidCursor(second.OrderKey), Is.True);
        });
    }

    [Test]
    public void IsValidCursor_RejectsCursorWithUppercaseGuidCasing()
    {
        var notice = new DepositSettlementNotification(
            Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"), "DEP-1", "Room",
            DepositTransactionStatus.RequiresManualReview,
            new DateTimeOffset(2026, 12, 23, 9, 45, 0, TimeSpan.Zero));
        var parts = notice.OrderKey.Split('-');
        var mutated = $"{parts[0]}-{parts[1].ToUpperInvariant()}-{parts[2]}";

        Assert.That(DepositSettlementNotification.IsValidCursor(mutated), Is.False);
    }
}
