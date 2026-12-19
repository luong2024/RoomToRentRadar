using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Http;
using RoomToRentRadar.Client.Adapters.Mocks;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Payments;
using RoomToRentRadar.Ports.Contracts.Responses.Payments;

namespace RoomToRentRadarUnitTests.ClientAdapters.Gateways;

/// <summary>
/// US15 / T15.2 - HTTP and mock payment gateway contract tests (ADR-016, BR-PAY-01..07, BR-PAY-12..15):
/// paths and paging queries, Idempotency-Key / strong If-Match headers, strong ETag version propagation,
/// ProblemDetails error mapping and deterministic mock behavior.
/// </summary>
[TestFixture]
public class HttpPaymentGatewaysTests
{
    private static readonly DateTime FixedNow = new(2026, 12, 17, 8, 0, 0, DateTimeKind.Utc);
    private static readonly Uri ApiBase = new("http://localhost");

    // ------------------------------------------------------------ HttpPaymentGateway

    [Test]
    public async Task CreatePaymentOrderAsync_ValidRequest_PostsIdempotencyKeyCamelCaseBodyAndParsesEtag()
    {
        var created = SampleDetail(checkoutAction: SampleCheckoutAction());
        var (gateway, stub, client) = CreatePaymentGateway(
            _ => Json(created, HttpStatusCode.Created, etag: "\"3\""));
        using var _ = client;

        var result = await gateway.CreatePaymentOrderAsync(
            new CreatePaymentOrderRequest(nameof(PaymentPurposeType.RoomDeposit), "room-1"),
            "idem-key-123");

        var recorded = stub.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(recorded.Method, Is.EqualTo(HttpMethod.Post));
            Assert.That(recorded.Path, Is.EqualTo("/api/me/payment-orders"));
            Assert.That(recorded.ContentType, Does.StartWith("application/json"));
            Assert.That(recorded.Headers["Idempotency-Key"].Single(), Is.EqualTo("idem-key-123"));
            Assert.That(result.PaymentOrderId, Is.EqualTo("po-1"));
            Assert.That(result.CheckoutAction, Is.Not.Null);
            Assert.That(result.EtagVersion, Is.EqualTo(3));
        });

        using var body = JsonDocument.Parse(recorded.BodyAsString!);
        Assert.Multiple(() =>
        {
            Assert.That(body.RootElement.GetProperty("purposeType").GetString(), Is.EqualTo("RoomDeposit"));
            Assert.That(body.RootElement.GetProperty("roomId").GetString(), Is.EqualTo("room-1"));
        });
    }

    [Test]
    public async Task CreatePaymentOrderAsync_ReplayWithNullCheckoutAction_ReturnsDetail()
    {
        var replay = SampleDetail(checkoutAction: null);
        var (gateway, stub, client) = CreatePaymentGateway(
            _ => Json(replay, HttpStatusCode.OK, etag: "\"2\""));
        using var _ = client;

        var result = await gateway.CreatePaymentOrderAsync(
            new CreatePaymentOrderRequest(nameof(PaymentPurposeType.RoomDeposit), "room-1"),
            "idem-key-123");

        Assert.Multiple(() =>
        {
            Assert.That(stub.Requests.Single().Headers["Idempotency-Key"].Single(), Is.EqualTo("idem-key-123"));
            Assert.That(result.PaymentOrderId, Is.EqualTo("po-1"));
            Assert.That(result.Status, Is.EqualTo(PaymentOrderStatus.Created));
            Assert.That(result.CheckoutAction, Is.Null);
            Assert.That(result.EtagVersion, Is.EqualTo(2));
        });
    }

    [Test]
    public async Task ListMyPaymentOrdersAsync_PagingQuery_DeserializesPagedSummaries()
    {
        var payload = new PagedResult<PaymentOrderSummaryDto>(
            [SampleSummary("po-1")], TotalCount: 3, PageNumber: 2, PageSize: 2);
        var (gateway, stub, client) = CreatePaymentGateway(_ => Json(payload));
        using var _ = client;

        var result = await gateway.ListMyPaymentOrdersAsync(pageNumber: 2, pageSize: 2);

        var recorded = stub.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(recorded.Method, Is.EqualTo(HttpMethod.Get));
            Assert.That(recorded.Uri.PathAndQuery,
                Is.EqualTo("/api/me/payment-orders?pageNumber=2&pageSize=2"));
            Assert.That(result.TotalCount, Is.EqualTo(3));
            Assert.That(result.PageNumber, Is.EqualTo(2));
            Assert.That(result.PageSize, Is.EqualTo(2));
            Assert.That(result.Items.Single().PaymentOrderId, Is.EqualTo("po-1"));
            Assert.That(result.Items.Single().Status, Is.EqualTo(PaymentOrderStatus.Created));
        });
    }

    [Test]
    public async Task GetMyPaymentOrderAsync_ValidId_GetsPathAndParsesEtag()
    {
        var (gateway, stub, client) = CreatePaymentGateway(
            _ => Json(SampleDetail(), etag: "\"4\""));
        using var _ = client;

        var result = await gateway.GetMyPaymentOrderAsync("po-1");

        var recorded = stub.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(recorded.Method, Is.EqualTo(HttpMethod.Get));
            Assert.That(recorded.Path, Is.EqualTo("/api/me/payment-orders/po-1"));
            Assert.That(result.PaymentOrderId, Is.EqualTo("po-1"));
            Assert.That(result.EtagVersion, Is.EqualTo(4));
        });
    }

    [Test]
    public async Task CreatePaymentAttemptAsync_ValidVersion_PostsIfMatchAndParsesEtag()
    {
        var attempted = SampleDetail(
            attemptCount: 2,
            status: PaymentOrderStatus.Pending,
            checkoutAction: SampleCheckoutAction());
        var (gateway, stub, client) = CreatePaymentGateway(
            _ => Json(attempted, etag: "\"3\""));
        using var _ = client;

        var result = await gateway.CreatePaymentAttemptAsync("po-1", expectedVersion: 2);

        var recorded = stub.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(recorded.Method, Is.EqualTo(HttpMethod.Post));
            Assert.That(recorded.Path, Is.EqualTo("/api/me/payment-orders/po-1/attempts"));
            Assert.That(recorded.Headers["If-Match"].Single(), Is.EqualTo("\"2\""));
            Assert.That(result.AttemptCount, Is.EqualTo(2));
            Assert.That(result.EtagVersion, Is.EqualTo(3));
        });
    }

    [Test]
    public async Task CancelPaymentOrderAsync_ValidVersion_PostsIfMatchAndParsesEtag()
    {
        var cancelled = SampleDetail(status: PaymentOrderStatus.Cancelled);
        var (gateway, stub, client) = CreatePaymentGateway(
            _ => Json(cancelled, etag: "\"5\""));
        using var _ = client;

        var result = await gateway.CancelPaymentOrderAsync("po-1", expectedVersion: 4);

        var recorded = stub.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(recorded.Method, Is.EqualTo(HttpMethod.Post));
            Assert.That(recorded.Path, Is.EqualTo("/api/me/payment-orders/po-1/cancel"));
            Assert.That(recorded.Headers["If-Match"].Single(), Is.EqualTo("\"4\""));
            Assert.That(result.Status, Is.EqualTo(PaymentOrderStatus.Cancelled));
            Assert.That(result.EtagVersion, Is.EqualTo(5));
        });
    }

    [TestCase(null)]
    [TestCase("W/\"3\"")]
    [TestCase("\"0\"")]
    [TestCase("\"not-a-number\"")]
    public async Task GetMyPaymentOrderAsync_MissingWeakOrMalformedEtag_SetsEtagVersionNull(string? etag)
    {
        var (gateway, _, client) = CreatePaymentGateway(_ => Json(SampleDetail(), etag: etag));
        using var __ = client;

        var result = await gateway.GetMyPaymentOrderAsync("po-1");

        Assert.That(result.EtagVersion, Is.Null);
    }

    [TestCase(0)]
    [TestCase(-1)]
    public async Task Mutations_NonPositiveExpectedVersion_ThrowsBeforeHttp(long expectedVersion)
    {
        var (gateway, stub, client) = CreatePaymentGateway(_ => Json(SampleDetail()));
        using var _ = client;

        await Assert.ThatAsync(
            async () => await gateway.CreatePaymentAttemptAsync("po-1", expectedVersion),
            Throws.TypeOf<ArgumentOutOfRangeException>());
        await Assert.ThatAsync(
            async () => await gateway.CancelPaymentOrderAsync("po-1", expectedVersion),
            Throws.TypeOf<ArgumentOutOfRangeException>());

        Assert.That(stub.Requests, Is.Empty, "Invalid expectedVersion must not reach the network.");
    }

    [Test]
    public async Task CreatePaymentAttemptAsync_ConflictProblem_MapsApiException()
    {
        var (gateway, _, client) = CreatePaymentGateway(
            _ => Problem(HttpStatusCode.Conflict, ProblemCodes.PaymentAttemptLimitReached));
        using var __ = client;

        await Assert.ThatAsync(
            async () => await gateway.CreatePaymentAttemptAsync("po-1", expectedVersion: 3),
            Throws.TypeOf<ApiException>()
                .With.Property(nameof(ApiException.StatusCode)).EqualTo(HttpStatusCode.Conflict)
                .And.Property(nameof(ApiException.ErrorCode)).EqualTo(ProblemCodes.PaymentAttemptLimitReached));
    }

    // ---------------------------------------------------- HttpLandlordPaymentGateway

    [Test]
    public async Task ListLandlordDepositReceiptsAsync_PagingQuery_DeserializesPagedReceipts()
    {
        var receipt = new LandlordDepositReceiptDto(
            "po-1", "room-1", "Phong tro gan ICTU", 500_000, PaymentCurrency.VND, FixedNow);
        var payload = new PagedResult<LandlordDepositReceiptDto>(
            [receipt], TotalCount: 4, PageNumber: 2, PageSize: 2);
        var (gateway, stub, client) = CreateLandlordPaymentGateway(_ => Json(payload));
        using var _ = client;

        var result = await gateway.ListLandlordDepositReceiptsAsync(pageNumber: 2, pageSize: 2);

        var recorded = stub.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(recorded.Method, Is.EqualTo(HttpMethod.Get));
            Assert.That(recorded.Uri.PathAndQuery,
                Is.EqualTo("/api/landlord/payment-orders?pageNumber=2&pageSize=2"));
            Assert.That(result.TotalCount, Is.EqualTo(4));
            Assert.That(result.PageNumber, Is.EqualTo(2));
            Assert.That(result.PageSize, Is.EqualTo(2));
            Assert.That(result.Items.Single().PaymentOrderId, Is.EqualTo("po-1"));
            Assert.That(result.Items.Single().RoomTitle, Is.EqualTo("Phong tro gan ICTU"));
            Assert.That(result.Items.Single().SucceededAtUtc, Is.EqualTo(FixedNow));
        });
    }

    [TestCase(0, 20)]
    [TestCase(-1, 20)]
    [TestCase(1, 0)]
    [TestCase(1, -5)]
    public async Task ListLandlordDepositReceiptsAsync_InvalidPaging_ThrowsWithoutHttp(
        int pageNumber,
        int pageSize)
    {
        var (gateway, stub, client) = CreateLandlordPaymentGateway(
            _ => Json(new PagedResult<LandlordDepositReceiptDto>([], 0, 1, 20)));
        using var _ = client;

        await Assert.ThatAsync(
            async () => await gateway.ListLandlordDepositReceiptsAsync(pageNumber, pageSize),
            Throws.TypeOf<ArgumentOutOfRangeException>());

        Assert.That(stub.Requests, Is.Empty);
    }

    // ------------------------------------------------------- HttpAdminPaymentGateway

    [Test]
    public async Task ListAdminPaymentOrdersAsync_WithStatus_IncludesStatusAndPagingQuery()
    {
        var payload = new PagedResult<AdminPaymentOrderSummaryDto>(
            [SampleAdminSummary()], TotalCount: 1, PageNumber: 2, PageSize: 10);
        var (gateway, stub, client) = CreateAdminPaymentGateway(_ => Json(payload));
        using var _ = client;

        var result = await gateway.ListAdminPaymentOrdersAsync(
            status: PaymentOrderStatus.RequiresReview,
            pageNumber: 2,
            pageSize: 10);

        var recorded = stub.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(recorded.Method, Is.EqualTo(HttpMethod.Get));
            Assert.That(recorded.Uri.PathAndQuery,
                Is.EqualTo("/api/admin/payment-orders?status=RequiresReview&pageNumber=2&pageSize=10"));
            Assert.That(result.TotalCount, Is.EqualTo(1));
            Assert.That(result.Items.Single().PaymentOrderId, Is.EqualTo("po-1"));
            Assert.That(result.Items.Single().Status, Is.EqualTo(PaymentOrderStatus.RequiresReview));
            Assert.That(result.Items.Single().ReviewReasonCode, Is.EqualTo(PaymentReviewReasonCode.AmountMismatch));
        });
    }

    [Test]
    public async Task ListAdminPaymentOrdersAsync_WithoutStatus_OmitsStatusQueryAndUsesPaging()
    {
        var payload = new PagedResult<AdminPaymentOrderSummaryDto>(
            [], TotalCount: 0, PageNumber: 1, PageSize: 20);
        var (gateway, stub, client) = CreateAdminPaymentGateway(_ => Json(payload));
        using var _ = client;

        var result = await gateway.ListAdminPaymentOrdersAsync(pageNumber: 1, pageSize: 20);

        var recorded = stub.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(recorded.Uri.PathAndQuery,
                Is.EqualTo("/api/admin/payment-orders?pageNumber=1&pageSize=20"));
            Assert.That(result.Items, Is.Empty);
        });
    }

    [Test]
    public async Task GetAdminPaymentOrderAsync_ValidId_ParsesDetailAndEtag()
    {
        var (gateway, stub, client) = CreateAdminPaymentGateway(
            _ => Json(SampleAdminDetail(), etag: "\"6\""));
        using var _ = client;

        var result = await gateway.GetAdminPaymentOrderAsync("po-1");

        var recorded = stub.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(recorded.Method, Is.EqualTo(HttpMethod.Get));
            Assert.That(recorded.Path, Is.EqualTo("/api/admin/payment-orders/po-1"));
            Assert.That(result.PaymentOrderId, Is.EqualTo("po-1"));
            Assert.That(result.Attempts.Single().Id, Is.EqualTo("attempt-1"));
            Assert.That(result.EtagVersion, Is.EqualTo(6));
        });
    }

    [Test]
    public async Task ResolvePaymentOrderReviewAsync_ValidRequest_PostsIfMatchCamelCaseBodyAndParsesEtag()
    {
        var resolved = SampleAdminDetail(
            status: PaymentOrderStatus.ResolvedOffline,
            reviewResolutionNote: "Verified offline bank transfer");
        var (gateway, stub, client) = CreateAdminPaymentGateway(
            _ => Json(resolved, etag: "\"3\""));
        using var _ = client;

        var result = await gateway.ResolvePaymentOrderReviewAsync(
            "po-1",
            new ResolvePaymentReviewRequest(
                PaymentReviewResolutionAction.ResolveOffline,
                "Verified offline bank transfer"),
            expectedVersion: 2);

        var recorded = stub.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(recorded.Method, Is.EqualTo(HttpMethod.Post));
            Assert.That(recorded.Path, Is.EqualTo("/api/admin/payment-orders/po-1/resolve-review"));
            Assert.That(recorded.Headers["If-Match"].Single(), Is.EqualTo("\"2\""));
            Assert.That(result.Status, Is.EqualTo(PaymentOrderStatus.ResolvedOffline));
            Assert.That(result.EtagVersion, Is.EqualTo(3));
        });

        using var body = JsonDocument.Parse(recorded.BodyAsString!);
        Assert.Multiple(() =>
        {
            Assert.That(body.RootElement.GetProperty("action").GetString(), Is.EqualTo("ResolveOffline"));
            Assert.That(body.RootElement.GetProperty("note").GetString(),
                Is.EqualTo("Verified offline bank transfer"));
        });
    }

    [Test]
    public async Task GetAdminPaymentOrderAsync_MissingEtag_SetsEtagVersionNull()
    {
        var (gateway, _, client) = CreateAdminPaymentGateway(_ => Json(SampleAdminDetail()));
        using var __ = client;

        var result = await gateway.GetAdminPaymentOrderAsync("po-1");

        Assert.That(result.EtagVersion, Is.Null);
    }

    [Test]
    public async Task ResolvePaymentOrderReviewAsync_PreconditionFailedProblem_MapsApiException()
    {
        var (gateway, stub, client) = CreateAdminPaymentGateway(
            _ => Problem(HttpStatusCode.PreconditionFailed, ProblemCodes.EtagMismatch));
        using var __ = client;

        await Assert.ThatAsync(
            async () => await gateway.ResolvePaymentOrderReviewAsync(
                "po-1",
                new ResolvePaymentReviewRequest(PaymentReviewResolutionAction.ConfirmSucceeded),
                expectedVersion: 1),
            Throws.TypeOf<ApiException>()
                .With.Property(nameof(ApiException.StatusCode)).EqualTo(HttpStatusCode.PreconditionFailed)
                .And.Property(nameof(ApiException.ErrorCode)).EqualTo(ProblemCodes.EtagMismatch));

        Assert.That(stub.Requests.Single().Headers["If-Match"].Single(), Is.EqualTo("\"1\""));
    }

    // ------------------------------------------------------- MockPaymentGateway

    [Test]
    public async Task MockPaymentGateway_Create_ReturnsCreatedOrderWithCheckoutAction()
    {
        var gateway = new MockPaymentGateway();

        var order = await gateway.CreatePaymentOrderAsync(CreateDepositRequest(), "mock-create-key");

        Assert.Multiple(() =>
        {
            Assert.That(order.PaymentOrderId, Is.Not.Empty);
            Assert.That(order.RoomId, Is.EqualTo("room-1"));
            Assert.That(order.PurposeType, Is.EqualTo(PaymentPurposeType.RoomDeposit));
            Assert.That(order.AmountVnd, Is.EqualTo(MockPaymentGateway.DepositAmountVnd));
            Assert.That(order.Currency, Is.EqualTo(PaymentCurrency.VND));
            Assert.That(order.Provider, Is.EqualTo(PaymentProvider.Mock));
            Assert.That(order.Status, Is.EqualTo(PaymentOrderStatus.Created));
            Assert.That(order.AttemptCount, Is.EqualTo(1));
            Assert.That(order.EtagVersion, Is.EqualTo(1));
            Assert.That(order.CheckoutAction, Is.Not.Null);
            Assert.That(order.CheckoutAction!.LaunchType, Is.EqualTo("ServerLandingPage"));
            Assert.That(order.CheckoutAction.LaunchUrl,
                Does.StartWith("https://mock.payments.local/api/payments/checkout/"));
        });
    }

    [Test]
    public async Task MockPaymentGateway_CreateWithSameIdempotencyKey_ReplaysWithoutCheckoutAction()
    {
        var gateway = new MockPaymentGateway();
        var request = CreateDepositRequest();

        var first = await gateway.CreatePaymentOrderAsync(request, "mock-replay-key");
        var replay = await gateway.CreatePaymentOrderAsync(request, "mock-replay-key");

        Assert.Multiple(() =>
        {
            Assert.That(replay.PaymentOrderId, Is.EqualTo(first.PaymentOrderId));
            Assert.That(replay.Status, Is.EqualTo(first.Status));
            Assert.That(replay.AttemptCount, Is.EqualTo(first.AttemptCount));
            Assert.That(replay.EtagVersion, Is.EqualTo(first.EtagVersion));
            Assert.That(first.CheckoutAction, Is.Not.Null);
            Assert.That(replay.CheckoutAction, Is.Null,
                "BR-PAY-05: a replay never re-serves the raw checkout launch URL.");
        });
    }

    [Test]
    public async Task MockPaymentGateway_List_ReturnsPagedSummaries()
    {
        var gateway = new MockPaymentGateway();
        var created = await gateway.CreatePaymentOrderAsync(CreateDepositRequest(), "mock-list-key");

        var page = await gateway.ListMyPaymentOrdersAsync(pageNumber: 1, pageSize: 20);

        Assert.Multiple(() =>
        {
            Assert.That(page.TotalCount, Is.EqualTo(1));
            Assert.That(page.PageNumber, Is.EqualTo(1));
            Assert.That(page.PageSize, Is.EqualTo(20));
            var summary = page.Items.Single();
            Assert.That(summary.PaymentOrderId, Is.EqualTo(created.PaymentOrderId));
            Assert.That(summary.RoomId, Is.EqualTo("room-1"));
            Assert.That(summary.AmountVnd, Is.EqualTo(MockPaymentGateway.DepositAmountVnd));
            Assert.That(summary.Status, Is.EqualTo(PaymentOrderStatus.Created));
        });
    }

    [Test]
    public async Task MockPaymentGateway_Get_ReturnsStoredOrderWithoutCheckoutAction()
    {
        var gateway = new MockPaymentGateway();
        var created = await gateway.CreatePaymentOrderAsync(CreateDepositRequest(), "mock-get-key");

        var fetched = await gateway.GetMyPaymentOrderAsync(created.PaymentOrderId);

        Assert.Multiple(() =>
        {
            Assert.That(fetched.PaymentOrderId, Is.EqualTo(created.PaymentOrderId));
            Assert.That(fetched.RoomId, Is.EqualTo("room-1"));
            Assert.That(fetched.Status, Is.EqualTo(PaymentOrderStatus.Created));
            Assert.That(fetched.AttemptCount, Is.EqualTo(1));
            Assert.That(fetched.EtagVersion, Is.EqualTo(1));
            Assert.That(fetched.CheckoutAction, Is.Null);
        });
    }

    [Test]
    public async Task MockPaymentGateway_CreateAttempt_BumpsVersionAndIssuesFreshCheckoutAction()
    {
        var gateway = new MockPaymentGateway();
        var created = await gateway.CreatePaymentOrderAsync(CreateDepositRequest(), "mock-attempt-key");

        var attempted = await gateway.CreatePaymentAttemptAsync(created.PaymentOrderId, expectedVersion: 1);

        Assert.Multiple(() =>
        {
            Assert.That(attempted.AttemptCount, Is.EqualTo(2));
            Assert.That(attempted.Status, Is.EqualTo(PaymentOrderStatus.Pending));
            Assert.That(attempted.EtagVersion, Is.EqualTo(2));
            Assert.That(attempted.CheckoutAction, Is.Not.Null);
            Assert.That(attempted.CheckoutAction!.LaunchType, Is.EqualTo("ServerLandingPage"));
            Assert.That(attempted.CheckoutAction.LaunchUrl,
                Does.StartWith("https://mock.payments.local/api/payments/checkout/"));
            Assert.That(attempted.CheckoutAction.LaunchUrl,
                Is.Not.EqualTo(created.CheckoutAction!.LaunchUrl));
        });
    }

    [Test]
    public async Task MockPaymentGateway_CreateAttempt_OnFourthAttempt_ThrowsAttemptLimitReached()
    {
        var gateway = new MockPaymentGateway();
        var created = await gateway.CreatePaymentOrderAsync(CreateDepositRequest(), "mock-limit-key");
        var secondAttempt = await gateway.CreatePaymentAttemptAsync(created.PaymentOrderId, expectedVersion: 1);
        var thirdAttempt = await gateway.CreatePaymentAttemptAsync(created.PaymentOrderId, expectedVersion: 2);
        Assert.Multiple(() =>
        {
            Assert.That(secondAttempt.AttemptCount, Is.EqualTo(2));
            Assert.That(thirdAttempt.AttemptCount, Is.EqualTo(3));
            Assert.That(thirdAttempt.EtagVersion, Is.EqualTo(3));
        });

        await Assert.ThatAsync(
            async () => await gateway.CreatePaymentAttemptAsync(created.PaymentOrderId, expectedVersion: 3),
            Throws.TypeOf<ApiException>()
                .With.Property(nameof(ApiException.StatusCode)).EqualTo(HttpStatusCode.Conflict)
                .And.Property(nameof(ApiException.ErrorCode)).EqualTo(ProblemCodes.PaymentAttemptLimitReached));

        var unchanged = await gateway.GetMyPaymentOrderAsync(created.PaymentOrderId);
        Assert.That(unchanged.AttemptCount, Is.EqualTo(3));
    }

    [Test]
    public async Task MockPaymentGateway_Cancel_CancelsActiveOrderAndBumpsVersion()
    {
        var gateway = new MockPaymentGateway();
        var created = await gateway.CreatePaymentOrderAsync(CreateDepositRequest(), "mock-cancel-key");

        var cancelled = await gateway.CancelPaymentOrderAsync(created.PaymentOrderId, expectedVersion: 1);

        Assert.Multiple(() =>
        {
            Assert.That(cancelled.Status, Is.EqualTo(PaymentOrderStatus.Cancelled));
            Assert.That(cancelled.CancelledAtUtc, Is.Not.Null);
            Assert.That(cancelled.CheckoutAction, Is.Null);
            Assert.That(cancelled.EtagVersion, Is.EqualTo(2));
        });
    }

    // -------------------------------------------------- MockLandlordPaymentGateway

    [Test]
    public async Task MockLandlordPaymentGateway_List_ReturnsEmptyPagedResult()
    {
        var gateway = new MockLandlordPaymentGateway();

        var page = await gateway.ListLandlordDepositReceiptsAsync(pageNumber: 2, pageSize: 10);

        Assert.Multiple(() =>
        {
            Assert.That(page.Items, Is.Empty);
            Assert.That(page.TotalCount, Is.EqualTo(0));
            Assert.That(page.PageNumber, Is.EqualTo(2));
            Assert.That(page.PageSize, Is.EqualTo(10));
        });
    }

    // ----------------------------------------------------- MockAdminPaymentGateway

    [Test]
    public async Task MockAdminPaymentGateway_List_ReturnsSampleRequiresReviewOrder()
    {
        var gateway = new MockAdminPaymentGateway();

        var page = await gateway.ListAdminPaymentOrdersAsync(
            status: PaymentOrderStatus.RequiresReview,
            pageNumber: 1,
            pageSize: 20);

        Assert.Multiple(() =>
        {
            Assert.That(page.TotalCount, Is.EqualTo(1));
            var summary = page.Items.Single();
            Assert.That(summary.PaymentOrderId, Is.EqualTo(MockAdminPaymentGateway.SamplePaymentOrderId));
            Assert.That(summary.PayerUserId, Is.EqualTo(MockAdminPaymentGateway.SamplePayerUserId));
            Assert.That(summary.RoomId, Is.EqualTo(MockAdminPaymentGateway.SampleRoomId));
            Assert.That(summary.Status, Is.EqualTo(PaymentOrderStatus.RequiresReview));
            Assert.That(summary.ReviewReasonCode, Is.EqualTo(PaymentReviewReasonCode.AmountMismatch));
        });
    }

    [Test]
    public async Task MockAdminPaymentGateway_Get_ReturnsSampleDetail()
    {
        var gateway = new MockAdminPaymentGateway();

        var detail = await gateway.GetAdminPaymentOrderAsync(MockAdminPaymentGateway.SamplePaymentOrderId);

        Assert.Multiple(() =>
        {
            Assert.That(detail.PaymentOrderId, Is.EqualTo(MockAdminPaymentGateway.SamplePaymentOrderId));
            Assert.That(detail.Status, Is.EqualTo(PaymentOrderStatus.RequiresReview));
            Assert.That(detail.EtagVersion, Is.EqualTo(1));
            Assert.That(detail.Attempts, Has.Count.EqualTo(1));
            Assert.That(detail.WebhookEvents, Is.Empty);
        });
    }

    [Test]
    public async Task MockAdminPaymentGateway_ResolveReviewOffline_UpdatesStatusNoteAndVersion()
    {
        var gateway = new MockAdminPaymentGateway();

        var resolved = await gateway.ResolvePaymentOrderReviewAsync(
            MockAdminPaymentGateway.SamplePaymentOrderId,
            new ResolvePaymentReviewRequest(
                PaymentReviewResolutionAction.ResolveOffline,
                "  Verified offline bank transfer  "),
            expectedVersion: 1);

        Assert.Multiple(() =>
        {
            Assert.That(resolved.Status, Is.EqualTo(PaymentOrderStatus.ResolvedOffline));
            Assert.That(resolved.ReviewedByUserId, Is.Not.Null.And.Not.Empty);
            Assert.That(resolved.ReviewedAtUtc, Is.Not.Null);
            Assert.That(resolved.ReviewResolutionNote, Is.EqualTo("Verified offline bank transfer"));
            Assert.That(resolved.EtagVersion, Is.EqualTo(2));
        });
    }

    [Test]
    public async Task MockAdminPaymentGateway_ResolveReview_StaleVersion_ThrowsPreconditionFailed()
    {
        var gateway = new MockAdminPaymentGateway();
        var resolved = await gateway.ResolvePaymentOrderReviewAsync(
            MockAdminPaymentGateway.SamplePaymentOrderId,
            new ResolvePaymentReviewRequest(
                PaymentReviewResolutionAction.ConfirmSucceeded,
                "Matched provider receipt."),
            expectedVersion: 1);
        Assert.That(resolved.EtagVersion, Is.EqualTo(2));

        await Assert.ThatAsync(
            async () => await gateway.ResolvePaymentOrderReviewAsync(
                MockAdminPaymentGateway.SamplePaymentOrderId,
                new ResolvePaymentReviewRequest(PaymentReviewResolutionAction.ConfirmSucceeded),
                expectedVersion: 1),
            Throws.TypeOf<ApiException>()
                .With.Property(nameof(ApiException.StatusCode)).EqualTo(HttpStatusCode.PreconditionFailed)
                .And.Property(nameof(ApiException.ErrorCode)).EqualTo(ProblemCodes.EtagMismatch));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    [TestCase("abcd")]
    public async Task MockAdminPaymentGateway_ResolveOfflineWithInvalidNote_ThrowsBadRequest(string? note)
    {
        var gateway = new MockAdminPaymentGateway();

        await Assert.ThatAsync(
            async () => await gateway.ResolvePaymentOrderReviewAsync(
                MockAdminPaymentGateway.SamplePaymentOrderId,
                new ResolvePaymentReviewRequest(PaymentReviewResolutionAction.ResolveOffline, note),
                expectedVersion: 1),
            Throws.TypeOf<ApiException>()
                .With.Property(nameof(ApiException.StatusCode)).EqualTo(HttpStatusCode.BadRequest)
                .And.Property(nameof(ApiException.ErrorCode)).EqualTo(ProblemCodes.ValidationFailed));
    }

    // ----------------------------------------------------------------- helpers

    private static (HttpPaymentGateway Gateway, StubHttpMessageHandler Stub, HttpClient Client) CreatePaymentGateway(
        Func<HttpRequestMessage, HttpResponseMessage> responder)
    {
        var stub = new StubHttpMessageHandler(responder);
        var client = new HttpClient(stub) { BaseAddress = ApiBase };
        return (new HttpPaymentGateway(client), stub, client);
    }

    private static (HttpLandlordPaymentGateway Gateway, StubHttpMessageHandler Stub, HttpClient Client) CreateLandlordPaymentGateway(
        Func<HttpRequestMessage, HttpResponseMessage> responder)
    {
        var stub = new StubHttpMessageHandler(responder);
        var client = new HttpClient(stub) { BaseAddress = ApiBase };
        return (new HttpLandlordPaymentGateway(client), stub, client);
    }

    private static (HttpAdminPaymentGateway Gateway, StubHttpMessageHandler Stub, HttpClient Client) CreateAdminPaymentGateway(
        Func<HttpRequestMessage, HttpResponseMessage> responder)
    {
        var stub = new StubHttpMessageHandler(responder);
        var client = new HttpClient(stub) { BaseAddress = ApiBase };
        return (new HttpAdminPaymentGateway(client), stub, client);
    }

    private static CreatePaymentOrderRequest CreateDepositRequest() =>
        new(nameof(PaymentPurposeType.RoomDeposit), "room-1");

    private static PaymentCheckoutActionDto SampleCheckoutAction() =>
        new("ServerLandingPage", "https://mock.payments.local/api/payments/checkout/token", FixedNow.AddMinutes(5));

    private static PaymentOrderDetailDto SampleDetail(
        string paymentOrderId = "po-1",
        int attemptCount = 1,
        PaymentOrderStatus status = PaymentOrderStatus.Created,
        PaymentCheckoutActionDto? checkoutAction = null) =>
        new(
            PaymentOrderId: paymentOrderId,
            RoomId: "room-1",
            PurposeType: PaymentPurposeType.RoomDeposit,
            AmountVnd: 500_000,
            Currency: PaymentCurrency.VND,
            Provider: PaymentProvider.Mock,
            Status: status,
            AttemptCount: attemptCount,
            CreatedAtUtc: FixedNow,
            ExpiresAtUtc: FixedNow.AddMinutes(15),
            SucceededAtUtc: null,
            CancelledAtUtc: null,
            ExpiredAtUtc: null,
            FailedAtUtc: null,
            ReviewReasonCode: null,
            CheckoutAction: checkoutAction);

    private static PaymentOrderSummaryDto SampleSummary(string paymentOrderId) =>
        new(
            paymentOrderId,
            "room-1",
            PaymentPurposeType.RoomDeposit,
            500_000,
            PaymentCurrency.VND,
            PaymentProvider.Mock,
            PaymentOrderStatus.Created,
            FixedNow,
            FixedNow.AddMinutes(15),
            SucceededAtUtc: null);

    private static AdminPaymentOrderSummaryDto SampleAdminSummary() =>
        new(
            "po-1",
            "payer-1",
            "room-1",
            PaymentPurposeType.RoomDeposit,
            500_000,
            PaymentCurrency.VND,
            PaymentProvider.Mock,
            PaymentOrderStatus.RequiresReview,
            AttemptCount: 1,
            CreatedAtUtc: FixedNow,
            ExpiresAtUtc: FixedNow.AddMinutes(15),
            SucceededAtUtc: null,
            ReviewReasonCode: PaymentReviewReasonCode.AmountMismatch);

    private static AdminPaymentOrderDetailDto SampleAdminDetail(
        PaymentOrderStatus status = PaymentOrderStatus.RequiresReview,
        string? reviewResolutionNote = null) =>
        new(
            PaymentOrderId: "po-1",
            PayerUserId: "payer-1",
            RoomId: "room-1",
            PurposeType: PaymentPurposeType.RoomDeposit,
            AmountVnd: 500_000,
            Currency: PaymentCurrency.VND,
            Provider: PaymentProvider.Mock,
            Status: status,
            AttemptCount: 1,
            CreatedAtUtc: FixedNow,
            UpdatedAtUtc: FixedNow.AddMinutes(1),
            ExpiresAtUtc: FixedNow.AddMinutes(15),
            SucceededAtUtc: null,
            CancelledAtUtc: null,
            ExpiredAtUtc: null,
            FailedAtUtc: null,
            ReviewReasonCode: PaymentReviewReasonCode.AmountMismatch,
            ReviewedByUserId: null,
            ReviewedAtUtc: null,
            ReviewResolutionNote: reviewResolutionNote,
            Attempts:
            [
                new AdminPaymentAttemptDto(
                    Id: "attempt-1",
                    AttemptNumber: 1,
                    Provider: PaymentProvider.Mock,
                    ProviderOrderRef: "RTR-PO1-A1",
                    ProviderInternalOrderId: null,
                    ProviderTransactionRef: null,
                    Status: PaymentAttemptStatus.Initiated,
                    LaunchedAtUtc: null,
                    CompletedAtUtc: null,
                    FailureCode: null,
                    CreatedAtUtc: FixedNow)
            ],
            WebhookEvents: []);

    private static HttpResponseMessage Json(
        object body,
        HttpStatusCode status = HttpStatusCode.OK,
        string? etag = null)
    {
        var response = new HttpResponseMessage(status)
        {
            Content = new StringContent(
                JsonSerializer.Serialize(body, ApiResponseReader.JsonOptions),
                Encoding.UTF8,
                "application/json")
        };

        if (etag is not null)
        {
            response.Headers.ETag = EntityTagHeaderValue.Parse(etag);
        }

        return response;
    }

    private static HttpResponseMessage Problem(HttpStatusCode status, string errorCode) =>
        new(status)
        {
            Content = new StringContent(
                $$"""{"title":"Error","status":{{(int)status}},"errorCode":"{{errorCode}}"}""",
                Encoding.UTF8,
                "application/problem+json")
        };
}
