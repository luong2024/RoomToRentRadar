using RoomToRentRadar.Models;
using RoomToRentRadar.Services.Api;
using RoomToRentRadar.Services.ErrorHandling;
using RoomToRentRadar.Services.Navigation;
using RoomToRentRadar.Services.Payments;
using RoomToRentRadar.Shared.Payments;
using RoomToRentRadar.ViewModels;

namespace RoomToRentRadarUnitTests;

[TestFixture]
public class SePayPaymentViewModelTests
{
    private static readonly Guid BookingId = Guid.Parse("9c1f6a3e-2b4d-4e8f-8a1c-5d7e9b0f2a46");
    private static readonly Guid ListingId = Guid.Parse("3a7d9c22-1f5e-4b8a-9c6d-2e0f4a8b1357");
    private static readonly Uri CheckoutUrl = new("https://pay-sandbox.sepay.vn/v1/checkout/init");

    [Test]
    public void ApplyQueryAttributes_WhenSessionExists_BuildsAutoSubmitHtmlAndStartsLoading()
    {
        var store = new SePayCheckoutStore();
        store.Set(BookingId, CreateSession());
        var viewModel = CreateViewModel(store);

        try
        {
            ApplyBookingId(viewModel, BookingId);

            Assert.Multiple(() =>
            {
                Assert.That(viewModel.BookingId, Is.EqualTo(BookingId));
                Assert.That(viewModel.HasCheckoutHtml, Is.True);
                Assert.That(viewModel.CheckoutHtml, Does.Contain("method=\"POST\""));
                Assert.That(viewModel.CheckoutHtml, Does.Contain($"action=\"{CheckoutUrl.AbsoluteUri}\""));
                Assert.That(viewModel.CheckoutHtml, Does.Contain("name=\"merchant\" value=\"SP-TEST-123\""));
                Assert.That(viewModel.CheckoutHtml, Does.Contain("name=\"signature\" value=\"abc123==\""));
                Assert.That(viewModel.IsLoading, Is.True);
                Assert.That(viewModel.HasError, Is.False);
                Assert.That(viewModel.ErrorMessage, Is.Empty);
            });
        }
        finally
        {
            viewModel.Cleanup();
        }
    }

    [Test]
    public void ApplyQueryAttributes_WhenBookingIdMissingOrInvalid_ShowsError()
    {
        var viewModel = CreateViewModel();

        viewModel.ApplyQueryAttributes(new Dictionary<string, object>
        {
            [SePayPaymentViewModel.BookingIdQueryKey] = "not-a-guid"
        });

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.BookingId, Is.Null);
            Assert.That(viewModel.HasCheckoutHtml, Is.False);
            Assert.That(viewModel.IsLoading, Is.False);
            Assert.That(viewModel.HasError, Is.True);
            Assert.That(viewModel.ErrorMessage, Does.Contain("Không xác định"));
        });
    }

    [Test]
    public void ApplyQueryAttributes_WhenSessionMissingFromStore_ShowsExpiredError()
    {
        var store = new SePayCheckoutStore();
        var viewModel = CreateViewModel(store);

        ApplyBookingId(viewModel, BookingId);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.BookingId, Is.EqualTo(BookingId));
            Assert.That(viewModel.HasCheckoutHtml, Is.False);
            Assert.That(viewModel.IsLoading, Is.False);
            Assert.That(viewModel.HasError, Is.True);
            Assert.That(viewModel.ErrorMessage, Does.Contain("hết hạn"));
        });
    }

    [Test]
    public void ApplyQueryAttributes_WhenSessionInvalid_RemovesSessionAndShowsError()
    {
        var store = new SePayCheckoutStore();
        store.Set(BookingId, new SePayCheckoutSession(
            new Uri("http://insecure.sepay.vn/checkout"),
            new Dictionary<string, string> { ["merchant"] = "SP-TEST" }));
        var viewModel = CreateViewModel(store);

        ApplyBookingId(viewModel, BookingId);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.HasCheckoutHtml, Is.False);
            Assert.That(viewModel.IsLoading, Is.False);
            Assert.That(viewModel.HasError, Is.True);
            Assert.That(viewModel.ErrorMessage, Does.Contain("không hợp lệ"));
            Assert.That(store.TryGet(BookingId, out _), Is.False);
        });
    }

    [Test]
    public void OnWebNavigated_WhenSucceeded_StopsLoadingWithoutError()
    {
        var store = new SePayCheckoutStore();
        store.Set(BookingId, CreateSession());
        var viewModel = CreateViewModel(store);

        try
        {
            ApplyBookingId(viewModel, BookingId);

            viewModel.OnWebNavigated(succeeded: true);

            Assert.Multiple(() =>
            {
                Assert.That(viewModel.IsLoading, Is.False);
                Assert.That(viewModel.HasError, Is.False);
            });
        }
        finally
        {
            viewModel.Cleanup();
        }
    }

    [Test]
    public void OnWebNavigated_WhenFailed_StopsLoadingAndShowsError()
    {
        var store = new SePayCheckoutStore();
        store.Set(BookingId, CreateSession());
        var viewModel = CreateViewModel(store);

        try
        {
            ApplyBookingId(viewModel, BookingId);

            viewModel.OnWebNavigated(succeeded: false);

            Assert.Multiple(() =>
            {
                Assert.That(viewModel.IsLoading, Is.False);
                Assert.That(viewModel.HasError, Is.True);
                Assert.That(viewModel.ErrorMessage, Does.Contain("trang thanh toán"));
                Assert.That(viewModel.ErrorMessage, Does.Not.Contain("SePay"));
            });
        }
        finally
        {
            viewModel.Cleanup();
        }
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("https://pay-sandbox.sepay.vn/v1/checkout/init")]
    [TestCase("roomtoradar://other/return?booking_id=9c1f6a3e-2b4d-4e8f-8a1c-5d7e9b0f2a46")]
    public void TryHandleNavigatingUrl_WhenNotReturnLink_ReturnsFalse(string? rawUrl)
    {
        var viewModel = CreateViewModel();

        Assert.That(viewModel.TryHandleNavigatingUrl(rawUrl), Is.False);
    }

    [TestCase("processing")]
    [TestCase("cancelled")]
    [TestCase("invalid")]
    public async Task HandleReturnUriAsync_WhenReturnLink_CleansStoreAndDelegatesToReturnHandler(
        string resultHint)
    {
        var store = new SePayCheckoutStore();
        store.Set(BookingId, CreateSession());
        var navigation = new FakeNavigationService();
        var viewModel = CreateViewModel(store, navigation: navigation);
        viewModel.PollInterval = TimeSpan.FromMinutes(5);
        ApplyBookingId(viewModel, BookingId);

        var returnUri = new Uri($"roomtoradar://payment/return?booking_id={BookingId}&result={resultHint}");
        var handled = await viewModel.HandleReturnUriAsync(returnUri);

        Assert.Multiple(() =>
        {
            Assert.That(handled, Is.True);
            Assert.That(store.TryGet(BookingId, out _), Is.False);
            Assert.That(navigation.GoBackCount, Is.Zero);
            Assert.That(navigation.ReplacingPaymentFlowCalls, Has.Count.EqualTo(1));
            Assert.That(navigation.ReplacingPaymentFlowCalls[0].BookingId, Is.EqualTo(BookingId));
            Assert.That(navigation.ReplacingPaymentFlowCalls[0].PaymentResult, Is.EqualTo(resultHint));
        });
    }

    [Test]
    public async Task HandleReturnUriAsync_WhenInvokedTwice_NavigatesOnlyOnce()
    {
        var store = new SePayCheckoutStore();
        store.Set(BookingId, CreateSession());
        var navigation = new FakeNavigationService();
        var viewModel = CreateViewModel(store, navigation: navigation);
        viewModel.PollInterval = TimeSpan.FromMinutes(5);
        ApplyBookingId(viewModel, BookingId);

        var returnUri = new Uri($"roomtoradar://payment/return?booking_id={BookingId}&result=processing");
        var first = await viewModel.HandleReturnUriAsync(returnUri);
        var second = await viewModel.HandleReturnUriAsync(returnUri);

        Assert.Multiple(() =>
        {
            Assert.That(first, Is.True);
            Assert.That(second, Is.True);
            Assert.That(navigation.GoBackCount, Is.Zero);
            Assert.That(navigation.ReplacingPaymentFlowCalls, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task Polling_WhenNavigationThrows_ReportsErrorToErrorHandler()
    {
        var store = new SePayCheckoutStore();
        store.Set(BookingId, CreateSession());
        var errorReported = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
        var errorHandler = new FakeErrorHandler { OnError = ex => errorReported.TrySetResult(ex) };
        var navException = new InvalidOperationException("Navigation stack busy.");
        var navigation = new FakeNavigationService { ReplacingPaymentFlowException = navException };
        var paymentsClient = new FakeBookingPaymentsApiClient();
        paymentsClient.EnqueueResult(CreateBooking(BookingStatus.Deposited, PaymentStatus.Succeeded));

        var viewModel = CreateViewModel(store, paymentsClient, navigation, errorHandler);
        viewModel.PollInterval = TimeSpan.FromMilliseconds(10);

        ApplyBookingId(viewModel, BookingId);
        var reported = await errorReported.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Multiple(() =>
        {
            Assert.That(reported, Is.SameAs(navException));
            Assert.That(store.TryGet(BookingId, out _), Is.False);
        });
    }

    [TestCase(BookingStatus.Deposited, PaymentStatus.Succeeded)]
    [TestCase(BookingStatus.Cancelled, PaymentStatus.Failed)]
    [TestCase(BookingStatus.Expired, PaymentStatus.Expired)]
    public async Task Polling_WhenBookingReachesTerminalStatus_CleansStoreAndReplacesPaymentFlow(
        BookingStatus terminalStatus,
        PaymentStatus terminalPaymentStatus)
    {
        var store = new SePayCheckoutStore();
        store.Set(BookingId, CreateSession());
        var navigated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var navigation = new FakeNavigationService { OnGoToBookingDetail = () => navigated.TrySetResult() };
        var paymentsClient = new FakeBookingPaymentsApiClient();
        paymentsClient.EnqueueResult(CreateBooking(BookingStatus.PendingPayment, PaymentStatus.Pending));
        paymentsClient.EnqueueException(new HttpRequestException("Transient network hiccup."));
        paymentsClient.EnqueueResult(CreateBooking(terminalStatus, terminalPaymentStatus));

        var viewModel = CreateViewModel(store, paymentsClient, navigation);
        viewModel.PollInterval = TimeSpan.FromMilliseconds(10);

        ApplyBookingId(viewModel, BookingId);
        await navigated.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Multiple(() =>
        {
            Assert.That(paymentsClient.CallCount, Is.EqualTo(3));
            Assert.That(store.TryGet(BookingId, out _), Is.False);
            Assert.That(navigation.GoBackCount, Is.Zero);
            Assert.That(navigation.ReplacingPaymentFlowCalls, Has.Count.EqualTo(1));
            Assert.That(navigation.ReplacingPaymentFlowCalls[0].BookingId, Is.EqualTo(BookingId));
            Assert.That(navigation.ReplacingPaymentFlowCalls[0].PaymentResult, Is.Null);
        });
    }

    [Test]
    public void SePayCheckoutStore_WhenEntryExpires_TryGetReturnsFalse()
    {
        var time = new AdjustableTimeProvider(new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero));
        var store = new SePayCheckoutStore(time, ttl: TimeSpan.FromMinutes(10));
        store.Set(BookingId, CreateSession());

        Assert.That(store.TryGet(BookingId, out _), Is.True);

        time.Advance(TimeSpan.FromMinutes(10));

        Assert.That(store.TryGet(BookingId, out _), Is.False);
    }

    [Test]
    public void SePayCheckoutStore_WhenAtCapacity_EvictsOldestEntry()
    {
        var time = new AdjustableTimeProvider(new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero));
        var store = new SePayCheckoutStore(time, ttl: TimeSpan.FromMinutes(30), maxEntries: 2);
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var third = Guid.NewGuid();

        store.Set(first, CreateSession());
        time.Advance(TimeSpan.FromSeconds(1));
        store.Set(second, CreateSession());
        time.Advance(TimeSpan.FromSeconds(1));
        store.Set(third, CreateSession());

        Assert.Multiple(() =>
        {
            Assert.That(store.TryGet(first, out _), Is.False);
            Assert.That(store.TryGet(second, out _), Is.True);
            Assert.That(store.TryGet(third, out _), Is.True);
        });
    }

    [Test]
    public async Task CloseCommand_StopsPollingRemovesSessionAndNavigatesBack()
    {
        var store = new SePayCheckoutStore();
        store.Set(BookingId, CreateSession());
        var navigation = new FakeNavigationService();
        var paymentsClient = new FakeBookingPaymentsApiClient();
        var viewModel = CreateViewModel(store, paymentsClient, navigation);
        viewModel.PollInterval = TimeSpan.FromMilliseconds(20);
        ApplyBookingId(viewModel, BookingId);

        await viewModel.CloseCommand.ExecuteAsync(null);
        var callsAfterClose = paymentsClient.CallCount;
        await Task.Delay(60);

        Assert.Multiple(() =>
        {
            Assert.That(store.TryGet(BookingId, out _), Is.False);
            Assert.That(navigation.GoBackCount, Is.EqualTo(1));
            Assert.That(navigation.BookingDetailCalls, Is.Empty);
            Assert.That(paymentsClient.CallCount, Is.EqualTo(callsAfterClose));
        });
    }

    [Test]
    public void SePayCheckoutHtmlBuilder_BuildAutoSubmitPage_EncodesHtmlAttributesAndIncludesAutoSubmit()
    {
        var url = new Uri("https://pay-sandbox.sepay.vn/v1/checkout/init?a=1&b=2");
        var fields = new Dictionary<string, string>
        {
            ["merchant"] = "SP-TEST",
            ["order_description"] = "Room \"A\" <script>&'test'</script>"
        };

        var html = SePayCheckoutHtmlBuilder.BuildAutoSubmitPage(url, fields);

        Assert.Multiple(() =>
        {
            Assert.That(html, Does.Contain("action=\"https://pay-sandbox.sepay.vn/v1/checkout/init?a=1&amp;b=2\""));
            Assert.That(html, Does.Contain("name=\"merchant\" value=\"SP-TEST\""));
            Assert.That(html, Does.Contain(
                "name=\"order_description\" value=\"Room &quot;A&quot; &lt;script&gt;&amp;&#39;test&#39;&lt;/script&gt;\""));
            Assert.That(html, Does.Not.Contain("<script>&'test'</script>"));
            Assert.That(html, Does.Contain("document.getElementById('sepay-checkout-form').submit();"));
        });
    }

    [Test]
    public void SePayCheckoutHtmlBuilder_BuildAutoSubmitPage_ValidatesArguments()
    {
        var validFields = new Dictionary<string, string> { ["merchant"] = "SP-TEST" };

        Assert.Multiple(() =>
        {
            Assert.Throws<ArgumentNullException>(() =>
                SePayCheckoutHtmlBuilder.BuildAutoSubmitPage(null!, validFields));
            Assert.Throws<ArgumentNullException>(() =>
                SePayCheckoutHtmlBuilder.BuildAutoSubmitPage(CheckoutUrl, null!));
            Assert.Throws<ArgumentException>(() =>
                SePayCheckoutHtmlBuilder.BuildAutoSubmitPage(new Uri("http://pay-sandbox.sepay.vn/init"), validFields));
            Assert.Throws<ArgumentException>(() =>
                SePayCheckoutHtmlBuilder.BuildAutoSubmitPage(new Uri("/relative/path", UriKind.Relative), validFields));
            Assert.Throws<ArgumentException>(() =>
                SePayCheckoutHtmlBuilder.BuildAutoSubmitPage(CheckoutUrl, new Dictionary<string, string>()));
        });
    }

    private static SePayPaymentViewModel CreateViewModel(
        ISePayCheckoutStore? store = null,
        FakeBookingPaymentsApiClient? paymentsClient = null,
        FakeNavigationService? navigation = null,
        FakeErrorHandler? errorHandler = null)
    {
        var nav = navigation ?? new FakeNavigationService();
        return new SePayPaymentViewModel(
            store ?? new SePayCheckoutStore(),
            paymentsClient ?? new FakeBookingPaymentsApiClient(),
            nav,
            new PaymentReturnHandler(nav),
            errorHandler ?? new FakeErrorHandler());
    }

    private static void ApplyBookingId(SePayPaymentViewModel viewModel, Guid bookingId)
        => viewModel.ApplyQueryAttributes(new Dictionary<string, object>
        {
            [SePayPaymentViewModel.BookingIdQueryKey] = bookingId.ToString()
        });

    private static SePayCheckoutSession CreateSession()
        => new(
            CheckoutUrl,
            new Dictionary<string, string>
            {
                ["merchant"] = "SP-TEST-123",
                ["currency"] = "VND",
                ["order_amount"] = "5000000",
                ["operation"] = "PURCHASE",
                ["order_invoice_number"] = "RTR0123456789ABCDEF",
                ["signature"] = "abc123=="
            });

    private static BookingDetailDto CreateBooking(BookingStatus status, PaymentStatus paymentStatus)
        => new(
            BookingId,
            ListingId,
            "Sunny room",
            "12 Nguyen Trai",
            5_000_000,
            "VND",
            status,
            paymentStatus,
            "RTR0123456789ABCDEF",
            DateTime.UtcNow.AddMinutes(-1),
            DateTime.UtcNow.AddMinutes(14),
            status == BookingStatus.Deposited ? DateTime.UtcNow : null);

    private sealed class FakeBookingPaymentsApiClient : IBookingPaymentsApiClient
    {
        private readonly Queue<Func<BookingDetailDto?>> _responses = new();

        public int CallCount { get; private set; }

        public void EnqueueResult(BookingDetailDto? detail)
            => _responses.Enqueue(() => detail);

        public void EnqueueException(Exception exception)
            => _responses.Enqueue(() => throw exception);

        public Task<BookingDetailDto?> GetBookingAsync(Guid bookingId, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            CallCount++;

            if (_responses.Count == 0)
            {
                return Task.FromResult<BookingDetailDto?>(CreateBooking(BookingStatus.PendingPayment, PaymentStatus.Pending));
            }

            return Task.FromResult(_responses.Dequeue().Invoke());
        }

        public Task<DepositCheckoutDto> CreateBookingAsync(Guid listingId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<DepositCheckoutDto> CreateDemoBookingAsync(Guid listingId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<DepositCheckoutDto> ResumeBookingCheckoutAsync(Guid bookingId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<BookingDetailDto> CancelBookingAsync(Guid bookingId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<BookingDetailDto> CancelDemoBookingAsync(Guid bookingId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<BookingDetailDto>> GetBookingsAsync(CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }

    private sealed class FakeNavigationService : INavigationService
    {
        public int GoBackCount { get; private set; }

        public Exception? GoBackException { get; set; }

        public Exception? ReplacingPaymentFlowException { get; set; }

        public Action? OnGoToBookingDetail { get; set; }

        public List<(Guid BookingId, string? PaymentResult)> BookingDetailCalls { get; } = [];

        public List<(Guid BookingId, string? PaymentResult)> ReplacingPaymentFlowCalls { get; } = [];

        public Task GoBackAsync()
        {
            GoBackCount++;
            if (GoBackException is { } ex)
            {
                return Task.FromException(ex);
            }

            return Task.CompletedTask;
        }

        public Task GoToBookingDetailAsync(Guid bookingId, string? paymentResult = null)
        {
            BookingDetailCalls.Add((bookingId, paymentResult));
            OnGoToBookingDetail?.Invoke();
            return Task.CompletedTask;
        }

        public Task GoToBookingDetailReplacingPaymentFlowAsync(Guid bookingId, string? paymentResult = null)
        {
            if (ReplacingPaymentFlowException is { } ex)
            {
                return Task.FromException(ex);
            }

            ReplacingPaymentFlowCalls.Add((bookingId, paymentResult));
            OnGoToBookingDetail?.Invoke();
            return Task.CompletedTask;
        }

        public Task GoToRoomDetailAsync(Guid listingId) => Task.CompletedTask;

        public Task GoToLoginAsync() => Task.CompletedTask;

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
    }

    private sealed class FakeErrorHandler : IErrorHandler
    {
        public List<Exception> HandledExceptions { get; } = [];

        public Action<Exception>? OnError { get; set; }

        public void HandleError(Exception ex)
        {
            HandledExceptions.Add(ex);
            OnError?.Invoke(ex);
        }
    }

    private sealed class AdjustableTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        private DateTimeOffset _utcNow = utcNow;

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);
    }
}
