using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using RoomToRentRadar.Models.Deposits;
using RoomToRentRadar.Services.Deposits;

namespace RoomToRentRadarUnitTests.Features.Deposits;

[TestFixture]
public sealed class DepositPaymentServiceTests
{
    private static readonly Guid SampleTxId = Guid.Parse("d1a4c9f8-1234-4a5b-9c0d-ef1234567890");
    private static readonly Guid SampleStudentId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid SampleLandlordId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    [Test]
    public async Task CancelDeposit_PostsWithoutBodyAndReadsAuthoritativeCancellation()
    {
        var now = DateTimeOffset.UtcNow;
        var cancelled = new DepositSummaryDto(SampleTxId, "DEP123", "room-101", "Room 101", 1_500_000, "VND",
            "Failed", DepositTransactionDto.StudentCancelledFailureCode, now, now.AddMinutes(15), null);
        var handler = new StubHttpMessageHandler((request, _) =>
        {
            Assert.That(request.Method, Is.EqualTo(HttpMethod.Post));
            Assert.That(request.RequestUri!.AbsolutePath, Is.EqualTo($"/api/v1/deposits/{SampleTxId:D}/cancel"));
            Assert.That(request.Content, Is.Null);
            return Task.FromResult(JsonResponse(HttpStatusCode.OK, JsonSerializer.Serialize(cancelled)));
        });
        using var client = new HttpClient(handler) { BaseAddress = new Uri("https://sandbox.local/") };
        var service = new DepositPaymentService(client);

        var result = await service.CancelDepositAsync(SampleTxId);

        Assert.That(result.IsConfirmedCancelled, Is.True);
    }

    [Test]
    public async Task GetActiveDeposit_WhenNoContent_ReturnsNoExistingTransaction()
    {
        var handler = new StubHttpMessageHandler((request, _) =>
        {
            Assert.That(request.Method, Is.EqualTo(HttpMethod.Get));
            Assert.That(request.RequestUri!.PathAndQuery, Is.EqualTo("/api/v1/deposits/active?roomId=room%2F101"));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
        });
        using var client = new HttpClient(handler) { BaseAddress = new Uri("https://sandbox.local/") };
        var service = new DepositPaymentService(client);

        Assert.That(await service.GetActiveDepositAsync("room/101"), Is.Null);
    }

    [Test]
    public async Task Notifications_RequestsOnlyTheServerCursorAndReadsSettlement()
    {
        var notice = new DepositNotificationDto(SampleTxId, "DEP123", "Studio", "Succeeded", DateTimeOffset.UtcNow);
        var handler = new StubHttpMessageHandler((request, _) =>
        {
            Assert.That(request.Method, Is.EqualTo(HttpMethod.Get));
            Assert.That(request.RequestUri!.PathAndQuery, Is.EqualTo("/api/v1/deposits/notifications?before=abc%2F123"));
            return Task.FromResult(JsonResponse(HttpStatusCode.OK,
                JsonSerializer.Serialize(new DepositNotificationsPageDto([notice], "next"))));
        });
        using var client = new HttpClient(handler) { BaseAddress = new Uri("https://sandbox.local/") };
        var page = await new DepositPaymentService(client).GetNotificationsAsync("abc/123");
        Assert.That(page.Items.Single(), Is.EqualTo(notice));
        Assert.That(page.NextCursor, Is.EqualTo("next"));
    }

    [Test]
    public void Notifications_RejectsNonSettlementInsteadOfDisplayingPaymentConfirmation()
    {
        var pending = new DepositNotificationDto(SampleTxId, "DEP123", "Studio", "Pending", DateTimeOffset.UtcNow);
        var handler = new StubHttpMessageHandler((_, _) => Task.FromResult(JsonResponse(HttpStatusCode.OK,
            JsonSerializer.Serialize(new DepositNotificationsPageDto([pending], null)))));
        using var client = new HttpClient(handler) { BaseAddress = new Uri("https://sandbox.local/") };
        Assert.ThrowsAsync<JsonException>(() => new DepositPaymentService(client).GetNotificationsAsync(null));
    }

    [Test]
    public async Task GetHistory_SendsBothCursorFieldsAndParsesEmptyPage()
    {
        var cursor = new DepositHistoryCursor(new DateTimeOffset(2026, 12, 20, 8, 0, 0, TimeSpan.Zero), SampleTxId);
        var handler = new StubHttpMessageHandler((request, _) =>
        {
            Assert.That(request.Method, Is.EqualTo(HttpMethod.Get));
            Assert.That(request.RequestUri!.AbsolutePath, Is.EqualTo("/api/v1/deposits/history"));
            Assert.That(request.RequestUri.Query, Is.EqualTo(
                $"?beforeCreatedAtUtc={Uri.EscapeDataString(cursor.CreatedAtUtc.ToString("O"))}&beforeTransactionId={SampleTxId:D}"));
            return Task.FromResult(JsonResponse(HttpStatusCode.OK, """{"items":[],"nextCursor":null}"""));
        });
        using var client = new HttpClient(handler) { BaseAddress = new Uri("https://sandbox.local/") };
        var service = new DepositPaymentService(client);

        var page = await service.GetHistoryAsync(cursor);

        Assert.Multiple(() =>
        {
            Assert.That(page.Items, Is.Empty);
            Assert.That(page.NextCursor, Is.Null);
        });
    }

    [Test]
    public async Task CreateDepositTransactionAsync_WhenCreated201_SendsExactContractAndReturnsCreatedResponse()
    {
        HttpRequestMessage? captured = null;
        string? capturedBody = null;
        var handler = new StubHttpMessageHandler(async (req, ct) =>
        {
            captured = req;
            capturedBody = req.Content is null ? null : await req.Content.ReadAsStringAsync(ct);
            return JsonResponse(HttpStatusCode.Created, BuildSampleTransactionJson("Pending"));
        });

        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://sandbox.local/") };
        var service = new DepositPaymentService(httpClient);

        var result = await service.CreateDepositTransactionAsync("room-101", "idem-key-001");

        Assert.Multiple(() =>
        {
            Assert.That(captured, Is.Not.Null);
            Assert.That(captured!.Method, Is.EqualTo(HttpMethod.Post));
            Assert.That(captured.RequestUri!.AbsolutePath, Is.EqualTo("/api/v1/deposits"));
            Assert.That(captured.Headers.GetValues("Idempotency-Key").Single(), Is.EqualTo("idem-key-001"));
            Assert.That(capturedBody, Does.Contain("\"roomId\":\"room-101\""));
            Assert.That(capturedBody, Does.Not.Contain("amount"));
            Assert.That(capturedBody, Does.Not.Contain("studentId"));
            Assert.That(result.IsIdempotentReplay, Is.False);
            Assert.That(result.IsUncertainAccepted, Is.False);
            Assert.That(result.Transaction.TransactionId, Is.EqualTo(SampleTxId));
            Assert.That(result.Transaction.ParsedStatus, Is.EqualTo(DepositTransactionStatus.Pending));
        });
    }

    [Test]
    public async Task CreateDepositTransactionAsync_WhenReplay200_MarksIsIdempotentReplayTrue()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(JsonResponse(HttpStatusCode.OK, BuildSampleTransactionJson("Pending"))));
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://sandbox.local/") };
        var service = new DepositPaymentService(httpClient);

        var result = await service.CreateDepositTransactionAsync("room-101", "idem-key-replay");

        Assert.Multiple(() =>
        {
            Assert.That(result.IsIdempotentReplay, Is.True);
            Assert.That(result.IsUncertainAccepted, Is.False);
        });
    }

    [Test]
    public async Task CreateDepositTransactionAsync_WhenAccepted202_MarksIsUncertainAcceptedTrue()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(JsonResponse(HttpStatusCode.Accepted, BuildSampleTransactionJson("Unknown", paymentUrl: null))));
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://sandbox.local/") };
        var service = new DepositPaymentService(httpClient);

        var result = await service.CreateDepositTransactionAsync("room-101", "idem-key-202");

        Assert.Multiple(() =>
        {
            Assert.That(result.IsUncertainAccepted, Is.True);
            Assert.That(result.IsIdempotentReplay, Is.False);
            Assert.That(result.Transaction.ParsedStatus, Is.EqualTo(DepositTransactionStatus.Unknown));
            Assert.That(result.Transaction.PaymentUrl, Is.Null);
        });
    }

    [Test]
    public async Task GetAndReconcile_CallExactBackendEndpoints()
    {
        var requested = new List<(HttpMethod Method, string Path)>();
        var handler = new StubHttpMessageHandler((req, _) =>
        {
            requested.Add((req.Method, req.RequestUri!.AbsolutePath));
            return Task.FromResult(JsonResponse(HttpStatusCode.OK, BuildSampleTransactionJson("Succeeded")));
        });
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://sandbox.local/") };
        var service = new DepositPaymentService(httpClient);

        var got = await service.GetDepositTransactionAsync(SampleTxId);
        var reconciled = await service.ReconcilePaymentAsync(SampleTxId);

        Assert.Multiple(() =>
        {
            Assert.That(requested, Is.EqualTo(new[]
            {
                (HttpMethod.Get, $"/api/v1/deposits/{SampleTxId:D}"),
                (HttpMethod.Post, $"/api/v1/deposits/{SampleTxId:D}/reconcile")
            }));
            Assert.That(got.ParsedStatus, Is.EqualTo(DepositTransactionStatus.Succeeded));
            Assert.That(reconciled.ParsedStatus, Is.EqualTo(DepositTransactionStatus.Succeeded));
        });
    }

    [Test]
    public void CreateDepositTransactionAsync_When409RequestInProgress_ParsesProblemDetailsAndRetryAfter()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.Conflict)
            {
                Content = new StringContent(
                    """{"status":409,"code":"request_in_progress","detail":"Still processing"}""",
                    Encoding.UTF8,
                    "application/problem+json")
            };
            response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(5));
            return Task.FromResult(response);
        });
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://sandbox.local/") };
        var service = new DepositPaymentService(httpClient);

        var ex = Assert.ThrowsAsync<DepositApiException>(() =>
            service.CreateDepositTransactionAsync("room-101", "idem-key-409"));

        Assert.Multiple(() =>
        {
            Assert.That(ex!.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(ex.ErrorCode, Is.EqualTo("request_in_progress"));
            Assert.That(ex.RetryAfter, Is.EqualTo(TimeSpan.FromSeconds(5)));
        });
    }

    [Test]
    public void ReconcilePaymentAsync_When504GatewayTimeout_ParsesTransactionExtensions()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.GatewayTimeout)
            {
                Content = new StringContent(
                    $$"""{"status":504,"code":"gateway_query_timeout","transactionId":"{{SampleTxId:D}}","transactionCode":"DEP20261216"}""",
                    Encoding.UTF8,
                    "application/problem+json")
            };
            return Task.FromResult(response);
        });
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://sandbox.local/") };
        var service = new DepositPaymentService(httpClient);

        var ex = Assert.ThrowsAsync<DepositApiException>(() => service.ReconcilePaymentAsync(SampleTxId));

        Assert.Multiple(() =>
        {
            Assert.That(ex!.StatusCode, Is.EqualTo(HttpStatusCode.GatewayTimeout));
            Assert.That(ex.ErrorCode, Is.EqualTo("gateway_query_timeout"));
            Assert.That(ex.TransactionId, Is.EqualTo(SampleTxId));
            Assert.That(ex.TransactionCode, Is.EqualTo("DEP20261216"));
        });
    }

    [Test]
    public void CreateDepositTransactionAsync_WhenRequestTimesOut_ThrowsTimeoutExceptionWithoutRetrying()
    {
        var callCount = 0;
        var handler = new StubHttpMessageHandler(async (_, ct) =>
        {
            callCount++;
            await Task.Delay(TimeSpan.FromSeconds(5), ct);
            return JsonResponse(HttpStatusCode.Created, BuildSampleTransactionJson("Pending"));
        });
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://sandbox.local/") };
        var service = new DepositPaymentService(httpClient, requestTimeout: TimeSpan.FromMilliseconds(40));

        Assert.ThrowsAsync<TimeoutException>(() => service.CreateDepositTransactionAsync("room-101", "idem-timeout"));
        Assert.That(callCount, Is.EqualTo(1));
    }

    [Test]
    public void CreateDepositTransactionAsync_WhenEmptyBodyReturned_ThrowsJsonException()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.Created)
            {
                Content = new StringContent("{}", Encoding.UTF8, "application/json")
            }));
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://sandbox.local/") };
        var service = new DepositPaymentService(httpClient);

        Assert.ThrowsAsync<JsonException>(() => service.CreateDepositTransactionAsync("room-101", "idem-empty"));
    }

    private static HttpResponseMessage JsonResponse(HttpStatusCode status, string json) =>
        new(status)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };

    private static string BuildSampleTransactionJson(string status, string? paymentUrl = "https://test-payment.momo.vn/v2/gateway/pay?t=abc") =>
        JsonSerializer.Serialize(new
        {
            transactionId = SampleTxId,
            transactionCode = "DEP20261216100000D1A4C9F81234",
            studentId = SampleStudentId,
            landlordId = SampleLandlordId,
            roomId = "room-101",
            roomTitle = "Bright Studio Near ICTU",
            amountVnd = 1500000m,
            currency = "VND",
            provider = "MoMo",
            environment = "Sandbox",
            providerOrderId = "DEP20261216100000D1A4C9F81234",
            providerTransactionId = status == "Succeeded" ? "99887766" : null,
            paymentUrl,
            status,
            failureCode = (string?)null,
            failureReason = (string?)null,
            manualReviewReason = (string?)null,
            createdAtUtc = DateTimeOffset.Parse("2026-12-16T10:00:00Z"),
            updatedAtUtc = DateTimeOffset.Parse("2026-12-16T10:00:05Z"),
            expiresAtUtc = DateTimeOffset.Parse("2026-12-16T10:15:00Z"),
            paidAtUtc = status == "Succeeded" ? DateTimeOffset.Parse("2026-12-16T10:02:00Z") : (DateTimeOffset?)null,
            lastReconciledAtUtc = (DateTimeOffset?)null,
            reconciliationAttempts = 0
        });

    private sealed class StubHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            responder(request, cancellationToken);
    }
}
