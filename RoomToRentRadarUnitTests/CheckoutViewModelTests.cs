using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using RoomToRentRadar.Models;
using RoomToRentRadar.Services.Api;
using RoomToRentRadar.Services.Auth;
using RoomToRentRadar.Services.ErrorHandling;
using RoomToRentRadar.Services.Navigation;
using RoomToRentRadar.Services.Payments;
using RoomToRentRadar.Services.Storage;
using RoomToRentRadar.Shared.Auth;
using RoomToRentRadar.Shared.Listings;
using RoomToRentRadar.Shared.Pagination;
using RoomToRentRadar.Shared.Payments;
using RoomToRentRadar.Shared.Serialization;
using RoomToRentRadar.ViewModels;

namespace RoomToRentRadarUnitTests;

[TestFixture]
public class CheckoutViewModelTests
{
    private static readonly Guid ListingId = Guid.Parse("3a7d9c22-1f5e-4b8a-9c6d-2e0f4a8b1357");

    [Test]
    public async Task LoadAsync_WhenListingFound_ShowsDepositAndEnablesPay()
    {
        var viewModel = CreateViewModel(
            new FakeListingsApiClient(FoundDetail(deposit: 5_000_000)),
            new FakeBookingPaymentsApiClient(),
            new FakeNavigationService());

        ApplyListingId(viewModel, ListingId);
        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(CheckoutState.Ready));
            Assert.That(viewModel.IsReadyVisible, Is.True);
            Assert.That(viewModel.IsLoadingVisible, Is.False);
            Assert.That(viewModel.ListingTitleText, Is.EqualTo("Sunny room"));
            Assert.That(viewModel.ListingAddressText, Is.EqualTo("12 Nguyen Trai"));
            Assert.That(viewModel.DepositDisplayText, Is.EqualTo("5.000.000 đ"));
            Assert.That(viewModel.IsPayEnabled, Is.True);
            Assert.That(viewModel.IsStatusVisible, Is.False);
        });
    }

    [Test]
    public async Task LoadAsync_WhenListingUnavailable_ShowsProblem()
    {
        var viewModel = CreateViewModel(
            new FakeListingsApiClient(new ListingDetailFetchResult(ListingDetailFetchOutcome.Unavailable, null)),
            new FakeBookingPaymentsApiClient(),
            new FakeNavigationService());

        ApplyListingId(viewModel, ListingId);
        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(CheckoutState.Problem));
            Assert.That(viewModel.IsProblemVisible, Is.True);
            Assert.That(viewModel.ProblemMessage, Does.Contain("không còn khả dụng"));
            Assert.That(viewModel.IsPayEnabled, Is.False);
        });
    }

    [Test]
    public async Task LoadAsync_WhenListingNotFound_ShowsProblem()
    {
        var viewModel = CreateViewModel(
            new FakeListingsApiClient(new ListingDetailFetchResult(ListingDetailFetchOutcome.NotFound, null)),
            new FakeBookingPaymentsApiClient(),
            new FakeNavigationService());

        ApplyListingId(viewModel, ListingId);
        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(CheckoutState.Problem));
            Assert.That(viewModel.ProblemMessage, Does.Contain("Không tìm thấy"));
        });
    }

    [Test]
    public async Task LoadAsync_WhenDepositIsZero_ShowsProblem()
    {
        var viewModel = CreateViewModel(
            new FakeListingsApiClient(FoundDetail(deposit: 0)),
            new FakeBookingPaymentsApiClient(),
            new FakeNavigationService());

        ApplyListingId(viewModel, ListingId);
        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(CheckoutState.Problem));
            Assert.That(viewModel.ProblemMessage, Does.Contain("không yêu cầu đặt cọc"));
        });
    }

    [Test]
    public async Task LoadAsync_WhenApiFails_ShowsErrorAndHandlesException()
    {
        var errorHandler = new FakeErrorHandler();
        var viewModel = CreateViewModel(
            new FakeListingsApiClient(new InvalidOperationException("boom")),
            new FakeBookingPaymentsApiClient(),
            new FakeNavigationService(),
            errorHandler);

        ApplyListingId(viewModel, ListingId);
        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(CheckoutState.Error));
            Assert.That(viewModel.IsErrorVisible, Is.True);
            Assert.That(errorHandler.HandledExceptions, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task ApplyQueryAttributes_WithoutValidId_ShowsProblem()
    {
        var viewModel = CreateViewModel(
            new FakeListingsApiClient(FoundDetail(deposit: 5_000_000)),
            new FakeBookingPaymentsApiClient(),
            new FakeNavigationService());

        viewModel.ApplyQueryAttributes(new Dictionary<string, object>());
        await Task.Yield();

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(CheckoutState.Problem));
            Assert.That(viewModel.ProblemMessage, Does.Contain("Không xác định"));
        });
    }

    [Test]
    public async Task PayAsync_WhenSignedIn_CreatesBookingStoresSessionAndOpensSePayPayment()
    {
        var checkout = CreateCheckout();
        var paymentsClient = new FakeBookingPaymentsApiClient { CheckoutResult = checkout };
        var store = new SePayCheckoutStore();
        var navigation = new FakeNavigationService();
        var viewModel = CreateViewModel(
            new FakeListingsApiClient(FoundDetail(deposit: 5_000_000)),
            paymentsClient,
            navigation,
            authService: CreateSignedInAuthService(),
            sePayCheckoutStore: store);

        ApplyListingId(viewModel, ListingId);
        await AwaitAutoStartedLoadAsync(viewModel);
        await viewModel.PayCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(paymentsClient.RequestedListingIds, Is.EqualTo(new[] { ListingId }));
            Assert.That(paymentsClient.RealListingIds, Is.EqualTo(new[] { ListingId }));
            Assert.That(paymentsClient.DemoListingIds, Is.Empty);
            Assert.That(store.TryGet(checkout.BookingId, out var session), Is.True);
            Assert.That(session!.CheckoutUrl.ToString(), Is.EqualTo(checkout.PaymentUrl));
            Assert.That(session.CheckoutFields, Is.EqualTo(checkout.CheckoutFields));
            Assert.That(navigation.RequestedPaymentBookingIds, Is.EqualTo(new[] { checkout.BookingId }));
            Assert.That(navigation.RequestedBookingIds, Is.Empty);
            Assert.That(navigation.GoToLoginCount, Is.Zero);
            Assert.That(viewModel.IsPaying, Is.False);
            Assert.That(viewModel.IsStatusVisible, Is.False);
        });
    }

    [TestCase("", true)]
    [TestCase("http://pay-sandbox.sepay.vn/v1/checkout/init", true)]
    [TestCase("https://pay-sandbox.sepay.vn/v1/checkout/init", false)]
    public async Task PayAsync_WhenSePayPayloadInvalid_ShowsStatusAndDoesNotStoreOrNavigate(
        string paymentUrl,
        bool includeFields)
    {
        var checkout = CreateCheckout() with
        {
            PaymentUrl = paymentUrl,
            CheckoutFields = includeFields
                ? new Dictionary<string, string> { ["merchant"] = "SP-TEST" }
                : new Dictionary<string, string>()
        };
        var paymentsClient = new FakeBookingPaymentsApiClient { CheckoutResult = checkout };
        var store = new SePayCheckoutStore();
        var navigation = new FakeNavigationService();
        var viewModel = CreateViewModel(
            new FakeListingsApiClient(FoundDetail(deposit: 5_000_000)),
            paymentsClient,
            navigation,
            authService: CreateSignedInAuthService(),
            sePayCheckoutStore: store);

        ApplyListingId(viewModel, ListingId);
        await AwaitAutoStartedLoadAsync(viewModel);
        await viewModel.PayCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(store.TryGet(checkout.BookingId, out _), Is.False);
            Assert.That(navigation.RequestedPaymentBookingIds, Is.Empty);
            Assert.That(viewModel.IsStatusVisible, Is.True);
            Assert.That(viewModel.StatusMessage, Does.Contain("Cổng thanh toán"));
            Assert.That(viewModel.StatusMessage, Does.Not.Contain("SePay"));
            Assert.That(viewModel.IsPaying, Is.False);
        });
    }

    [Test]
    public async Task PayAsync_WhenSePayNavigationThrows_RemovesStoredSessionAndHandlesError()
    {
        var checkout = CreateCheckout();
        var paymentsClient = new FakeBookingPaymentsApiClient { CheckoutResult = checkout };
        var store = new SePayCheckoutStore();
        var navigationException = new InvalidOperationException("Navigation failed.");
        var navigation = new FakeNavigationService { SePayNavigationException = navigationException };
        var errorHandler = new FakeErrorHandler();
        var viewModel = CreateViewModel(
            new FakeListingsApiClient(FoundDetail(deposit: 5_000_000)),
            paymentsClient,
            navigation,
            errorHandler,
            CreateSignedInAuthService(),
            store);

        ApplyListingId(viewModel, ListingId);
        await AwaitAutoStartedLoadAsync(viewModel);
        await viewModel.PayCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(store.TryGet(checkout.BookingId, out _), Is.False);
            Assert.That(errorHandler.HandledExceptions, Is.EqualTo(new[] { navigationException }));
            Assert.That(viewModel.IsStatusVisible, Is.True);
            Assert.That(viewModel.IsPaying, Is.False);
        });
    }

    [Test]
    public async Task PayAsync_WhenSignedOut_NavigatesToLoginWithoutCreatingBooking()
    {
        var paymentsClient = new FakeBookingPaymentsApiClient { CheckoutResult = CreateCheckout() };
        var navigation = new FakeNavigationService();
        var viewModel = CreateViewModel(
            new FakeListingsApiClient(FoundDetail(deposit: 5_000_000)),
            paymentsClient,
            navigation);

        ApplyListingId(viewModel, ListingId);
        await AwaitAutoStartedLoadAsync(viewModel);
        await viewModel.PayCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(navigation.GoToLoginCount, Is.EqualTo(1));
            Assert.That(paymentsClient.RequestedListingIds, Is.Empty);
            Assert.That(navigation.RequestedPaymentBookingIds, Is.Empty);
            Assert.That(navigation.RequestedBookingIds, Is.Empty);
        });
    }

    [TestCase("active_booking_exists", "đang hoạt động")]
    [TestCase("listing_already_reserved", "giữ cọc")]
    [TestCase("listing_not_available", "không còn khả dụng")]
    [TestCase("deposit_not_available", "không yêu cầu đặt cọc")]
    [TestCase("self_booking_not_allowed", "chính mình")]
    [TestCase("payment_provider_unavailable", "Cổng thanh toán")]
    [TestCase("payment_rate_limited", "quá nhanh")]
    public async Task PayAsync_WhenServerRejects_ShowsMappedMessage(
        string code,
        string expectedFragment)
    {
        var paymentsClient = new FakeBookingPaymentsApiClient
        {
            Exception = new ApiException(HttpStatusCode.Conflict, "Rejected.", code)
        };
        var navigation = new FakeNavigationService();
        var viewModel = CreateViewModel(
            new FakeListingsApiClient(FoundDetail(deposit: 5_000_000)),
            paymentsClient,
            navigation,
            authService: CreateSignedInAuthService());

        ApplyListingId(viewModel, ListingId);
        await AwaitAutoStartedLoadAsync(viewModel);
        await viewModel.PayCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.IsStatusVisible, Is.True);
            Assert.That(viewModel.StatusMessage, Does.Contain(expectedFragment));
            Assert.That(viewModel.IsBookingLinkVisible, Is.EqualTo(code == "active_booking_exists"));
            Assert.That(navigation.RequestedPaymentBookingIds, Is.Empty);
            Assert.That(navigation.RequestedBookingIds, Is.Empty);
            Assert.That(viewModel.IsPaying, Is.False);
        });
    }

    [Test]
    public async Task PayAsync_WhenUnauthorized_NavigatesToLogin()
    {
        var paymentsClient = new FakeBookingPaymentsApiClient
        {
            Exception = new ApiException(HttpStatusCode.Unauthorized, "Unauthorized.", "unauthorized")
        };
        var navigation = new FakeNavigationService();
        var viewModel = CreateViewModel(
            new FakeListingsApiClient(FoundDetail(deposit: 5_000_000)),
            paymentsClient,
            navigation,
            authService: CreateSignedInAuthService());

        ApplyListingId(viewModel, ListingId);
        await AwaitAutoStartedLoadAsync(viewModel);
        await viewModel.PayCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(navigation.GoToLoginCount, Is.EqualTo(1));
            Assert.That(navigation.RequestedPaymentBookingIds, Is.Empty);
            Assert.That(navigation.RequestedBookingIds, Is.Empty);
            Assert.That(viewModel.IsStatusVisible, Is.False);
        });
    }

    [Test]
    public void PaymentCopy_DisplaysGenericPaymentCopyWithoutProviderBranding()
    {
        var viewModel = CreateViewModel(
            new FakeListingsApiClient(FoundDetail(deposit: 5_000_000)),
            new FakeBookingPaymentsApiClient(),
            new FakeNavigationService());

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.HeaderTitleText, Is.EqualTo("Đặt cọc giữ chỗ"));
            Assert.That(viewModel.HeaderSubtitleText, Is.EqualTo("Thanh toán trực tuyến an toàn & bảo mật"));
            Assert.That(viewModel.PaymentMethodText, Is.EqualTo("Chuyển khoản QR / Thẻ ngân hàng"));
            Assert.That(viewModel.PaymentNoticeText, Does.Contain("Thanh toán diễn ra ngay trong ứng dụng"));
            Assert.That(viewModel.PayButtonText, Is.EqualTo("Thanh toán đặt cọc"));
            Assert.That(viewModel.PayAccessibilityText, Is.EqualTo("Thanh toán tiền cọc trực tuyến"));
            Assert.That(viewModel.HeaderSubtitleText, Does.Not.Contain("SePay"));
            Assert.That(viewModel.PaymentMethodText, Does.Not.Contain("SePay"));
            Assert.That(viewModel.PaymentNoticeText, Does.Not.Contain("SePay"));
            Assert.That(viewModel.PayButtonText, Does.Not.Contain("SePay"));
            Assert.That(viewModel.PayAccessibilityText, Does.Not.Contain("SePay"));
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task PayAsync_WhenRequestFails_DoesNotNavigateToSuccessOrFallback(bool endpointNotFound)
    {
        var exception = endpointNotFound
            ? (Exception)new ApiException(HttpStatusCode.NotFound, "Not found.", null)
            : new HttpRequestException("Offline.");
        var paymentsClient = new FakeBookingPaymentsApiClient { Exception = exception };
        var navigation = new FakeNavigationService();
        var errorHandler = new FakeErrorHandler();
        var viewModel = CreateViewModel(
            new FakeListingsApiClient(FoundDetail(deposit: 5_000_000)),
            paymentsClient,
            navigation,
            errorHandler,
            CreateSignedInAuthService());
        ApplyListingId(viewModel, ListingId);
        await AwaitAutoStartedLoadAsync(viewModel);

        await viewModel.PayCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(paymentsClient.RequestedListingIds, Has.Count.EqualTo(1));
            Assert.That(paymentsClient.RealListingIds, Has.Count.EqualTo(1));
            Assert.That(paymentsClient.DemoListingIds, Is.Empty);
            Assert.That(navigation.RequestedPaymentBookingIds, Is.Empty);
            Assert.That(navigation.RequestedBookingIds, Is.Empty);
            Assert.That(errorHandler.HandledExceptions, Is.EqualTo(new[] { exception }));
            Assert.That(viewModel.IsBookingLinkVisible, Is.False);
            Assert.That(viewModel.IsStatusVisible, Is.True);
            Assert.That(viewModel.IsPaying, Is.False);
            Assert.That(viewModel.IsPayEnabled, Is.True);
        });
    }

    [Test]
    public async Task PayAsync_WhenClickedAgainInFlight_CreatesOnlyOneBooking()
    {
        var completion = new TaskCompletionSource<DepositCheckoutDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var paymentsClient = new FakeBookingPaymentsApiClient { CheckoutTask = completion.Task };
        var store = new SePayCheckoutStore();
        var navigation = new FakeNavigationService();
        var viewModel = CreateViewModel(
            new FakeListingsApiClient(FoundDetail(deposit: 5_000_000)),
            paymentsClient,
            navigation,
            authService: CreateSignedInAuthService(),
            sePayCheckoutStore: store);
        ApplyListingId(viewModel, ListingId);
        await AwaitAutoStartedLoadAsync(viewModel);
        var checkout = CreateCheckout();

        var firstPayment = viewModel.PayCommand.ExecuteAsync(null);
        try
        {
            // ExecuteAsync bypasses CanExecute, exercising the ViewModel guard too.
            await viewModel.PayCommand.ExecuteAsync(null);
            Assert.Multiple(() =>
            {
                Assert.That(paymentsClient.RequestedListingIds, Has.Count.EqualTo(1));
                Assert.That(viewModel.IsPaying, Is.True);
                Assert.That(viewModel.IsPayEnabled, Is.False);
                Assert.That(navigation.RequestedBookingIds, Is.Empty);
                Assert.That(navigation.RequestedPaymentBookingIds, Is.Empty);
            });
        }
        finally
        {
            completion.TrySetResult(checkout);
            await firstPayment;
        }

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.IsPaying, Is.False);
            Assert.That(paymentsClient.RequestedListingIds, Has.Count.EqualTo(1));
            Assert.That(store.TryGet(checkout.BookingId, out _), Is.True);
            Assert.That(navigation.RequestedPaymentBookingIds, Is.EqualTo(new[] { checkout.BookingId }));
            Assert.That(navigation.RequestedBookingIds, Is.Empty);
        });
    }

    [Test]
    public async Task OpenBookingsCommand_WhenActiveBookingExists_SwitchesTabAndGuardsDuplicateTaps()
    {
        var payments = new FakeBookingPaymentsApiClient
        {
            Exception = new ApiException(HttpStatusCode.Conflict, "Conflict", "active_booking_exists")
        };
        var navigation = new FakeNavigationService();
        var viewModel = CreateViewModel(new FakeListingsApiClient(FoundDetail(5_000_000)), payments,
            navigation, authService: CreateSignedInAuthService());
        ApplyListingId(viewModel, ListingId);
        await AwaitAutoStartedLoadAsync(viewModel);
        await viewModel.OpenBookingsCommand.ExecuteAsync(null);
        Assert.That(navigation.GoToMyBookingsCount, Is.Zero, "No active-booking error means no link action.");
        await viewModel.PayCommand.ExecuteAsync(null);
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        navigation.MyBookingsNavigationTask = completion.Task;

        var first = viewModel.OpenBookingsCommand.ExecuteAsync(null);
        try
        {
            await viewModel.OpenBookingsCommand.ExecuteAsync(null);
            Assert.Multiple(() =>
            {
                Assert.That(navigation.GoToMyBookingsCount, Is.EqualTo(1));
                Assert.That(navigation.RequestedBookingIds, Is.Empty);
                Assert.That(viewModel.StatusMessage, Is.EqualTo("Bạn đã có một lượt đặt cọc đang hoạt động cho phòng này."));
            });
        }
        finally
        {
            completion.SetResult();
            await first;
        }
    }

    [TestCase("pay")]
    [TestCase("load")]
    [TestCase("query")]
    public async Task BookingLink_AfterAnotherAction_IsReset(string action)
    {
        var payments = new FakeBookingPaymentsApiClient
        {
            Exception = new ApiException(HttpStatusCode.Conflict, "Conflict", "active_booking_exists")
        };
        var viewModel = CreateViewModel(new FakeListingsApiClient(FoundDetail(5_000_000)), payments,
            new FakeNavigationService(), authService: CreateSignedInAuthService());
        ApplyListingId(viewModel, ListingId);
        await AwaitAutoStartedLoadAsync(viewModel);
        await viewModel.PayCommand.ExecuteAsync(null);
        Assert.That(viewModel.IsBookingLinkVisible, Is.True);

        switch (action)
        {
            case "pay":
                var completion = new TaskCompletionSource<DepositCheckoutDto>(TaskCreationOptions.RunContinuationsAsynchronously);
                payments.Exception = null;
                payments.CheckoutTask = completion.Task;
                var payment = viewModel.PayCommand.ExecuteAsync(null);
                try
                {
                    Assert.That(viewModel.IsBookingLinkVisible, Is.False, "Reset before the next response arrives.");
                }
                finally
                {
                    completion.SetResult(CreateCheckout());
                    await payment;
                }
                break;
            case "load":
                await viewModel.LoadCommand.ExecuteAsync(null);
                break;
            case "query":
                ApplyListingId(viewModel, ListingId);
                break;
        }

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.IsBookingLinkVisible, Is.False);
            Assert.That(viewModel.IsStatusVisible, Is.False);
        });
    }

    [Test]
    public async Task GoBackCommand_WhenInvoked_NavigatesBack()
    {
        var navigation = new FakeNavigationService();
        var viewModel = CreateViewModel(
            new FakeListingsApiClient(FoundDetail(deposit: 5_000_000)),
            new FakeBookingPaymentsApiClient(),
            navigation);

        await viewModel.GoBackCommand.ExecuteAsync(null);

        Assert.That(navigation.GoBackCount, Is.EqualTo(1));
    }

    [Test]
    public async Task CreateDemoBookingAsync_WhenCreated_PostsOnlyListingIdAndReadsCheckout()
    {
        var checkout = CreateCheckout() with
        {
            PaymentUrl = string.Empty,
            TxnRef = "demo-sample",
            CheckoutFields = null
        };
        string? body = null;
        using var handler = new StubPaymentHandler(async (request, cancellationToken) =>
        {
            Assert.Multiple(() =>
            {
                Assert.That(request.Method, Is.EqualTo(HttpMethod.Post));
                Assert.That(request.RequestUri!.AbsolutePath, Is.EqualTo("/api/v1/bookings/demo"));
            });
            body = await request.Content!.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.Created)
            {
                Content = JsonContent.Create(checkout, options: ApiJson.Options)
            };
        });
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://example.test/") };
        var client = new BookingPaymentsApiClient(httpClient);

        var result = await client.CreateDemoBookingAsync(ListingId);

        using var payload = JsonDocument.Parse(body!);
        Assert.Multiple(() =>
        {
            Assert.That(result, Is.EqualTo(checkout));
            Assert.That(payload.RootElement.EnumerateObject().Select(property => property.Name),
                Is.EqualTo(new[] { "listingId" }), "No sample or real card fields may be sent.");
            Assert.That(payload.RootElement.GetProperty("listingId").GetGuid(), Is.EqualTo(ListingId));
        });
    }

    [TestCase(HttpStatusCode.Conflict, "active_booking_exists")]
    [TestCase(HttpStatusCode.Unauthorized, "unauthorized")]
    [TestCase(HttpStatusCode.NotFound, "not_found")]
    public void CreateDemoBookingAsync_WhenRejected_ParsesApiProblem(HttpStatusCode status, string code)
    {
        using var handler = new StubPaymentHandler((_, _) => Task.FromResult(new HttpResponseMessage(status)
        {
            Content = new StringContent(
                JsonSerializer.Serialize(new { status = (int)status, detail = "Demo rejected.", code }),
                Encoding.UTF8,
                "application/problem+json")
        }));
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://example.test/") };
        var client = new BookingPaymentsApiClient(httpClient);

        var exception = Assert.ThrowsAsync<ApiException>(() => client.CreateDemoBookingAsync(ListingId))!;

        Assert.Multiple(() =>
        {
            Assert.That(exception.StatusCode, Is.EqualTo(status));
            Assert.That(exception.Code, Is.EqualTo(code));
            Assert.That(exception.Message, Is.EqualTo("Demo rejected."));
        });
    }

    [Test]
    public async Task CreateDemoBookingAsync_WhenCancelled_CancelsHttpRequest()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var handler = new StubPaymentHandler(async (_, cancellationToken) =>
        {
            started.SetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.Created);
        });
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://example.test/") };
        using var cancellation = new CancellationTokenSource();
        var client = new BookingPaymentsApiClient(httpClient);

        var request = client.CreateDemoBookingAsync(ListingId, cancellation.Token);
        await started.Task;
        await cancellation.CancelAsync();

        Assert.That(async () => await request, Throws.InstanceOf<OperationCanceledException>());
    }

    private sealed class StubPaymentHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> sendAsync) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
            => sendAsync(request, cancellationToken);
    }

    private static CheckoutViewModel CreateViewModel(
        FakeListingsApiClient listingsClient,
        FakeBookingPaymentsApiClient paymentsClient,
        FakeNavigationService navigation,
        FakeErrorHandler? errorHandler = null,
        AuthService? authService = null,
        ISePayCheckoutStore? sePayCheckoutStore = null)
        => new(
            listingsClient,
            paymentsClient,
            sePayCheckoutStore ?? new SePayCheckoutStore(),
            navigation,
            errorHandler ?? new FakeErrorHandler(),
            authService ?? CreateSignedOutAuthService());

    private static void ApplyListingId(CheckoutViewModel viewModel, Guid listingId)
        => viewModel.ApplyQueryAttributes(new Dictionary<string, object>
        {
            [CheckoutViewModel.ListingIdQueryKey] = listingId.ToString()
        });

    private static Task AwaitAutoStartedLoadAsync(CheckoutViewModel viewModel)
    {
        var executionTask = viewModel.LoadCommand.ExecutionTask;
        Assert.That(executionTask, Is.Not.Null, "Applying a valid listing id should start the load automatically.");
        return executionTask!;
    }

    private static ListingDetailFetchResult FoundDetail(long deposit)
        => new(ListingDetailFetchOutcome.Found, CreateDetail(deposit));

    private static ListingDetailDto CreateDetail(long deposit)
        => new(
            ListingId,
            "Sunny room",
            "Bright and quiet room near the market.",
            6_000_000,
            deposit,
            25,
            RoomType.Studio,
            1,
            "12 Nguyen Trai",
            10.7,
            106.7,
            ListingStatus.Published,
            DateTime.UtcNow,
            DateTime.UtcNow,
            new[] { AmenityCode.Wifi },
            Array.Empty<string>(),
            null,
            "Landlord An");

    private static DepositCheckoutDto CreateCheckout()
        => new(
            Guid.NewGuid(),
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
                ["currency"] = "VND",
                ["order_amount"] = "5000000",
                ["operation"] = "PURCHASE",
                ["order_invoice_number"] = "RTR0123456789ABCDEF",
                ["signature"] = "abc123=="
            });

    private static AuthService CreateSignedOutAuthService()
        => new(new FakeAuthApiClient(), new FakeAuthTokenStore());

    private static AuthService CreateSignedInAuthService()
        => new(
            new FakeAuthApiClient(),
            new FakeAuthTokenStore { AccessToken = "token", Role = AppUserRole.Student });

    private sealed class FakeListingsApiClient : IListingsApiClient
    {
        private readonly Task<ListingDetailFetchResult> _detailTask;

        public FakeListingsApiClient(ListingDetailFetchResult result)
            => _detailTask = Task.FromResult(result);

        public FakeListingsApiClient(Exception exception)
            => _detailTask = Task.FromException<ListingDetailFetchResult>(exception);

        public Task<ListingDetailFetchResult> GetListingDetailAsync(
            Guid id,
            CancellationToken cancellationToken = default)
            => _detailTask;

        public Task<ListingSearchResultDto> GetListingsAsync(
            int limit,
            string? cursor = null,
            ActiveListingFiltersDto? filters = null,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException("The checkout screen does not load listing summaries.");

        public Task<IReadOnlyList<ListingSummaryDto>> GetSimilarListingsAsync(
            Guid id,
            int limit = 4,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException("The checkout screen does not load similar listings.");

        public Task<ListingContactFetchResult> GetListingContactAsync(
            Guid id,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException("The checkout screen does not load the landlord contact.");

        public Task<SearchResultDto<ListingSummaryDto>> SearchByAreaAsync(
            AreaSearchRequest request,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException("The checkout screen does not search by area.");
    }

    private sealed class FakeBookingPaymentsApiClient : IBookingPaymentsApiClient
    {
        public List<Guid> RequestedListingIds { get; } = new();

        public List<Guid> DemoListingIds { get; } = new();

        public List<Guid> RealListingIds { get; } = new();

        public DepositCheckoutDto? CheckoutResult { get; set; }

        public Task<DepositCheckoutDto>? CheckoutTask { get; set; }

        public Exception? Exception { get; set; }

        public Task<DepositCheckoutDto> CreateBookingAsync(
            Guid listingId,
            CancellationToken cancellationToken = default)
        {
            RealListingIds.Add(listingId);
            return CreateCheckoutAsync(listingId);
        }

        public Task<DepositCheckoutDto> CreateDemoBookingAsync(
            Guid listingId,
            CancellationToken cancellationToken = default)
        {
            DemoListingIds.Add(listingId);
            return CreateCheckoutAsync(listingId);
        }

        private Task<DepositCheckoutDto> CreateCheckoutAsync(Guid listingId)
        {
            RequestedListingIds.Add(listingId);

            if (Exception is { } exception)
                return Task.FromException<DepositCheckoutDto>(exception);

            return CheckoutTask ?? Task.FromResult(
                CheckoutResult ?? throw new InvalidOperationException("The test did not configure a checkout result."));
        }

        public Task<DepositCheckoutDto> ResumeBookingCheckoutAsync(Guid bookingId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException("The checkout screen does not resume existing bookings.");

        public Task<BookingDetailDto> CancelBookingAsync(Guid bookingId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException("The checkout screen does not cancel bookings.");

        public Task<BookingDetailDto> CancelDemoBookingAsync(Guid bookingId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException("The checkout screen does not cancel bookings.");

        public Task<IReadOnlyList<BookingDetailDto>> GetBookingsAsync(CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<BookingDetailDto?> GetBookingAsync(
            Guid bookingId,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException("The checkout screen does not read booking details.");
    }

    private sealed class FakeNavigationService : INavigationService
    {
        public List<Guid> RequestedPaymentBookingIds { get; } = new();

        public List<Guid> RequestedBookingIds { get; } = new();

        public Exception? SePayNavigationException { get; set; }

        public int GoBackCount { get; private set; }

        public int GoToLoginCount { get; private set; }

        public int GoToMyBookingsCount { get; private set; }

        public Task MyBookingsNavigationTask { get; set; } = Task.CompletedTask;

        public Task GoToMyBookingsAsync()
        {
            GoToMyBookingsCount++;
            return MyBookingsNavigationTask;
        }

        public Task GoToRoomDetailAsync(Guid listingId) => Task.CompletedTask;

        public Task GoToSePayPaymentAsync(Guid bookingId)
        {
            if (SePayNavigationException is { } exception)
                return Task.FromException(exception);

            RequestedPaymentBookingIds.Add(bookingId);
            return Task.CompletedTask;
        }

        public Task GoToLoginAsync()
        {
            GoToLoginCount++;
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

        public Task GoToBookingDetailAsync(Guid bookingId, string? paymentResult = null)
        {
            RequestedBookingIds.Add(bookingId);
            return Task.CompletedTask;
        }

        public Task GoBackAsync()
        {
            GoBackCount++;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeErrorHandler : IErrorHandler
    {
        public List<Exception> HandledExceptions { get; } = new();

        public void HandleError(Exception ex) => HandledExceptions.Add(ex);
    }

    private sealed class FakeAuthTokenStore : ITokenStore
    {
        public string? AccessToken { get; set; }

        public AppUserRole? Role { get; set; }

        public Task<string?> GetAccessTokenAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(AccessToken);

        public Task<AppUserRole?> GetRoleAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(Role);

        public Task SaveAsync(
            string accessToken,
            DateTime expiresAt,
            AppUserRole role,
            CancellationToken cancellationToken = default)
        {
            AccessToken = accessToken;
            Role = role;
            return Task.CompletedTask;
        }

        public Task ClearAsync(CancellationToken cancellationToken = default)
        {
            AccessToken = null;
            Role = null;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeAuthApiClient : IAuthApiClient
    {
        public Task<LoginResponse?> LoginAsync(
            LoginRequest request,
            CancellationToken cancellationToken = default)
            => Task.FromResult<LoginResponse?>(null);

        public Task<RegisterChallengeResponse> BeginRegistrationAsync(
            RegisterRequest request,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<LoginResponse> VerifyRegistrationAsync(
            VerifyRegistrationRequest request,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<LoginResponse?> DemoLoginAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<LoginResponse?>(null);

        public Task LogoutAsync(CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }
}
