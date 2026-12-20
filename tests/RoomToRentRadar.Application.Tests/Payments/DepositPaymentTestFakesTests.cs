using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Application.UseCases.Payments;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Application.Tests.Payments;

[TestFixture]
public sealed class DepositPaymentTestFakesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 0, 0, 0, TimeSpan.Zero);

    [TestCase(true)]
    [TestCase(false)]
    public async Task RepositoryLookup_PreservesQrAndReturnsDetachedSnapshot(bool history)
    {
        var clock = new MutableTestTimeProvider(Now);
        var repository = new FakeDepositTransactionRepository(clock);
        var transaction = CreatePending();
        var reserved = await repository.CreateInitiatingWithRoomCapacityAsync(transaction, 1, Now);
        Assert.That(reserved.Outcome, Is.EqualTo(DepositRoomReservationOutcome.Reserved));
        var original = (await repository.GetByIdAsync(transaction.Id))!;
        var snapshot = history
            ? (await repository.ListStudentHistoryAsync(transaction.StudentId, 10, before: null)).Single()
            : (await repository.GetActiveForStudentAndRoomAsync(transaction.StudentId, transaction.RoomId))!;

        Assert.Multiple(() =>
        {
            Assert.That(original.PaymentQrPayload, Is.EqualTo("qr-test-payload"));
            Assert.That(snapshot.PaymentQrPayload, Is.EqualTo(original.PaymentQrPayload));
            Assert.That(snapshot.ConcurrencyToken, Is.EqualTo(original.ConcurrencyToken));
        });

        snapshot.CancelPending(Now.AddMinutes(1));
        var stillStored = (await repository.GetByIdAsync(transaction.Id))!;
        Assert.That(stillStored.Status, Is.EqualTo(DepositTransactionStatus.Pending));
        Assert.That(await repository.TryUpdateTransactionAsync(snapshot), Is.True);
        Assert.That(await repository.TryUpdateTransactionAsync(original), Is.False);

        var committed = (await repository.GetByIdAsync(transaction.Id))!;
        Assert.That(committed.IsCancelledByStudent, Is.True);
    }

    [Test]
    public async Task DefaultGatewayQuery_AllowsLocalCancellationWhileAwaitingUserConfirmation()
    {
        var clock = new MutableTestTimeProvider(Now);
        var repository = new FakeDepositTransactionRepository(clock);
        var gateway = new StubDepositPaymentGateway();
        var transaction = CreatePending();
        await repository.CreateInitiatingWithRoomCapacityAsync(transaction, 1, Now);
        var useCase = new CancelDepositTransactionUseCase(repository,
            new ReconcileDepositTransactionUseCase(repository, gateway, clock), clock);

        var result = await useCase.ExecuteAsync(transaction.Id, transaction.StudentId);
        var repeated = await useCase.ExecuteAsync(transaction.Id, transaction.StudentId);

        Assert.Multiple(() =>
        {
            Assert.That(result.FailureCode, Is.EqualTo(DepositTransaction.StudentCancelledFailureCode));
            Assert.That(repeated, Is.EqualTo(result));
            Assert.That(gateway.QueryCalls, Is.EqualTo(1));
        });
    }

    private static DepositTransaction CreatePending()
    {
        var id = Guid.NewGuid();
        var code = DepositTransaction.GenerateTransactionCode(id, Now);
        var transaction = DepositTransaction.CreateInitiating(id, code, Guid.NewGuid(), Guid.NewGuid(), "room-1",
            "Room 1", 1_500_000m, "VND", "MoMo", "Sandbox", null, Now, Now.AddMinutes(15));
        transaction.ApplyInitiationPaymentUrl(code, "https://test-payment.momo.vn/checkout", "0", null, Now,
            paymentQrPayload: "qr-test-payload");
        return transaction;
    }
}
