using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.UseCases.Payments;

namespace RoomToRentRadar.Application.Tests.Payments;

[TestFixture]
public sealed class GetDepositPaymentDetailsUseCaseTests
{
    [TestCase("https://test-payment.momo.vn/checkout", null)]
    [TestCase(null, "sandbox-qr-payload")]
    public async Task ExecuteAsync_AllowsEitherProviderMethodOnItsOwn(string? url, string? qrPayload)
    {
        var clock = new MutableTestTimeProvider(new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero));
        var transaction = PendingDeposit(clock.CurrentUtc, url, qrPayload);
        var useCase = new GetDepositPaymentDetailsUseCase(new FixedDepositReader(transaction),
            new DepositPaymentDetailsSettings(true, null, null, null), clock);

        var result = await useCase.ExecuteAsync(transaction.TransactionId, transaction.StudentId);

        Assert.That(result, Is.EqualTo(new DepositPaymentDetailsDto(transaction, null)));
    }

    [Test]
    public void ExecuteAsync_RejectsPartialBankConfigurationWithoutAProviderMethod()
    {
        var clock = new MutableTestTimeProvider(new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero));
        var transaction = PendingDeposit(clock.CurrentUtc, null, null);
        var useCase = new GetDepositPaymentDetailsUseCase(new FixedDepositReader(transaction),
            new DepositPaymentDetailsSettings(true, "Sandbox Bank", " ", "Demo Account"), clock);

        var exception = Assert.ThrowsAsync<DepositConflictException>(() =>
            useCase.ExecuteAsync(transaction.TransactionId, transaction.StudentId));

        Assert.That(exception!.Code, Is.EqualTo("deposit_payment_method_unavailable"));
    }

    private static DepositTransactionDto PendingDeposit(DateTimeOffset now, string? url, string? qrPayload) =>
        new(Guid.NewGuid(), "DEP-DEMO", Guid.NewGuid(), Guid.NewGuid(), "room-1", "Room 1",
            1_500_000m, "VND", "MoMo", "Sandbox", "DEP-DEMO", null, url, "Pending", null, null, null,
            now, now, now.AddMinutes(15), null, null, 0, qrPayload);

    private sealed class FixedDepositReader(DepositTransactionDto transaction) : IGetDepositTransactionUseCase
    {
        public Task<DepositTransactionDto> ExecuteAsync(
            GetDepositTransactionQuery query, CancellationToken cancellationToken = default) =>
            Task.FromResult(transaction);
    }
}
