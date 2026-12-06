using System.Net;
using RoomToRentRadar.Models;
using RoomToRentRadar.Services.Api;
using RoomToRentRadar.Services.ErrorHandling;
using RoomToRentRadar.Services.Interactions;
using RoomToRentRadar.Services.Navigation;
using RoomToRentRadar.Services.Payments;
using RoomToRentRadar.Shared.Payments;
using RoomToRentRadar.ViewModels;

namespace RoomToRentRadarUnitTests;

[TestFixture]
public class BookingDetailViewModelTests
{
    private static readonly Guid BookingId = Guid.Parse("9c1f6a3e-2b4d-4e8f-8a1c-5d7e9b0f2a46");
    private static readonly Guid ListingId = Guid.Parse("3a7d9c22-1f5e-4b8a-9c6d-2e0f4a8b1357");

    [Test]
    public async Task LoadAsync_WhenBookingPending_ShowsPendingStatusAndPaymentState()
    {
        var client = new FakeBookingPaymentsApiClient
        {
            Result = CreateBooking(BookingStatus.PendingPayment, PaymentStatus.Pending)
        };
        var viewModel = CreateViewModel(client);

        ApplyBookingId(viewModel, BookingId);
        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(BookingDetailState.Content));
            Assert.That(viewModel.IsContentVisible, Is.True);
            Assert.That(viewModel.ListingTitleText, Is.EqualTo("Sunny room"));
            Assert.That(viewModel.ListingAddressText, Is.EqualTo("12 Nguyen Trai"));
            Assert.That(viewModel.StatusDisplayText, Is.EqualTo("Đang chờ thanh toán"));
            Assert.That(viewModel.StatusNoteText, Does.Contain("Hoàn tất thanh toán"));
            Assert.That(viewModel.StatusNoteText, Does.Not.Contain("SePay"));
            Assert.That(viewModel.PaymentStatusText, Is.EqualTo("Chờ thanh toán"));
            Assert.That(viewModel.AmountDisplayText, Is.EqualTo("5.000.000 đ"));
            Assert.That(viewModel.TxnRefText, Is.EqualTo("0123456789abcdef0123"));
            Assert.That(viewModel.IsPendingPayment, Is.True);
            Assert.That(client.RequestedBookingIds, Is.EqualTo(new[] { BookingId }));
        });
    }

    [Test]
    public async Task LoadAsync_WhenBookingDeposited_ShowsSuccessStatus()
    {
        var client = new FakeBookingPaymentsApiClient
        {
            Result = CreateBooking(BookingStatus.Deposited, PaymentStatus.Succeeded) with
            {
                DepositedAt = DateTime.UtcNow
            }
        };
        var viewModel = CreateViewModel(client);

        ApplyBookingId(viewModel, BookingId);
        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(BookingDetailState.Content));
            Assert.That(viewModel.StatusDisplayText, Is.EqualTo("Đã đặt cọc thành công"));
            Assert.That(viewModel.PaymentStatusText, Is.EqualTo("Thành công"));
            Assert.That(viewModel.StatusNoteText, Does.Contain("Chủ phòng đã được thông báo"));
            Assert.That(viewModel.StatusNoteText, Does.Not.Contain("MÔ PHỎNG"));
            Assert.That(viewModel.IsPendingPayment, Is.False);
        });
    }

    [Test]
    public async Task LoadAsync_WhenDemoBookingRefreshedAndReopened_ShowsNeutralNote()
    {
        var client = new FakeBookingPaymentsApiClient
        {
            Result = CreateBooking(BookingStatus.Deposited, PaymentStatus.Succeeded) with
            {
                TxnRef = "demo-0123456789abcdef0123",
                DepositedAt = DateTime.UtcNow
            }
        };
        var viewModel = CreateViewModel(client);

        ApplyBookingId(viewModel, BookingId);
        await AwaitAutoStartedLoadAsync(viewModel);
        AssertDemoSuccess(viewModel);

        await viewModel.LoadCommand.ExecuteAsync(null);
        AssertDemoSuccess(viewModel);

        // A fresh page has no checkout or return-link state; only the saved TxnRef identifies the demo.
        var reopened = CreateViewModel(client);
        ApplyBookingId(reopened, BookingId);
        await AwaitAutoStartedLoadAsync(reopened);
        AssertDemoSuccess(reopened);
        Assert.That(client.RequestedBookingIds, Is.EqualTo(new[] { BookingId, BookingId, BookingId }));
    }

    [TestCase(BookingStatus.Cancelled, PaymentStatus.Failed)]
    [TestCase(BookingStatus.PendingPayment, PaymentStatus.Pending)]
    public async Task LoadAsync_WhenDemoReferenceButNotDeposited_DoesNotClaimSuccess(
        BookingStatus status,
        PaymentStatus paymentStatus)
    {
        var viewModel = CreateViewModel(new FakeBookingPaymentsApiClient
        {
            Result = CreateBooking(status, paymentStatus) with { TxnRef = "demo-not-successful" }
        });

        ApplyBookingId(viewModel, BookingId);
        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.StatusDisplayText, Is.Not.EqualTo("Đã đặt cọc thành công"));
            Assert.That(viewModel.PaymentStatusText, Is.Not.EqualTo("Thành công"));
            Assert.That(viewModel.StatusNoteText, Does.Not.Contain("Chủ phòng đã được thông báo"));
        });
    }

    private static void AssertDemoSuccess(BookingDetailViewModel viewModel)
    {
        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(BookingDetailState.Content));
            Assert.That(viewModel.StatusDisplayText, Is.EqualTo("Đã đặt cọc thành công"));
            Assert.That(viewModel.PaymentStatusText, Is.EqualTo("Thành công"));
            Assert.That(viewModel.StatusNoteText, Is.EqualTo("Bạn có thể kiểm tra thông tin và trạng thái tại chi tiết đặt cọc."));
            Assert.That(viewModel.StatusNoteText, Does.Not.Contain("MÔ PHỎNG"));
            Assert.That(viewModel.StatusNoteText, Does.Not.Contain("chuyển tiền"));
            Assert.That(viewModel.StatusNoteText, Does.Not.Contain("Chủ phòng đã được thông báo"));
            Assert.That(viewModel.TxnRefText, Does.StartWith("demo-"));
            Assert.That(viewModel.IsPendingPayment, Is.False);
            Assert.That(viewModel.IsProcessingReturnVisible, Is.False);
        });
    }

    [Test]
    public async Task LoadAsync_WhenBookingCancelled_ShowsCancelledStatus()
    {
        var client = new FakeBookingPaymentsApiClient
        {
            Result = CreateBooking(BookingStatus.Cancelled, PaymentStatus.Failed)
        };
        var viewModel = CreateViewModel(client);

        ApplyBookingId(viewModel, BookingId);
        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.StatusDisplayText, Is.EqualTo("Đã hủy"));
            Assert.That(viewModel.PaymentStatusText, Is.EqualTo("Thất bại"));
            Assert.That(viewModel.IsPendingPayment, Is.False);
        });
    }

    [Test]
    public async Task LoadAsync_WhenBookingExpired_ShowsExpiredStatus()
    {
        var client = new FakeBookingPaymentsApiClient
        {
            Result = CreateBooking(BookingStatus.Expired, PaymentStatus.Expired)
        };
        var viewModel = CreateViewModel(client);

        ApplyBookingId(viewModel, BookingId);
        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.StatusDisplayText, Is.EqualTo("Đã hết hạn"));
            Assert.That(viewModel.PaymentStatusText, Is.EqualTo("Hết hạn"));
        });
    }

    [Test]
    public async Task LoadAsync_WhenBookingNotFound_ShowsNotFoundState()
    {
        var viewModel = CreateViewModel(new FakeBookingPaymentsApiClient { Result = null });

        ApplyBookingId(viewModel, BookingId);
        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(BookingDetailState.NotFound));
            Assert.That(viewModel.IsNotFoundVisible, Is.True);
            Assert.That(viewModel.Booking, Is.Null);
        });
    }

    [Test]
    public async Task LoadAsync_WhenApiFails_ShowsErrorAndHandlesException()
    {
        var errorHandler = new FakeErrorHandler();
        var viewModel = CreateViewModel(
            new FakeBookingPaymentsApiClient { Exception = new InvalidOperationException("boom") },
            errorHandler);

        ApplyBookingId(viewModel, BookingId);
        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(BookingDetailState.Error));
            Assert.That(viewModel.IsErrorVisible, Is.True);
            Assert.That(errorHandler.HandledExceptions, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task ApplyQueryAttributes_WithProcessingResult_ShowsProcessingBannerWhilePending()
    {
        var client = new FakeBookingPaymentsApiClient
        {
            Result = CreateBooking(BookingStatus.PendingPayment, PaymentStatus.Pending)
        };
        var viewModel = CreateViewModel(client);

        ApplyBookingId(viewModel, BookingId, result: BookingDetailViewModel.ProcessingResult);
        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.IsProcessingReturnVisible, Is.True);
            Assert.That(viewModel.IsInvalidReturnVisible, Is.False);
        });

        client.Result = CreateBooking(BookingStatus.Deposited, PaymentStatus.Succeeded);
        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(BookingDetailState.Content));
            Assert.That(viewModel.StatusDisplayText, Is.EqualTo("Đã đặt cọc thành công"));
            Assert.That(viewModel.IsProcessingReturnVisible, Is.False);
        });
    }

    [Test]
    public async Task ApplyQueryAttributes_WithInvalidResult_ShowsInvalidBanner()
    {
        var viewModel = CreateViewModel(new FakeBookingPaymentsApiClient
        {
            Result = CreateBooking(BookingStatus.PendingPayment, PaymentStatus.Pending)
        });

        ApplyBookingId(viewModel, BookingId, result: BookingDetailViewModel.InvalidResult);
        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.IsInvalidReturnVisible, Is.True);
            Assert.That(viewModel.IsProcessingReturnVisible, Is.False);
            // The server state stays authoritative; the banner never marks success.
            Assert.That(viewModel.StatusDisplayText, Is.EqualTo("Đang chờ thanh toán"));
        });
    }

    [Test]
    public async Task RefreshCommand_WhenPaymentConfirmed_UpdatesStatusFromServer()
    {
        var client = new FakeBookingPaymentsApiClient
        {
            Result = CreateBooking(BookingStatus.PendingPayment, PaymentStatus.Pending)
        };
        var viewModel = CreateViewModel(client);

        ApplyBookingId(viewModel, BookingId);
        await AwaitAutoStartedLoadAsync(viewModel);
        Assert.That(viewModel.StatusDisplayText, Is.EqualTo("Đang chờ thanh toán"));

        client.Result = CreateBooking(BookingStatus.Deposited, PaymentStatus.Succeeded);
        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.StatusDisplayText, Is.EqualTo("Đã đặt cọc thành công"));
            Assert.That(viewModel.PaymentStatusText, Is.EqualTo("Thành công"));
            Assert.That(client.RequestedBookingIds, Has.Count.EqualTo(2));
        });
    }

    [Test]
    public async Task ApplyQueryAttributes_WithoutValidId_ShowsNotFound()
    {
        var viewModel = CreateViewModel(new FakeBookingPaymentsApiClient
        {
            Result = CreateBooking(BookingStatus.PendingPayment, PaymentStatus.Pending)
        });

        viewModel.ApplyQueryAttributes(new Dictionary<string, object>());
        await Task.Yield();

        Assert.That(viewModel.State, Is.EqualTo(BookingDetailState.NotFound));
    }

    [Test]
    public async Task GoBackCommand_WhenInvoked_NavigatesBack()
    {
        var navigation = new FakeNavigationService();
        var viewModel = CreateViewModel(
            new FakeBookingPaymentsApiClient
            {
                Result = CreateBooking(BookingStatus.PendingPayment, PaymentStatus.Pending)
            },
            navigation: navigation);

        await viewModel.GoBackCommand.ExecuteAsync(null);

        Assert.That(navigation.GoBackCount, Is.EqualTo(1));
    }

    [Test]
    public async Task CancelBookingCommand_WhenSuccessfulDemo_IsAvailableOnlyInDebug()
    {
        var client = new FakeBookingPaymentsApiClient { Result = DemoBooking() };
        var prompt = new FakeAlertPrompt();
        var model = CreateViewModel(client, alertPrompt: prompt);
        ApplyBookingId(model, BookingId);
        await AwaitAutoStartedLoadAsync(model);

#if DEBUG
        Assert.Multiple(() =>
        {
            Assert.That(model.IsCancelBookingVisible, Is.True);
            Assert.That(model.IsCancelEnabled, Is.True);
            Assert.That(model.CancelBookingCommand.CanExecute(null), Is.True);
        });
#else
        await model.CancelBookingCommand.ExecuteAsync(null);
        Assert.Multiple(() =>
        {
            Assert.That(model.IsCancelBookingVisible, Is.False);
            Assert.That(prompt.ConfirmationCount, Is.EqualTo(1));
            Assert.That(client.CancelledBookingIds, Is.Empty);
            Assert.That(client.CancelledPendingBookingIds, Is.EqualTo(new[] { BookingId }));
            Assert.That(model.IsRefunded, Is.False);
            Assert.That(model.IsCancelSuccessVisible, Is.True);
        });
#endif
    }

    [TestCase(BookingStatus.Cancelled, PaymentStatus.Failed, "demo-failed")]
    [TestCase(BookingStatus.Cancelled, PaymentStatus.Refunded, "demo-refunded")]
    [TestCase(BookingStatus.Expired, PaymentStatus.Expired, "demo-expired")]
    [TestCase(BookingStatus.Cancelled, PaymentStatus.Succeeded, "real-cancelled")]
    public async Task CancelBookingCommand_WhenIneligible_NeverPromptsOrSubmits(
        BookingStatus status, PaymentStatus? paymentStatus, string? txnRef)
    {
        var client = new FakeBookingPaymentsApiClient { Result = CreateBooking(status, paymentStatus) with { TxnRef = txnRef } };
        var prompt = new FakeAlertPrompt();
        var model = CreateViewModel(client, alertPrompt: prompt);
        ApplyBookingId(model, BookingId);
        await AwaitAutoStartedLoadAsync(model);

        await model.CancelBookingCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(model.IsCancelBookingVisible, Is.False);
            Assert.That(model.CancelBookingCommand.CanExecute(null), Is.False);
            Assert.That(prompt.ConfirmationCount, Is.Zero);
            Assert.That(client.CancelledBookingIds, Is.Empty);
        });
    }

    [Test]
    public async Task LoadAsync_WhenResponseBelongsToDifferentBooking_DoesNotOfferCancellation()
    {
        var client = new FakeBookingPaymentsApiClient { Result = DemoBooking() with { BookingId = ListingId } };
        var prompt = new FakeAlertPrompt();
        var model = CreateViewModel(client, alertPrompt: prompt);
        ApplyBookingId(model, BookingId);
        await AwaitAutoStartedLoadAsync(model);

        await model.CancelBookingCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(model.IsContentVisible, Is.False);
            Assert.That(model.IsCancelBookingVisible, Is.False);
            Assert.That(model.IsRefunded, Is.False);
            Assert.That(prompt.ConfirmationCount, Is.Zero);
            Assert.That(client.CancelledBookingIds, Is.Empty);
        });
    }

    [Test]
    public async Task LoadAsync_WhenRefunded_RefreshAndReopenPreserveServerResult()
    {
        var client = new FakeBookingPaymentsApiClient { Result = RefundedBooking() };
        var model = CreateViewModel(client);
        ApplyBookingId(model, BookingId, BookingDetailViewModel.InvalidResult);
        await AwaitAutoStartedLoadAsync(model);
        AssertRefunded(model);

        await model.LoadCommand.ExecuteAsync(null);
        AssertRefunded(model);

        var reopened = CreateViewModel(client);
        ApplyBookingId(reopened, BookingId);
        await AwaitAutoStartedLoadAsync(reopened);
        AssertRefunded(reopened);
        Assert.That(client.RequestedBookingIds, Is.EqualTo(new[] { BookingId, BookingId, BookingId }));
    }

    [TestCase(BookingStatus.Cancelled, PaymentStatus.Failed)]
    [TestCase(BookingStatus.Cancelled, PaymentStatus.Succeeded)]
    [TestCase(BookingStatus.Cancelled, PaymentStatus.Pending)]
    [TestCase(BookingStatus.Cancelled, null)]
    [TestCase(BookingStatus.Deposited, PaymentStatus.Refunded)]
    [TestCase(BookingStatus.PendingPayment, PaymentStatus.Refunded)]
    [TestCase(BookingStatus.Expired, PaymentStatus.Refunded)]
    public async Task LoadAsync_WithoutCancelledRefundedPair_DoesNotShowRefundPanel(
        BookingStatus status, PaymentStatus? paymentStatus)
    {
        var model = CreateViewModel(new FakeBookingPaymentsApiClient
        {
            Result = CreateBooking(status, paymentStatus) with { TxnRef = "demo-reference" }
        });
        ApplyBookingId(model, BookingId);
        await AwaitAutoStartedLoadAsync(model);

        Assert.Multiple(() =>
        {
            Assert.That(model.IsRefunded, Is.False);
            Assert.That(model.IsDeposited, Is.EqualTo(status == BookingStatus.Deposited));
            Assert.That(model.IsStatusPanelVisible, Is.EqualTo(status != BookingStatus.Deposited));
            Assert.That(model.StatusDisplayText, Is.Not.EqualTo("Đã hoàn tiền"));
            Assert.That(model.OpenBookingsCommand.CanExecute(null), Is.EqualTo(status == BookingStatus.Deposited));
        });
    }

    [Test]
    public async Task LoadCommand_WhenAlreadyLoading_CoalescesRequestsAndPreservesResult()
    {
        var response = new TaskCompletionSource<BookingDetailDto?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var client = new FakeBookingPaymentsApiClient { Fetch = (_, _) => response.Task };
        var model = CreateViewModel(client);
        ApplyBookingId(model, BookingId);
        var first = AwaitAutoStartedLoadAsync(model);
        try
        {
            Assert.That(model.LoadCommand.CanExecute(null), Is.False);
            await model.LoadCommand.ExecuteAsync(null);
            Assert.That(client.RequestedBookingIds, Is.EqualTo(new[] { BookingId }));
        }
        finally
        {
            response.TrySetResult(RefundedBooking());
            await first;
        }

        AssertRefunded(model);
        Assert.That(model.IsRefreshEnabled, Is.True);
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task ApplyQueryAttributes_WhenOldLoadCompletes_DoesNotReplaceCurrentBooking(bool fails)
    {
        var response = new TaskCompletionSource<BookingDetailDto?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var client = new FakeBookingPaymentsApiClient { Fetch = (_, _) => response.Task };
        var errors = new FakeErrorHandler();
        var model = CreateViewModel(client, errors);
        ApplyBookingId(model, BookingId);
        var oldLoad = AwaitAutoStartedLoadAsync(model);
        var oldToken = client.LastLoadToken;
        var current = DemoBooking() with { BookingId = ListingId, ListingTitle = "Current booking" };
        client.Fetch = null;
        client.Result = current;

        try
        {
            ApplyBookingId(model, ListingId);
            await AwaitAutoStartedLoadAsync(model);
            Assert.That(oldToken.IsCancellationRequested, Is.True);
        }
        finally
        {
            if (fails)
                response.TrySetException(new HttpRequestException("Late failure"));
            else
                response.TrySetResult(RefundedBooking());
            await oldLoad;
        }

        Assert.Multiple(() =>
        {
            Assert.That(model.Booking, Is.EqualTo(current));
            Assert.That(model.ListingTitleText, Is.EqualTo("Current booking"));
            Assert.That(model.IsRefunded, Is.False);
            Assert.That(model.IsCancelErrorVisible, Is.False);
            Assert.That(errors.HandledExceptions, Is.Empty);
        });
    }

    [TestCase(BookingStatus.PendingPayment, PaymentStatus.Pending)]
    [TestCase(BookingStatus.Cancelled, PaymentStatus.Failed)]
    [TestCase(BookingStatus.Expired, PaymentStatus.Expired)]
    public async Task OpenBookingsCommand_WhenNotDepositedOrRefunded_DoesNotNavigate(
        BookingStatus status, PaymentStatus paymentStatus)
    {
        var navigation = new FakeNavigationService();
        var model = CreateViewModel(
            new FakeBookingPaymentsApiClient { Result = CreateBooking(status, paymentStatus) },
            navigation: navigation);
        ApplyBookingId(model, BookingId);
        await AwaitAutoStartedLoadAsync(model);

        await model.OpenBookingsCommand.ExecuteAsync(null);

        Assert.That(navigation.BookingsCount, Is.Zero);
    }

    [Test]
    public async Task OpenBookingsCommand_WhenDeposited_NavigatesToMyBookings()
    {
        var navigation = new FakeNavigationService();
        var model = CreateViewModel(
            new FakeBookingPaymentsApiClient { Result = CreateBooking(BookingStatus.Deposited, PaymentStatus.Succeeded) },
            navigation: navigation);
        ApplyBookingId(model, BookingId);
        await AwaitAutoStartedLoadAsync(model);

        Assert.Multiple(() =>
        {
            Assert.That(model.IsDeposited, Is.True);
            Assert.That(model.IsStatusPanelVisible, Is.False);
            Assert.That(model.IsRefreshButtonVisible, Is.False);
            Assert.That(model.IsPayNowVisible, Is.False);
            Assert.That(model.OpenBookingsCommand.CanExecute(null), Is.True);
        });

        await model.OpenBookingsCommand.ExecuteAsync(null);

        Assert.That(navigation.BookingsCount, Is.EqualTo(1));
    }

    [TestCase(BookingStatus.PendingPayment, PaymentStatus.Pending, false, true, true, true)]
    [TestCase(BookingStatus.Deposited, PaymentStatus.Succeeded, true, false, false, false)]
    [TestCase(BookingStatus.Cancelled, PaymentStatus.Failed, false, true, true, true)]
    [TestCase(BookingStatus.Cancelled, PaymentStatus.Refunded, false, false, false, false)]
    [TestCase(BookingStatus.Expired, PaymentStatus.Expired, false, true, true, true)]
    public async Task DepositedPanelAndRefreshVisibility_MatchBookingStatus(
        BookingStatus status,
        PaymentStatus paymentStatus,
        bool expectedDeposited,
        bool expectedRefreshVisible,
        bool expectedStatusPanelVisible,
        bool expectedInvalidReturnVisible)
    {
        var model = CreateViewModel(new FakeBookingPaymentsApiClient
        {
            Result = CreateBooking(status, paymentStatus)
        });

        ApplyBookingId(model, BookingId, result: "invalid");
        await AwaitAutoStartedLoadAsync(model);

        Assert.Multiple(() =>
        {
            Assert.That(model.IsDeposited, Is.EqualTo(expectedDeposited));
            Assert.That(model.IsRefreshButtonVisible, Is.EqualTo(expectedRefreshVisible));
            Assert.That(model.IsStatusPanelVisible, Is.EqualTo(expectedStatusPanelVisible));
            Assert.That(model.IsInvalidReturnVisible, Is.EqualTo(expectedInvalidReturnVisible));
        });
    }

    [Test]
    public async Task OpenBookingsCommand_WhenTappedTwice_NavigatesOnlyOnceAndReenables()
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var navigation = new FakeNavigationService { BookingsTask = completion.Task };
        var model = CreateViewModel(new FakeBookingPaymentsApiClient { Result = RefundedBooking() }, navigation: navigation);
        ApplyBookingId(model, BookingId);
        await AwaitAutoStartedLoadAsync(model);

        var first = model.OpenBookingsCommand.ExecuteAsync(null);
        Task second = Task.CompletedTask;
        try
        {
            Assert.That(model.OpenBookingsCommand.CanExecute(null), Is.False);
            second = model.OpenBookingsCommand.ExecuteAsync(null);
            Assert.That(navigation.BookingsCount, Is.EqualTo(1));
        }
        finally
        {
            completion.TrySetResult();
            await Task.WhenAll(first, second);
        }
        Assert.That(model.OpenBookingsCommand.CanExecute(null), Is.True);
    }

    [Test]
    public async Task OpenBookingsCommand_WhenNavigationFails_ReportsErrorAndAllowsRetry()
    {
        var error = new InvalidOperationException("Navigation failed");
        var navigation = new FakeNavigationService { BookingsTask = Task.FromException(error) };
        var errors = new FakeErrorHandler();
        var model = CreateViewModel(new FakeBookingPaymentsApiClient { Result = RefundedBooking() }, errors, navigation);
        ApplyBookingId(model, BookingId);
        await AwaitAutoStartedLoadAsync(model);

        await model.OpenBookingsCommand.ExecuteAsync(null);
        navigation.BookingsTask = Task.CompletedTask;
        await model.OpenBookingsCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(errors.HandledExceptions, Is.EqualTo(new[] { error }));
            Assert.That(navigation.BookingsCount, Is.EqualTo(2));
            Assert.That(model.OpenBookingsCommand.CanExecute(null), Is.True);
        });
    }

#if DEBUG
    [Test]
    public async Task CancelBookingCommand_WhenAccepted_RequestsSameIdAndShowsServerRefundAmount()
    {
        var response = new TaskCompletionSource<BookingDetailDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var client = new FakeBookingPaymentsApiClient { Result = DemoBooking(), Cancel = (_, _) => response.Task };
        var prompt = new FakeAlertPrompt();
        var model = CreateViewModel(client, alertPrompt: prompt);
        ApplyBookingId(model, BookingId);
        await AwaitAutoStartedLoadAsync(model);
        var changed = new List<string?>();
        model.PropertyChanged += (_, args) => changed.Add(args.PropertyName);
        var commandChanges = 0;
        model.CancelBookingCommand.CanExecuteChanged += (_, _) => commandChanges++;

        var cancel = model.CancelBookingCommand.ExecuteAsync(null);
        try
        {
            Assert.Multiple(() =>
            {
                Assert.That(prompt.ConfirmationCount, Is.EqualTo(1));
                Assert.That(prompt.Message, Does.Contain("5.000.000 đ"));
                Assert.That(client.CancelledBookingIds, Is.EqualTo(new[] { BookingId }));
                Assert.That(model.IsCancelling, Is.True);
                Assert.That(model.IsRefunded, Is.False, "A submitted request is not proof of a refund.");
                Assert.That(model.CancelBookingCommand.CanExecute(null), Is.False);
            });
        }
        finally
        {
            response.TrySetResult(RefundedBooking() with { Amount = 4_250_000 });
            await cancel;
        }

        AssertRefunded(model, "4.250.000 đ");
        Assert.Multiple(() =>
        {
            Assert.That(changed, Does.Contain(nameof(model.IsRefunded)));
            Assert.That(changed, Does.Contain(nameof(model.IsCancelBookingVisible)));
            Assert.That(changed, Does.Contain(nameof(model.AmountDisplayText)));
            Assert.That(commandChanges, Is.GreaterThan(0));
            Assert.That(model.IsCancelErrorVisible, Is.False);
        });
        await model.CancelBookingCommand.ExecuteAsync(null);
        Assert.That(client.CancelledBookingIds, Is.EqualTo(new[] { BookingId }));
    }

    [Test]
    public async Task CancelBookingCommand_WhenDeclined_KeepsDepositAndCanTryAgain()
    {
        var client = new FakeBookingPaymentsApiClient { Result = DemoBooking() };
        var prompt = new FakeAlertPrompt { Accepted = false };
        var model = CreateViewModel(client, alertPrompt: prompt);
        ApplyBookingId(model, BookingId);
        await AwaitAutoStartedLoadAsync(model);

        await model.CancelBookingCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(prompt.ConfirmationCount, Is.EqualTo(1));
            Assert.That(client.CancelledBookingIds, Is.Empty);
            Assert.That(model.Booking, Is.EqualTo(client.Result));
            Assert.That(model.IsRefunded, Is.False);
            Assert.That(model.IsCancelling, Is.False);
            Assert.That(model.IsCancelEnabled, Is.True);
            Assert.That(model.IsCancelErrorVisible, Is.False);
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task CancelBookingCommand_WhilePromptOrRequestPending_GuardsDuplicateLoadAndNavigation(bool requestPending)
    {
        var confirmation = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var response = new TaskCompletionSource<BookingDetailDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var client = new FakeBookingPaymentsApiClient { Result = DemoBooking(), Cancel = (_, _) => response.Task };
        var prompt = new FakeAlertPrompt { ConfirmationTask = requestPending ? Task.FromResult(true) : confirmation.Task };
        var navigation = new FakeNavigationService();
        var model = CreateViewModel(client, navigation: navigation, alertPrompt: prompt);
        ApplyBookingId(model, BookingId);
        await AwaitAutoStartedLoadAsync(model);

        var first = model.CancelBookingCommand.ExecuteAsync(null);
        try
        {
            Assert.Multiple(() =>
            {
                Assert.That(model.IsCancelling, Is.True);
                Assert.That(model.CancelBookingCommand.CanExecute(null), Is.False);
                Assert.That(model.LoadCommand.CanExecute(null), Is.False);
                Assert.That(model.GoBackCommand.CanExecute(null), Is.False);
                Assert.That(model.OpenBookingsCommand.CanExecute(null), Is.False);
            });
            await model.CancelBookingCommand.ExecuteAsync(null);
            await model.LoadCommand.ExecuteAsync(null);
            await model.GoBackCommand.ExecuteAsync(null);
            await model.OpenBookingsCommand.ExecuteAsync(null);
            Assert.Multiple(() =>
            {
                Assert.That(prompt.ConfirmationCount, Is.EqualTo(1));
                Assert.That(client.RequestedBookingIds, Is.EqualTo(new[] { BookingId }));
                Assert.That(client.CancelledBookingIds, Has.Count.EqualTo(requestPending ? 1 : 0));
                Assert.That(navigation.GoBackCount, Is.Zero);
                Assert.That(navigation.BookingsCount, Is.Zero);
            });
        }
        finally
        {
            confirmation.TrySetResult(true);
            response.TrySetResult(RefundedBooking());
            await first;
        }

        AssertRefunded(model);
        Assert.That(client.CancelledBookingIds, Is.EqualTo(new[] { BookingId }));
    }

    [TestCase(0)]
    [TestCase(401)]
    [TestCase(404)]
    [TestCase(409)]
    public async Task CancelBookingCommand_WhenRequestFails_RequiresRefreshAndRecoversWithoutFalseRefund(int status)
    {
        Exception error = status == 0
            ? new HttpRequestException("Offline")
            : new ApiException((HttpStatusCode)status, "Cancellation rejected", "cancellation_error");
        var client = new FakeBookingPaymentsApiClient { Result = DemoBooking(), Cancel = (_, _) => Task.FromException<BookingDetailDto>(error) };
        var navigation = new FakeNavigationService();
        var model = CreateViewModel(client, navigation: navigation);
        ApplyBookingId(model, BookingId);
        await AwaitAutoStartedLoadAsync(model);

        await model.CancelBookingCommand.ExecuteAsync(null);
        await model.CancelBookingCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(model.IsRefunded, Is.False);
            Assert.That(model.Booking, Is.EqualTo(client.Result));
            Assert.That(model.IsCancelErrorVisible, Is.True);
            Assert.That(model.CancelErrorMessage, Is.Not.Empty);
            Assert.That(model.IsCancelling, Is.False);
            Assert.That(model.CancelBookingCommand.CanExecute(null), Is.False);
            Assert.That(model.LoadCommand.CanExecute(null), Is.True);
            Assert.That(model.GoBackCommand.CanExecute(null), Is.True);
            Assert.That(model.IsSignInRequired, Is.EqualTo(status == 401));
            Assert.That(client.CancelledBookingIds, Is.EqualTo(new[] { BookingId }));
        });
        if (status == 401)
        {
            await model.SignInCommand.ExecuteAsync(null);
            Assert.That(navigation.SignInCount, Is.EqualTo(1));
        }

        await model.LoadCommand.ExecuteAsync(null);
        Assert.Multiple(() =>
        {
            Assert.That(model.IsCancelErrorVisible, Is.False);
            Assert.That(model.IsSignInRequired, Is.False);
            Assert.That(model.CancelBookingCommand.CanExecute(null), Is.True);
        });
        client.Cancel = null;
        await model.CancelBookingCommand.ExecuteAsync(null);
        AssertRefunded(model);
        Assert.That(client.CancelledBookingIds, Is.EqualTo(new[] { BookingId, BookingId }));
    }

    [Test]
    public async Task CancelBookingCommand_WhenResponseLost_RefreshCanConfirmServerRefund()
    {
        var client = new FakeBookingPaymentsApiClient
        {
            Result = DemoBooking(),
            Cancel = (_, _) => Task.FromException<BookingDetailDto>(new HttpRequestException("Response lost"))
        };
        var model = CreateViewModel(client);
        ApplyBookingId(model, BookingId);
        await AwaitAutoStartedLoadAsync(model);
        await model.CancelBookingCommand.ExecuteAsync(null);
        Assert.That(model.IsRefunded, Is.False);
        client.Result = RefundedBooking();

        await model.LoadCommand.ExecuteAsync(null);

        AssertRefunded(model);
        Assert.Multiple(() =>
        {
            Assert.That(model.IsCancelErrorVisible, Is.False);
            Assert.That(client.CancelledBookingIds, Is.EqualTo(new[] { BookingId }));
        });
    }

    [TestCase(BookingStatus.Cancelled, PaymentStatus.Failed)]
    [TestCase(BookingStatus.Deposited, PaymentStatus.Succeeded)]
    [TestCase(BookingStatus.Deposited, PaymentStatus.Refunded)]
    public async Task CancelBookingCommand_WhenResponseDoesNotProveRefund_ShowsRecoverableError(
        BookingStatus status, PaymentStatus paymentStatus)
    {
        var client = new FakeBookingPaymentsApiClient
        {
            Result = DemoBooking(), CancelResult = CreateBooking(status, paymentStatus)
        };
        var model = CreateViewModel(client);
        ApplyBookingId(model, BookingId);
        await AwaitAutoStartedLoadAsync(model);

        await model.CancelBookingCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(model.IsRefunded, Is.False);
            Assert.That(model.IsCancelErrorVisible, Is.True);
            Assert.That(model.IsRefreshEnabled, Is.True);
            Assert.That(model.IsCancelling, Is.False);
            Assert.That(model.OpenBookingsCommand.CanExecute(null), Is.EqualTo(status == BookingStatus.Deposited));
        });
    }

    [Test]
    public async Task CancelBookingCommand_WhenResponseIdDiffers_DoesNotDisplayAnotherBookingsRefund()
    {
        var client = new FakeBookingPaymentsApiClient { Result = DemoBooking(), CancelResult = RefundedBooking() with { BookingId = ListingId } };
        var model = CreateViewModel(client);
        ApplyBookingId(model, BookingId);
        await AwaitAutoStartedLoadAsync(model);

        await model.CancelBookingCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(model.Booking, Is.EqualTo(client.Result));
            Assert.That(model.IsRefunded, Is.False);
            Assert.That(model.IsCancelErrorVisible, Is.True);
            Assert.That(model.IsRefreshEnabled, Is.True);
        });
    }

    [Test]
    public async Task ApplyQueryAttributes_WhenChangedDuringConfirmation_DoesNotSubmitOldBooking()
    {
        var confirmation = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var prompt = new FakeAlertPrompt { ConfirmationTask = confirmation.Task };
        var client = new FakeBookingPaymentsApiClient { Result = DemoBooking() };
        var model = CreateViewModel(client, alertPrompt: prompt);
        ApplyBookingId(model, BookingId);
        await AwaitAutoStartedLoadAsync(model);
        var cancel = model.CancelBookingCommand.ExecuteAsync(null);
        var current = DemoBooking() with { BookingId = ListingId };
        client.Result = current;

        try
        {
            ApplyBookingId(model, ListingId);
            await AwaitAutoStartedLoadAsync(model);
            Assert.That(prompt.LastToken.IsCancellationRequested, Is.True);
        }
        finally
        {
            confirmation.TrySetResult(true);
            await cancel;
        }

        Assert.Multiple(() =>
        {
            Assert.That(client.CancelledBookingIds, Is.Empty);
            Assert.That(model.Booking, Is.EqualTo(current));
            Assert.That(model.IsRefunded, Is.False);
            Assert.That(model.IsCancelling, Is.False);
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task ApplyQueryAttributes_WhenOldCancellationCompletes_IgnoresStaleResultOrError(bool fails)
    {
        var response = new TaskCompletionSource<BookingDetailDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var client = new FakeBookingPaymentsApiClient { Result = DemoBooking(), Cancel = (_, _) => response.Task };
        var model = CreateViewModel(client);
        ApplyBookingId(model, BookingId);
        await AwaitAutoStartedLoadAsync(model);
        var cancel = model.CancelBookingCommand.ExecuteAsync(null);
        var oldToken = client.LastCancelToken;
        var current = DemoBooking() with { BookingId = ListingId };
        client.Result = current;

        try
        {
            ApplyBookingId(model, ListingId);
            await AwaitAutoStartedLoadAsync(model);
            Assert.That(oldToken.IsCancellationRequested, Is.True);
        }
        finally
        {
            if (fails)
                response.TrySetException(new ApiException(HttpStatusCode.Unauthorized, "Late error", "unauthorized"));
            else
                response.TrySetResult(RefundedBooking());
            await cancel;
        }

        Assert.Multiple(() =>
        {
            Assert.That(model.Booking, Is.EqualTo(current));
            Assert.That(model.IsRefunded, Is.False);
            Assert.That(model.IsCancelErrorVisible, Is.False);
            Assert.That(model.IsSignInRequired, Is.False);
            Assert.That(model.IsCancelling, Is.False);
            Assert.That(model.IsCancelEnabled, Is.True);
        });
    }
#endif

    private static BookingDetailDto DemoBooking()
        => CreateBooking(BookingStatus.Deposited, PaymentStatus.Succeeded) with
        {
            TxnRef = "demo-original-reference",
            DepositedAt = new DateTime(2026, 12, 1, 8, 1, 0, DateTimeKind.Utc)
        };

    private static BookingDetailDto RefundedBooking()
        => DemoBooking() with { Status = BookingStatus.Cancelled, PaymentStatus = PaymentStatus.Refunded };

    private static void AssertRefunded(BookingDetailViewModel model, string amount = "5.000.000 đ")
    {
        Assert.Multiple(() =>
        {
            Assert.That(model.State, Is.EqualTo(BookingDetailState.Content));
            Assert.That(model.IsRefunded, Is.True);
            Assert.That(model.StatusDisplayText, Is.EqualTo("Đã hoàn tiền"));
            Assert.That(model.PaymentStatusText, Is.EqualTo("Đã hoàn tiền"));
            Assert.That(model.AmountDisplayText, Is.EqualTo(amount));
            Assert.That(model.IsStatusPanelVisible, Is.False);
            Assert.That(model.IsCancelBookingVisible, Is.False);
            Assert.That(model.CancelBookingCommand.CanExecute(null), Is.False);
            Assert.That(model.IsProcessingReturnVisible, Is.False);
            Assert.That(model.IsInvalidReturnVisible, Is.False);
            Assert.That(model.IsCancelling, Is.False);
            Assert.That(model.OpenBookingsCommand.CanExecute(null), Is.True);
        });
    }

    [TestCase(BookingStatus.PendingPayment, PaymentStatus.Pending, true)]
    [TestCase(BookingStatus.Deposited, PaymentStatus.Succeeded, false)]
    [TestCase(BookingStatus.Cancelled, PaymentStatus.Failed, false)]
    [TestCase(BookingStatus.Expired, PaymentStatus.Expired, false)]
    public async Task PayNowButton_OnlyVisibleAndEnabledWhenPendingPayment(
        BookingStatus status,
        PaymentStatus paymentStatus,
        bool expectedVisible)
    {
        var client = new FakeBookingPaymentsApiClient { Result = CreateBooking(status, paymentStatus) };
        var viewModel = CreateViewModel(client);

        ApplyBookingId(viewModel, BookingId);
        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.IsPayNowVisible, Is.EqualTo(expectedVisible));
            Assert.That(viewModel.IsPayNowEnabled, Is.EqualTo(expectedVisible));
            Assert.That(viewModel.PayNowCommand.CanExecute(null), Is.EqualTo(expectedVisible));
        });
    }

    [Test]
    public async Task PayNowCommand_WhenPendingPayment_ResumesCheckoutStoresSessionAndOpensSePay()
    {
        var checkout = CreateCheckout();
        var client = new FakeBookingPaymentsApiClient
        {
            Result = CreateBooking(BookingStatus.PendingPayment, PaymentStatus.Pending),
            ResumeResult = checkout
        };
        var store = new SePayCheckoutStore();
        var navigation = new FakeNavigationService();
        var viewModel = CreateViewModel(client, navigation: navigation, sePayCheckoutStore: store);

        ApplyBookingId(viewModel, BookingId);
        await AwaitAutoStartedLoadAsync(viewModel);
        await viewModel.PayNowCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(client.ResumedBookingIds, Is.EqualTo(new[] { BookingId }));
            Assert.That(store.TryGet(checkout.BookingId, out var session), Is.True);
            Assert.That(session!.CheckoutUrl.ToString(), Is.EqualTo(checkout.PaymentUrl));
            Assert.That(session.CheckoutFields, Is.EqualTo(checkout.CheckoutFields));
            Assert.That(navigation.SePayPaymentBookingIds, Is.EqualTo(new[] { checkout.BookingId }));
            Assert.That(viewModel.IsResumingPayment, Is.False);
            Assert.That(viewModel.IsPayNowErrorVisible, Is.False);
            Assert.That(viewModel.PayNowErrorMessage, Is.Empty);
        });
    }

    [Test]
    public async Task PayNowCommand_WhenInFlight_DisablesActionsAndGuardsDuplicateExecution()
    {
        var completion = new TaskCompletionSource<DepositCheckoutDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var client = new FakeBookingPaymentsApiClient
        {
            Result = CreateBooking(BookingStatus.PendingPayment, PaymentStatus.Pending),
            Resume = (_, _) => completion.Task
        };
        var store = new SePayCheckoutStore();
        var navigation = new FakeNavigationService();
        var viewModel = CreateViewModel(client, navigation: navigation, sePayCheckoutStore: store);

        ApplyBookingId(viewModel, BookingId);
        await AwaitAutoStartedLoadAsync(viewModel);

        var first = viewModel.PayNowCommand.ExecuteAsync(null);
        try
        {
            await viewModel.PayNowCommand.ExecuteAsync(null);
            Assert.Multiple(() =>
            {
                Assert.That(client.ResumedBookingIds, Has.Count.EqualTo(1));
                Assert.That(viewModel.IsResumingPayment, Is.True);
                Assert.That(viewModel.IsPayNowEnabled, Is.False);
                Assert.That(viewModel.IsRefreshEnabled, Is.False);
                Assert.That(viewModel.IsNavigationEnabled, Is.False);
                Assert.That(viewModel.PayNowCommand.CanExecute(null), Is.False);
            });
        }
        finally
        {
            completion.TrySetResult(CreateCheckout());
            await first;
        }

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.IsResumingPayment, Is.False);
            Assert.That(viewModel.IsPayNowEnabled, Is.True);
            Assert.That(navigation.SePayPaymentBookingIds, Is.EqualTo(new[] { BookingId }));
        });
    }

    [TestCase("", true)]
    [TestCase("http://pay-sandbox.sepay.vn/v1/checkout/init", true)]
    [TestCase("https://pay-sandbox.sepay.vn/v1/checkout/init", false)]
    public async Task PayNowCommand_WhenCheckoutPayloadInvalid_ShowsErrorAndDoesNotStoreOrNavigate(
        string paymentUrl,
        bool includeFields)
    {
        var client = new FakeBookingPaymentsApiClient
        {
            Result = CreateBooking(BookingStatus.PendingPayment, PaymentStatus.Pending),
            ResumeResult = CreateCheckout() with
            {
                PaymentUrl = paymentUrl,
                CheckoutFields = includeFields
                    ? new Dictionary<string, string> { ["merchant"] = "SP-TEST" }
                    : new Dictionary<string, string>()
            }
        };
        var store = new SePayCheckoutStore();
        var navigation = new FakeNavigationService();
        var viewModel = CreateViewModel(client, navigation: navigation, sePayCheckoutStore: store);

        ApplyBookingId(viewModel, BookingId);
        await AwaitAutoStartedLoadAsync(viewModel);
        await viewModel.PayNowCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(store.TryGet(BookingId, out _), Is.False);
            Assert.That(navigation.SePayPaymentBookingIds, Is.Empty);
            Assert.That(viewModel.IsPayNowErrorVisible, Is.True);
            Assert.That(viewModel.PayNowErrorMessage, Does.Contain("cổng thanh toán").IgnoreCase);
            Assert.That(viewModel.PayNowErrorMessage, Does.Not.Contain("SePay"));
            Assert.That(viewModel.IsResumingPayment, Is.False);
        });
    }

    [Test]
    public async Task PayNowCommand_WhenNavigationThrows_RemovesStoredSessionAndShowsError()
    {
        var navException = new InvalidOperationException("Navigation failed.");
        var client = new FakeBookingPaymentsApiClient
        {
            Result = CreateBooking(BookingStatus.PendingPayment, PaymentStatus.Pending),
            ResumeResult = CreateCheckout()
        };
        var store = new SePayCheckoutStore();
        var navigation = new FakeNavigationService { SePayNavigationException = navException };
        var errorHandler = new FakeErrorHandler();
        var viewModel = CreateViewModel(client, errorHandler, navigation, sePayCheckoutStore: store);

        ApplyBookingId(viewModel, BookingId);
        await AwaitAutoStartedLoadAsync(viewModel);
        await viewModel.PayNowCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(store.TryGet(BookingId, out _), Is.False);
            Assert.That(errorHandler.HandledExceptions, Is.EqualTo(new[] { navException }));
            Assert.That(viewModel.IsPayNowErrorVisible, Is.True);
            Assert.That(viewModel.PayNowErrorMessage, Does.Contain("cổng thanh toán").IgnoreCase);
            Assert.That(viewModel.PayNowErrorMessage, Does.Not.Contain("SePay"));
            Assert.That(viewModel.IsResumingPayment, Is.False);
        });
    }

    [Test]
    public async Task PayNowCommand_WhenUnauthorized_NavigatesToLoginWithoutError()
    {
        var client = new FakeBookingPaymentsApiClient
        {
            Result = CreateBooking(BookingStatus.PendingPayment, PaymentStatus.Pending),
            ResumeException = new ApiException(HttpStatusCode.Unauthorized, "Unauthorized.", "unauthorized")
        };
        var navigation = new FakeNavigationService();
        var viewModel = CreateViewModel(client, navigation: navigation);

        ApplyBookingId(viewModel, BookingId);
        await AwaitAutoStartedLoadAsync(viewModel);
        await viewModel.PayNowCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(navigation.SignInCount, Is.EqualTo(1));
            Assert.That(navigation.SePayPaymentBookingIds, Is.Empty);
            Assert.That(viewModel.IsPayNowErrorVisible, Is.False);
            Assert.That(viewModel.IsResumingPayment, Is.False);
        });
    }

    [TestCase("booking_expired", "hết hạn")]
    [TestCase("booking_not_payable", "chờ thanh toán")]
    [TestCase("payment_provider_unavailable", "Cổng thanh toán")]
    [TestCase("payment_rate_limited", "quá nhanh")]
    public async Task PayNowCommand_WhenServerRejects_ShowsMappedError(
        string code,
        string expectedFragment)
    {
        var client = new FakeBookingPaymentsApiClient
        {
            Result = CreateBooking(BookingStatus.PendingPayment, PaymentStatus.Pending),
            ResumeException = new ApiException(HttpStatusCode.Conflict, "Rejected.", code)
        };
        var navigation = new FakeNavigationService();
        var errorHandler = new FakeErrorHandler();
        var viewModel = CreateViewModel(client, errorHandler, navigation);

        ApplyBookingId(viewModel, BookingId);
        await AwaitAutoStartedLoadAsync(viewModel);
        await viewModel.PayNowCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.IsPayNowErrorVisible, Is.True);
            Assert.That(viewModel.PayNowErrorMessage, Does.Contain(expectedFragment));
            Assert.That(navigation.SePayPaymentBookingIds, Is.Empty);
            Assert.That(errorHandler.HandledExceptions, Is.Empty);
            Assert.That(viewModel.IsResumingPayment, Is.False);
        });
    }

    [Test]
    public async Task PayNowCommand_WhenReloading_ClearsPayNowErrorMessage()
    {
        var client = new FakeBookingPaymentsApiClient
        {
            Result = CreateBooking(BookingStatus.PendingPayment, PaymentStatus.Pending),
            ResumeException = new ApiException(HttpStatusCode.Conflict, "Expired.", "booking_expired")
        };
        var viewModel = CreateViewModel(client);

        ApplyBookingId(viewModel, BookingId);
        await AwaitAutoStartedLoadAsync(viewModel);
        await viewModel.PayNowCommand.ExecuteAsync(null);
        Assert.That(viewModel.IsPayNowErrorVisible, Is.True);

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.IsPayNowErrorVisible, Is.False);
            Assert.That(viewModel.PayNowErrorMessage, Is.Empty);
        });
    }

    [Test]
    public async Task CancelBookingCommand_WhenPendingPaymentAccepted_CallsCancelBookingAndShowsCancelledStatus()
    {
        var cancelledBooking = CreateBooking(BookingStatus.Cancelled, PaymentStatus.Failed);
        var client = new FakeBookingPaymentsApiClient
        {
            Result = CreateBooking(BookingStatus.PendingPayment, PaymentStatus.Pending),
            CancelPendingResult = cancelledBooking
        };
        var prompt = new FakeAlertPrompt { Accepted = true };
        var viewModel = CreateViewModel(client, alertPrompt: prompt);

        ApplyBookingId(viewModel, BookingId);
        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.IsCancelBookingVisible, Is.True);
            Assert.That(viewModel.CancelBookingCommand.CanExecute(null), Is.True);
        });

        await viewModel.CancelBookingCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(prompt.ConfirmationCount, Is.EqualTo(1));
            Assert.That(prompt.Message, Does.Contain("chờ thanh toán"));
            Assert.That(client.CancelledPendingBookingIds, Is.EqualTo(new[] { BookingId }));
            Assert.That(client.CancelledBookingIds, Is.Empty);
            Assert.That(viewModel.IsPendingPayment, Is.False);
            Assert.That(viewModel.IsPayNowVisible, Is.False);
            Assert.That(viewModel.IsCancelBookingVisible, Is.False);
            Assert.That(viewModel.IsCancelErrorVisible, Is.False);
            Assert.That(viewModel.IsCancelSuccessVisible, Is.True);
            Assert.That(viewModel.CancelSuccessMessage, Is.EqualTo("Đã hủy đặt cọc thành công."));
            Assert.That(viewModel.OpenBookingsCommand.CanExecute(null), Is.True);
            Assert.That(viewModel.StatusDisplayText, Is.EqualTo("Đã hủy"));
        });
    }

    [Test]
    public async Task CancelBookingCommand_WhenNonDemoDepositedAccepted_CallsCancelBookingShowsSuccessBannerAndEnablesOpenBookings()
    {
        var cancelledBooking = CreateBooking(BookingStatus.Cancelled, PaymentStatus.Succeeded);
        var client = new FakeBookingPaymentsApiClient
        {
            Result = CreateBooking(BookingStatus.Deposited, PaymentStatus.Succeeded),
            CancelPendingResult = cancelledBooking
        };
        var prompt = new FakeAlertPrompt { Accepted = true };
        var navigation = new FakeNavigationService();
        var viewModel = CreateViewModel(client, navigation: navigation, alertPrompt: prompt);

        ApplyBookingId(viewModel, BookingId);
        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.IsDeposited, Is.True);
            Assert.That(viewModel.IsCancelBookingVisible, Is.True);
            Assert.That(viewModel.CancelBookingCommand.CanExecute(null), Is.True);
        });

        await viewModel.CancelBookingCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(prompt.ConfirmationCount, Is.EqualTo(1));
            Assert.That(prompt.Message, Does.Contain("KHÔNG tự động hoàn lại tiền cọc"));
            Assert.That(client.CancelledPendingBookingIds, Is.EqualTo(new[] { BookingId }));
            Assert.That(client.CancelledBookingIds, Is.Empty);
            Assert.That(viewModel.IsDeposited, Is.False);
            Assert.That(viewModel.IsCancelBookingVisible, Is.False);
            Assert.That(viewModel.IsCancelErrorVisible, Is.False);
            Assert.That(viewModel.IsCancelSuccessVisible, Is.True);
            Assert.That(viewModel.CancelSuccessMessage, Is.EqualTo("Đã hủy đặt cọc thành công."));
            Assert.That(viewModel.OpenBookingsCommand.CanExecute(null), Is.True);
            Assert.That(viewModel.StatusDisplayText, Is.EqualTo("Đã hủy"));
        });

        await viewModel.OpenBookingsCommand.ExecuteAsync(null);
        Assert.That(navigation.BookingsCount, Is.EqualTo(1));

        // Reloading clears the transient cancel-success banner.
        client.Result = cancelledBooking;
        await viewModel.LoadCommand.ExecuteAsync(null);
        Assert.Multiple(() =>
        {
            Assert.That(viewModel.IsCancelSuccessVisible, Is.False);
            Assert.That(viewModel.CancelSuccessMessage, Is.Empty);
            Assert.That(viewModel.OpenBookingsCommand.CanExecute(null), Is.False);
        });
    }

    [Test]
    public async Task CancelBookingCommand_WhenNonDemoDepositedDeclined_DoesNotCallApi()
    {
        var client = new FakeBookingPaymentsApiClient
        {
            Result = CreateBooking(BookingStatus.Deposited, PaymentStatus.Succeeded)
        };
        var prompt = new FakeAlertPrompt { Accepted = false };
        var viewModel = CreateViewModel(client, alertPrompt: prompt);

        ApplyBookingId(viewModel, BookingId);
        await AwaitAutoStartedLoadAsync(viewModel);
        await viewModel.CancelBookingCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(prompt.ConfirmationCount, Is.EqualTo(1));
            Assert.That(client.CancelledPendingBookingIds, Is.Empty);
            Assert.That(client.CancelledBookingIds, Is.Empty);
            Assert.That(viewModel.IsDeposited, Is.True);
            Assert.That(viewModel.IsCancelSuccessVisible, Is.False);
        });
    }

    [Test]
    public async Task CancelBookingCommand_WhenPendingPaymentDeclined_DoesNotCallApi()
    {
        var client = new FakeBookingPaymentsApiClient
        {
            Result = CreateBooking(BookingStatus.PendingPayment, PaymentStatus.Pending)
        };
        var prompt = new FakeAlertPrompt { Accepted = false };
        var viewModel = CreateViewModel(client, alertPrompt: prompt);

        ApplyBookingId(viewModel, BookingId);
        await AwaitAutoStartedLoadAsync(viewModel);
        await viewModel.CancelBookingCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(prompt.ConfirmationCount, Is.EqualTo(1));
            Assert.That(client.CancelledPendingBookingIds, Is.Empty);
            Assert.That(viewModel.IsPendingPayment, Is.True);
            Assert.That(viewModel.IsCancelBookingVisible, Is.True);
            Assert.That(viewModel.IsCancelErrorVisible, Is.False);
        });
    }

    [Test]
    public async Task CancelBookingCommand_WhenPendingPaymentResponseNotCancelled_ShowsError()
    {
        var client = new FakeBookingPaymentsApiClient
        {
            Result = CreateBooking(BookingStatus.PendingPayment, PaymentStatus.Pending),
            CancelPendingResult = CreateBooking(BookingStatus.PendingPayment, PaymentStatus.Pending)
        };
        var prompt = new FakeAlertPrompt { Accepted = true };
        var viewModel = CreateViewModel(client, alertPrompt: prompt);

        ApplyBookingId(viewModel, BookingId);
        await AwaitAutoStartedLoadAsync(viewModel);
        await viewModel.CancelBookingCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(client.CancelledPendingBookingIds, Is.EqualTo(new[] { BookingId }));
            Assert.That(viewModel.IsCancelErrorVisible, Is.True);
            Assert.That(viewModel.CancelErrorMessage, Does.Contain("hủy đặt cọc"));
        });
    }

    [Test]
    public async Task CancelBookingCommand_WhenPendingPaymentRejectedByServer_ShowsCancelError()
    {
        var client = new FakeBookingPaymentsApiClient
        {
            Result = CreateBooking(BookingStatus.PendingPayment, PaymentStatus.Pending),
            CancelPending = (_, _) => Task.FromException<BookingDetailDto>(
                new ApiException(HttpStatusCode.Conflict, "Cannot cancel.", "booking_cancellation_not_allowed"))
        };
        var prompt = new FakeAlertPrompt { Accepted = true };
        var viewModel = CreateViewModel(client, alertPrompt: prompt);

        ApplyBookingId(viewModel, BookingId);
        await AwaitAutoStartedLoadAsync(viewModel);
        await viewModel.CancelBookingCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(client.CancelledPendingBookingIds, Is.EqualTo(new[] { BookingId }));
            Assert.That(viewModel.IsCancelErrorVisible, Is.True);
            Assert.That(viewModel.IsCancelling, Is.False);
        });
    }

    private static BookingDetailViewModel CreateViewModel(
        FakeBookingPaymentsApiClient client,
        FakeErrorHandler? errorHandler = null,
        FakeNavigationService? navigation = null,
        FakeAlertPrompt? alertPrompt = null,
        ISePayCheckoutStore? sePayCheckoutStore = null)
        => new(
            client,
            sePayCheckoutStore ?? new SePayCheckoutStore(),
            navigation ?? new FakeNavigationService(),
            errorHandler ?? new FakeErrorHandler(),
            alertPrompt ?? new FakeAlertPrompt());

    private static DepositCheckoutDto CreateCheckout()
        => new(
            BookingId,
            Guid.NewGuid(),
            "RTR0123456789ABCDEF",
            5_000_000,
            "VND",
            "https://pay-sandbox.sepay.vn/v1/checkout/init",
            DateTime.UtcNow.AddMinutes(15),
            ListingId,
            "Sunny room",
            "12 Nguyen Trai",
            new Dictionary<string, string>
            {
                ["merchant"] = "SP-TEST-123",
                ["order_amount"] = "5000000",
                ["signature"] = "abc123=="
            });

    private static void ApplyBookingId(
        BookingDetailViewModel viewModel,
        Guid bookingId,
        string? result = null)
    {
        var query = new Dictionary<string, object>
        {
            [BookingDetailViewModel.BookingIdQueryKey] = bookingId.ToString()
        };

        if (result is not null)
        {
            query[BookingDetailViewModel.PaymentResultQueryKey] = result;
        }

        viewModel.ApplyQueryAttributes(query);
    }

    private static Task AwaitAutoStartedLoadAsync(BookingDetailViewModel viewModel)
    {
        var executionTask = viewModel.LoadCommand.ExecutionTask;
        Assert.That(executionTask, Is.Not.Null, "Applying a valid booking id should start the load automatically.");
        return executionTask!;
    }

    private static BookingDetailDto CreateBooking(
        BookingStatus status,
        PaymentStatus? paymentStatus)
    {
        var createdAt = new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);
        return new BookingDetailDto(
            BookingId,
            ListingId,
            "Sunny room",
            "12 Nguyen Trai",
            5_000_000,
            "VND",
            status,
            paymentStatus,
            "0123456789abcdef0123",
            createdAt,
            createdAt.AddMinutes(15),
            null);
    }

    private sealed class FakeBookingPaymentsApiClient : IBookingPaymentsApiClient
    {
        public List<Guid> RequestedBookingIds { get; } = new();

        public BookingDetailDto? Result { get; set; }

        public Exception? Exception { get; set; }

        public Func<Guid, CancellationToken, Task<BookingDetailDto?>>? Fetch { get; set; }
        public Func<Guid, CancellationToken, Task<BookingDetailDto>>? Cancel { get; set; }
        public Func<Guid, CancellationToken, Task<BookingDetailDto>>? CancelPending { get; set; }
        public Func<Guid, CancellationToken, Task<DepositCheckoutDto>>? Resume { get; set; }
        public DepositCheckoutDto? ResumeResult { get; set; }
        public Exception? ResumeException { get; set; }
        public List<Guid> ResumedBookingIds { get; } = [];
        public List<Guid> CancelledBookingIds { get; } = [];
        public List<Guid> CancelledPendingBookingIds { get; } = [];
        public CancellationToken LastLoadToken { get; private set; }
        public CancellationToken LastCancelToken { get; private set; }
        public BookingDetailDto CancelResult { get; set; } = RefundedBooking();
        public BookingDetailDto CancelPendingResult { get; set; } = CreateBooking(BookingStatus.Cancelled, PaymentStatus.Failed);

        public Task<BookingDetailDto> CancelBookingAsync(Guid bookingId, CancellationToken cancellationToken = default)
        {
            CancelledPendingBookingIds.Add(bookingId);
            LastCancelToken = cancellationToken;
            return CancelPending?.Invoke(bookingId, cancellationToken) ?? Task.FromResult(CancelPendingResult);
        }

        public Task<DepositCheckoutDto> ResumeBookingCheckoutAsync(Guid bookingId, CancellationToken cancellationToken = default)
        {
            ResumedBookingIds.Add(bookingId);
            if (Resume is not null)
                return Resume(bookingId, cancellationToken);

            if (ResumeException is { } exception)
                return Task.FromException<DepositCheckoutDto>(exception);

            return Task.FromResult(
                ResumeResult ?? throw new InvalidOperationException("The test did not configure a resume checkout result."));
        }

        public Task<BookingDetailDto> CancelDemoBookingAsync(Guid bookingId, CancellationToken cancellationToken = default)
        {
            CancelledBookingIds.Add(bookingId);
            LastCancelToken = cancellationToken;
            return Cancel?.Invoke(bookingId, cancellationToken) ?? Task.FromResult(CancelResult);
        }

        public Task<DepositCheckoutDto> CreateBookingAsync(
            Guid listingId,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException("The booking detail screen does not create bookings.");

        public Task<DepositCheckoutDto> CreateDemoBookingAsync(
            Guid listingId,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException("The booking detail screen does not create demo bookings.");

        public Task<IReadOnlyList<BookingDetailDto>> GetBookingsAsync(CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<BookingDetailDto?> GetBookingAsync(
            Guid bookingId,
            CancellationToken cancellationToken = default)
        {
            RequestedBookingIds.Add(bookingId);
            LastLoadToken = cancellationToken;
            if (Fetch is not null)
                return Fetch(bookingId, cancellationToken);

            return Exception is { } exception
                ? Task.FromException<BookingDetailDto?>(exception)
                : Task.FromResult(Result);
        }
    }

    private sealed class FakeNavigationService : INavigationService
    {
        public int GoBackCount { get; private set; }
        public int BookingsCount { get; private set; }
        public int SignInCount { get; private set; }
        public List<Guid> SePayPaymentBookingIds { get; } = [];
        public Exception? SePayNavigationException { get; set; }
        public Task BookingsTask { get; set; } = Task.CompletedTask;

        public Task GoToSePayPaymentAsync(Guid bookingId)
        {
            if (SePayNavigationException is { } exception)
                return Task.FromException(exception);

            SePayPaymentBookingIds.Add(bookingId);
            return Task.CompletedTask;
        }

        public Task GoToMyBookingsAsync()
        {
            BookingsCount++;
            return BookingsTask;
        }

        public Task GoToRoomDetailAsync(Guid listingId) => Task.CompletedTask;

        public Task GoToLoginAsync()
        {
            SignInCount++;
            return Task.CompletedTask;
        }

        public Task GoToRegisterAsync() => Task.CompletedTask;

        public Task GoToRoleRootAsync(AppUserRole? role) => Task.CompletedTask;

        public Task GoToListingEditorAsync(Guid? listingId = null) => Task.CompletedTask;

        public Task GoToDirectionsAsync(
            double destinationLat,
            double destinationLng,
            double? originLat,
            double? originLng)
            => Task.CompletedTask;

        public Task GoToComparisonAsync() => Task.CompletedTask;

        public Task GoBackAsync()
        {
            GoBackCount++;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeAlertPrompt : IAlertPrompt
    {
        public int ConfirmationCount { get; private set; }
        public string? Message { get; private set; }
        public bool Accepted { get; set; } = true;
        public Task<bool>? ConfirmationTask { get; set; }
        public CancellationToken LastToken { get; private set; }

        public Task<bool> ConfirmAsync(string title, string message, string acceptText, string cancelText,
            CancellationToken cancellationToken = default)
        {
            ConfirmationCount++;
            Message = message;
            LastToken = cancellationToken;
            return ConfirmationTask ?? Task.FromResult(Accepted);
        }

        public Task ShowAsync(string title, string message, string dismissText = "OK",
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class FakeErrorHandler : IErrorHandler
    {
        public List<Exception> HandledExceptions { get; } = new();

        public void HandleError(Exception ex) => HandledExceptions.Add(ex);
    }
}
