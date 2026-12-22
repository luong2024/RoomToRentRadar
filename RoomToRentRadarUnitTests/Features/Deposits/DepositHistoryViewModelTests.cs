using Moq;
using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Core.Models.Authentication;
using RoomToRentRadar.Models.Deposits;
using RoomToRentRadar.Services.Deposits;
using RoomToRentRadar.ViewModels.Deposits;
using static RoomToRentRadarUnitTests.Features.Deposits.DepositAttemptStoreAndCallbackTests;

namespace RoomToRentRadarUnitTests.Features.Deposits;

[TestFixture]
public sealed class DepositHistoryViewModelTests
{
    [Test]
    public async Task History_UsesServerCursorAndOpensSelectedExistingTransaction()
    {
        var session = CreateStudentSession();
        var payments = new Mock<IDepositPaymentService>();
        var navigation = new Mock<INavigationService>();
        var first = CreateDeposit();
        var second = CreateDeposit() with { CreatedAtUtc = first.CreatedAtUtc };
        var cursor = new DepositHistoryCursor(first.CreatedAtUtc, first.TransactionId);
        payments.Setup(s => s.GetHistoryAsync(null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DepositHistoryPageDto([first], cursor));
        payments.Setup(s => s.GetHistoryAsync(cursor, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DepositHistoryPageDto([second], null));
        var viewModel = new DepositHistoryViewModel(payments.Object, navigation.Object, session);
        viewModel.Activate();

        await viewModel.RefreshAsync();
        Assert.That(viewModel.CanLoadMore, Is.True);
        await viewModel.LoadMoreAsync();
        await viewModel.OpenAsync(viewModel.Items[1]);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.Items.Select(item => item.Transaction.TransactionId),
                Is.EqualTo(new[] { first.TransactionId, second.TransactionId }));
            Assert.That(viewModel.CanLoadMore, Is.False);
        });
        navigation.Verify(n => n.GoToAsync(
            $"{AppRoutes.DepositPaymentResult}?transactionId={second.TransactionId:D}"), Times.Once);
        viewModel.Deactivate();
    }

    [Test]
    public async Task History_IgnoresResponseAfterAccountSwitch()
    {
        var session = CreateStudentSession();
        var payments = new Mock<IDepositPaymentService>();
        var completion = new TaskCompletionSource<DepositHistoryPageDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        payments.Setup(s => s.GetHistoryAsync(null, It.IsAny<CancellationToken>())).Returns(completion.Task);
        var viewModel = new DepositHistoryViewModel(payments.Object, Mock.Of<INavigationService>(), session);
        viewModel.Activate();

        var pendingRefresh = viewModel.RefreshAsync();
        session.SignIn(new AuthUser(Guid.NewGuid(), "another@example.com", UserRoleConstants.Student, "Local", true));
        completion.SetResult(new DepositHistoryPageDto([CreateDeposit()], null));
        await pendingRefresh;

        Assert.That(viewModel.Items, Is.Empty);
        viewModel.Deactivate();
    }

    private static FakeSessionState CreateStudentSession() =>
        new(new AuthUser(Guid.NewGuid(), "student@example.com", UserRoleConstants.Student, "Local", true));

    private static DepositSummaryDto CreateDeposit()
    {
        var now = DateTimeOffset.UtcNow;
        return new DepositSummaryDto(Guid.NewGuid(), "DEP123", "room-101", "Room 101", 1_500_000, "VND",
            "Pending", null, now, now.AddMinutes(15), null);
    }
}
