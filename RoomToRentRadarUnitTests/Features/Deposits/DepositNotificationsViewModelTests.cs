using System.Globalization;
using System.Net;
using Moq;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Core.Localization;
using RoomToRentRadar.Core.Models.Authentication;
using RoomToRentRadar.Models.Deposits;
using RoomToRentRadar.Services.Deposits;
using RoomToRentRadar.ViewModels.Deposits;
using static RoomToRentRadarUnitTests.Features.Deposits.DepositAttemptStoreAndCallbackTests;

namespace RoomToRentRadarUnitTests.Features.Deposits;

[TestFixture]
public sealed class DepositNotificationsViewModelTests
{
    private static AuthUser User(string role) => new(Guid.NewGuid(), "test@example.com", role, "Local", true);

    private static DepositNotificationDto Notice(string status) =>
        new(Guid.NewGuid(), "DEP123", "Studio", status, DateTimeOffset.UtcNow);

    [TestCase(UserRoleConstants.Student)]
    [TestCase(UserRoleConstants.Landlord)]
    public async Task Notifications_ShowAllSettlementsAndKeepLateReviewDistinct(string role)
    {
        var session = new FakeSessionState(User(role));
        var payments = new Mock<IDepositPaymentService>();
        var success = Notice("Succeeded");
        var expiry = Notice("Expired");
        var review = expiry with { Status = "RequiresManualReview" };
        payments.Setup(p => p.GetNotificationsAsync(null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DepositNotificationsPageDto([success, review], "older"));
        payments.Setup(p => p.GetNotificationsAsync("older", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DepositNotificationsPageDto([review, expiry], null));
        var vm = new DepositNotificationsViewModel(payments.Object, Mock.Of<INavigationService>(), session);
        var manager = LocalizationResourceManager.Instance;
        var culture = manager.CurrentCulture;
        try
        {
            manager.SetCulture(new CultureInfo("en"));
            vm.Activate();
            await vm.RefreshAsync();
            Assert.That(vm.CanLoadMore, Is.True);
            await vm.LoadMoreAsync();
            Assert.That(vm.Items.Select(item => item.Notification), Is.EqualTo(new[] { success, review, expiry }));
            Assert.That(vm.CanLoadMore, Is.False);
            Assert.That(vm.Items.Select(item => item.Heading), Is.EqualTo(new[]
            {
                manager["Deposit_NotificationsSucceeded"], manager["Deposit_NotificationsReview"],
                manager["Deposit_NotificationsExpired"]
            }));
            manager.SetCulture(new CultureInfo("vi"));
            Assert.That(vm.Items[1].Heading, Is.EqualTo(manager["Deposit_NotificationsReview"]));
            session.SignOut();
            Assert.That(vm.Items, Is.Empty);
        }
        finally
        {
            vm.Deactivate();
            manager.SetCulture(culture);
        }
    }

    [Test]
    public async Task Notifications_AccountSwitchClearsItemsAndRejectsLateResponse()
    {
        var session = new FakeSessionState(User(UserRoleConstants.Landlord));
        var payments = new Mock<IDepositPaymentService>();
        var oldAccountResponse = new TaskCompletionSource<DepositNotificationsPageDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var newAccountResponse = new TaskCompletionSource<DepositNotificationsPageDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        payments.SetupSequence(p => p.GetNotificationsAsync(null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DepositNotificationsPageDto([Notice("Succeeded")], "older"))
            .Returns(oldAccountResponse.Task)
            .Returns(newAccountResponse.Task);
        var vm = new DepositNotificationsViewModel(payments.Object, Mock.Of<INavigationService>(), session);
        vm.Activate();
        await vm.RefreshAsync();
        Assert.That(vm.Items, Has.Count.EqualTo(1));
        var oldAccountLoad = vm.RefreshAsync();
        session.SignIn(User(UserRoleConstants.Student));
        Assert.That(vm.Items, Is.Empty);
        Assert.That(vm.CanLoadMore, Is.False);
        Assert.That(SpinWait.SpinUntil(() => payments.Invocations.Count(i => i.Method.Name == nameof(IDepositPaymentService.GetNotificationsAsync)) >= 3, 1000), Is.True);

        var newAccountNotice = Notice("Expired");
        newAccountResponse.SetResult(new DepositNotificationsPageDto([newAccountNotice], null));
        Assert.That(SpinWait.SpinUntil(() => vm.Items.Any(item => item.Notification.TransactionId == newAccountNotice.TransactionId), 1000), Is.True);

        oldAccountResponse.SetResult(new DepositNotificationsPageDto([Notice("RequiresManualReview")], null));
        await oldAccountLoad;
        Assert.That(vm.Items.Select(item => item.Notification), Is.EqualTo(new[] { newAccountNotice }));
        Assert.That(vm.IsLoading, Is.False);
        vm.Deactivate();
    }

    [Test]
    public async Task Notifications_StorageErrorAndEmptyInboxAreDifferentAndRefreshCanRecover()
    {
        var payments = new Mock<IDepositPaymentService>();
        payments.SetupSequence(p => p.GetNotificationsAsync(null, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new DepositApiException(HttpStatusCode.ServiceUnavailable, "deposit_storage_unavailable"))
            .ReturnsAsync(new DepositNotificationsPageDto([], null));
        var vm = new DepositNotificationsViewModel(payments.Object, Mock.Of<INavigationService>(),
            new FakeSessionState(User(UserRoleConstants.Student)));
        vm.Activate();
        await vm.RefreshAsync();
        Assert.That(vm.ErrorMessage, Is.Not.Empty);
        Assert.That(vm.ShowEmpty, Is.False);
        await vm.RefreshAsync();
        Assert.That(vm.ErrorMessage, Is.Null);
        Assert.That(vm.ShowEmpty, Is.True);
        vm.Deactivate();
    }

    [Test]
    public async Task Notifications_GuestAndAdminCannotRequestTheInbox()
    {
        var session = new FakeSessionState(null);
        var payments = new Mock<IDepositPaymentService>();
        var vm = new DepositNotificationsViewModel(payments.Object, Mock.Of<INavigationService>(), session);
        vm.Activate();
        await vm.RefreshAsync();
        session.SignIn(User(UserRoleConstants.Admin));
        await vm.RefreshAsync();
        payments.Verify(p => p.GetNotificationsAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
        vm.Deactivate();
    }
}
