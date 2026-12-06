using System.Net;
using System.Text;
using System.Text.Json;
using RoomToRentRadar.Services.Api;
using RoomToRentRadar.Shared.Payments;
using RoomToRentRadar.Shared.Serialization;

namespace RoomToRentRadarUnitTests;

[TestFixture]
public class BookingPaymentsApiClientTests
{
    [TestCase("pending_payment", BookingStatus.PendingPayment, "pending", PaymentStatus.Pending)]
    [TestCase("deposited", BookingStatus.Deposited, "succeeded", PaymentStatus.Succeeded)]
    [TestCase("cancelled", BookingStatus.Cancelled, "failed", PaymentStatus.Failed)]
    [TestCase("expired", BookingStatus.Expired, "expired", PaymentStatus.Expired)]
    [TestCase("cancelled", BookingStatus.Cancelled, "refunded", PaymentStatus.Refunded)]
    public async Task GetBookingsAsync_WhenArrayReturned_DecodesBookingAndPaymentStates(
        string wireStatus, BookingStatus status, string wirePayment, PaymentStatus payment)
    {
        var bookingId = Guid.NewGuid();
        var listingId = Guid.NewGuid();
        using var handler = new StubHandler((request, _) =>
        {
            Assert.Multiple(() =>
            {
                Assert.That(request.Method, Is.EqualTo(HttpMethod.Get));
                Assert.That(request.RequestUri!.AbsolutePath, Is.EqualTo("/api/v1/bookings"));
                Assert.That(request.RequestUri.Query, Is.Empty);
                Assert.That(request.Content, Is.Null);
            });
            return Task.FromResult(Json(HttpStatusCode.OK, $$"""
                [{
                  "bookingId":"{{bookingId}}",
                  "listingId":"{{listingId}}",
                  "listingTitle":"Phòng gần trường",
                  "listingAddress":"12 Nguyễn Trãi",
                  "amount":5000000,
                  "currency":"VND",
                  "status":"{{wireStatus}}",
                  "paymentStatus":"{{wirePayment}}",
                  "txnRef":"demo-technical-reference",
                  "createdAt":"2026-12-01T08:00:00Z",
                  "expiresAt":"2026-12-01T08:15:00Z",
                  "depositedAt":null
                }]
                """));
        });
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://example.test/") };
        var client = new BookingPaymentsApiClient(http);

        var result = await client.GetBookingsAsync();

        Assert.Multiple(() =>
        {
            Assert.That(result, Has.Count.EqualTo(1));
            Assert.That(result[0].BookingId, Is.EqualTo(bookingId));
            Assert.That(result[0].ListingId, Is.EqualTo(listingId));
            Assert.That(result[0].ListingTitle, Is.EqualTo("Phòng gần trường"));
            Assert.That(result[0].ListingAddress, Is.EqualTo("12 Nguyễn Trãi"));
            Assert.That(result[0].Amount, Is.EqualTo(5_000_000));
            Assert.That(result[0].Status, Is.EqualTo(status));
            Assert.That(result[0].PaymentStatus, Is.EqualTo(payment));
            Assert.That(result[0].TxnRef, Is.EqualTo("demo-technical-reference"));
            Assert.That(result[0].CreatedAt, Is.EqualTo(new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc)));
        });
    }

    [Test]
    public async Task GetBookingsAsync_WhenArrayEmpty_ReturnsEmptyList()
    {
        using var handler = new StubHandler((_, _) => Task.FromResult(Json(HttpStatusCode.OK, "[]")));
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://example.test/") };
        var client = new BookingPaymentsApiClient(http);

        var result = await client.GetBookingsAsync();

        Assert.That(result, Is.Empty);
    }

    [TestCase(HttpStatusCode.Unauthorized, "unauthorized")]
    [TestCase(HttpStatusCode.Forbidden, "forbidden")]
    [TestCase(HttpStatusCode.NotFound, "not_found")]
    [TestCase(HttpStatusCode.TooManyRequests, "payment_rate_limited")]
    [TestCase(HttpStatusCode.InternalServerError, "server_error")]
    public void GetBookingsAsync_WhenHttpFails_PreservesProblemCodeAndStatus(HttpStatusCode status, string code)
    {
        using var handler = new StubHandler((_, _) => Task.FromResult(Json(status,
            JsonSerializer.Serialize(new { status = (int)status, detail = "Bookings unavailable.", code }))));
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://example.test/") };
        var client = new BookingPaymentsApiClient(http);

        var exception = Assert.ThrowsAsync<ApiException>(() => client.GetBookingsAsync())!;

        Assert.Multiple(() =>
        {
            Assert.That(exception.StatusCode, Is.EqualTo(status));
            Assert.That(exception.Code, Is.EqualTo(code));
            Assert.That(exception.Message, Is.EqualTo("Bookings unavailable."));
        });
    }

    [Test]
    public void GetBookingsAsync_WhenJsonNull_DoesNotPretendListIsEmpty()
    {
        using var handler = new StubHandler((_, _) => Task.FromResult(Json(HttpStatusCode.OK, "null")));
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://example.test/") };
        var client = new BookingPaymentsApiClient(http);

        Assert.ThrowsAsync<InvalidOperationException>(() => client.GetBookingsAsync());
    }

    [Test]
    public async Task GetBookingsAsync_WhenCancelled_CancelsHttpRequest()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var handler = new StubHandler(async (_, token) =>
        {
            started.SetResult();
            await Task.Delay(Timeout.Infinite, token);
            return Json(HttpStatusCode.OK, "[]");
        });
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://example.test/") };
        using var cancellation = new CancellationTokenSource();
        var client = new BookingPaymentsApiClient(http);

        var request = client.GetBookingsAsync(cancellation.Token);
        await started.Task;
        await cancellation.CancelAsync();

        Assert.That(async () => await request, Throws.InstanceOf<OperationCanceledException>());
    }

    [Test]
    public void PaymentStatus_WhenRefunded_RoundTripsLowercaseWireValue()
    {
        var json = JsonSerializer.Serialize(PaymentStatus.Refunded, ApiJson.Options);

        Assert.Multiple(() =>
        {
            Assert.That(json, Is.EqualTo("\"refunded\""));
            Assert.That(JsonSerializer.Deserialize<PaymentStatus>("\"refunded\"", ApiJson.Options),
                Is.EqualTo(PaymentStatus.Refunded));
        });
    }

    [Test]
    public async Task CancelDemoBookingAsync_WhenSuccessful_PostsBookingIdWithoutPayloadAndReadsRefund()
    {
        var bookingId = Guid.Parse("9c1f6a3e-2b4d-4e8f-8a1c-5d7e9b0f2a46");
        var listingId = Guid.Parse("3a7d9c22-1f5e-4b8a-9c6d-2e0f4a8b1357");
        var requests = 0;
        using var handler = new StubHandler((request, _) =>
        {
            requests++;
            Assert.Multiple(() =>
            {
                Assert.That(request.Method, Is.EqualTo(HttpMethod.Post));
                Assert.That(request.RequestUri!.AbsolutePath, Is.EqualTo($"/api/v1/bookings/demo/{bookingId}/cancel"));
                Assert.That(request.RequestUri.Query, Is.Empty);
                Assert.That(request.Content, Is.Null);
            });
            return Task.FromResult(Json(HttpStatusCode.OK, $$"""
                {
                  "bookingId":"{{bookingId}}",
                  "listingId":"{{listingId}}",
                  "listingTitle":"Phòng gần trường",
                  "listingAddress":"12 Nguyễn Trãi",
                  "amount":5000000,
                  "currency":"VND",
                  "status":"cancelled",
                  "paymentStatus":"refunded",
                  "txnRef":"demo-original-reference",
                  "createdAt":"2026-12-01T08:00:00Z",
                  "expiresAt":"2026-12-01T08:15:00Z",
                  "depositedAt":"2026-12-01T08:01:00Z"
                }
                """));
        });
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://example.test/") };
        var client = new BookingPaymentsApiClient(http);

        var result = await client.CancelDemoBookingAsync(bookingId);

        Assert.Multiple(() =>
        {
            Assert.That(requests, Is.EqualTo(1));
            Assert.That(result.BookingId, Is.EqualTo(bookingId));
            Assert.That(result.ListingId, Is.EqualTo(listingId));
            Assert.That(result.Status, Is.EqualTo(BookingStatus.Cancelled));
            Assert.That(result.PaymentStatus, Is.EqualTo(PaymentStatus.Refunded));
            Assert.That(result.Amount, Is.EqualTo(5_000_000));
            Assert.That(result.Currency, Is.EqualTo("VND"));
            Assert.That(result.TxnRef, Is.EqualTo("demo-original-reference"));
            Assert.That(result.DepositedAt, Is.EqualTo(new DateTime(2026, 12, 1, 8, 1, 0, DateTimeKind.Utc)));
        });
    }

    [TestCase(HttpStatusCode.Unauthorized, "unauthorized")]
    [TestCase(HttpStatusCode.NotFound, "booking_not_found")]
    [TestCase(HttpStatusCode.Conflict, "booking_cancellation_not_allowed")]
    [TestCase(HttpStatusCode.TooManyRequests, "payment_rate_limited")]
    public void CancelDemoBookingAsync_WhenProblemReturned_PreservesStatusCodeAndMessage(HttpStatusCode status, string code)
    {
        using var handler = new StubHandler((_, _) => Task.FromResult(new HttpResponseMessage(status)
        {
            Content = new StringContent(JsonSerializer.Serialize(new
            {
                status = (int)status, detail = "Cancellation unavailable.", code
            }), Encoding.UTF8, "application/problem+json")
        }));
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://example.test/") };
        var client = new BookingPaymentsApiClient(http);

        var error = Assert.ThrowsAsync<ApiException>(() => client.CancelDemoBookingAsync(Guid.Empty))!;

        Assert.Multiple(() =>
        {
            Assert.That(error.StatusCode, Is.EqualTo(status));
            Assert.That(error.Code, Is.EqualTo(code));
            Assert.That(error.Message, Is.EqualTo("Cancellation unavailable."));
        });
    }

    [Test]
    public void CancelDemoBookingAsync_WhenResponseNull_DoesNotFabricateRefund()
    {
        using var handler = new StubHandler((_, _) => Task.FromResult(Json(HttpStatusCode.OK, "null")));
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://example.test/") };
        var client = new BookingPaymentsApiClient(http);

        Assert.ThrowsAsync<InvalidOperationException>(() => client.CancelDemoBookingAsync(Guid.Empty));
    }

    [Test]
    public void CancelDemoBookingAsync_WhenOffline_PropagatesNetworkError()
    {
        var error = new HttpRequestException("Offline");
        using var handler = new StubHandler((_, _) => Task.FromException<HttpResponseMessage>(error));
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://example.test/") };
        var client = new BookingPaymentsApiClient(http);

        Assert.That(Assert.ThrowsAsync<HttpRequestException>(() => client.CancelDemoBookingAsync(Guid.Empty)),
            Is.SameAs(error));
    }

    [Test]
    public async Task CancelDemoBookingAsync_WhenCancelled_PropagatesCancellationToRequest()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var response = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var handler = new StubHandler(async (_, token) =>
        {
            using var registration = token.Register(() => response.TrySetCanceled(token));
            started.SetResult();
            return await response.Task;
        });
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://example.test/") };
        using var cancellation = new CancellationTokenSource();
        var client = new BookingPaymentsApiClient(http);

        var request = client.CancelDemoBookingAsync(Guid.Empty, cancellation.Token);
        await started.Task;
        await cancellation.CancelAsync();

        Assert.That(async () => await request, Throws.InstanceOf<OperationCanceledException>());
    }

    [Test]
    public async Task ResumeBookingCheckoutAsync_WhenSuccessful_PostsWithoutPayloadAndReadsCheckout()
    {
        var bookingId = Guid.Parse("9c1f6a3e-2b4d-4e8f-8a1c-5d7e9b0f2a46");
        var paymentId = Guid.Parse("1b2c3d4e-5f6a-4b7c-8d9e-0f1a2b3c4d5e");
        var listingId = Guid.Parse("3a7d9c22-1f5e-4b8a-9c6d-2e0f4a8b1357");
        using var handler = new StubHandler((request, _) =>
        {
            Assert.Multiple(() =>
            {
                Assert.That(request.Method, Is.EqualTo(HttpMethod.Post));
                Assert.That(request.RequestUri!.AbsolutePath, Is.EqualTo($"/api/v1/bookings/{bookingId}/checkout"));
                Assert.That(request.RequestUri.Query, Is.Empty);
                Assert.That(request.Content, Is.Null);
            });
            return Task.FromResult(Json(HttpStatusCode.OK, $$"""
                {
                  "bookingId":"{{bookingId}}",
                  "paymentId":"{{paymentId}}",
                  "txnRef":"RTR0123456789ABCDEF",
                  "amount":5000000,
                  "currency":"VND",
                  "paymentUrl":"https://pay-sandbox.sepay.vn/v1/checkout/init",
                  "expiresAt":"2026-12-01T08:15:00Z",
                  "listingId":"{{listingId}}",
                  "listingTitle":"Phòng gần trường",
                  "listingAddress":"12 Nguyễn Trãi",
                  "checkoutFields":{
                    "merchant":"SP-TEST-123",
                    "order_amount":"5000000",
                    "signature":"abc123=="
                  }
                }
                """));
        });
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://example.test/") };
        var client = new BookingPaymentsApiClient(http);

        var result = await client.ResumeBookingCheckoutAsync(bookingId);

        Assert.Multiple(() =>
        {
            Assert.That(result.BookingId, Is.EqualTo(bookingId));
            Assert.That(result.PaymentId, Is.EqualTo(paymentId));
            Assert.That(result.ListingId, Is.EqualTo(listingId));
            Assert.That(result.TxnRef, Is.EqualTo("RTR0123456789ABCDEF"));
            Assert.That(result.Amount, Is.EqualTo(5_000_000));
            Assert.That(result.PaymentUrl, Is.EqualTo("https://pay-sandbox.sepay.vn/v1/checkout/init"));
            Assert.That(result.CheckoutFields, Is.Not.Null);
            Assert.That(result.CheckoutFields!["merchant"], Is.EqualTo("SP-TEST-123"));
            Assert.That(result.CheckoutFields["signature"], Is.EqualTo("abc123=="));
        });
    }

    [TestCase(HttpStatusCode.Unauthorized, "unauthorized")]
    [TestCase(HttpStatusCode.NotFound, "booking_not_found")]
    [TestCase(HttpStatusCode.Conflict, "booking_not_payable")]
    [TestCase(HttpStatusCode.Conflict, "booking_expired")]
    [TestCase(HttpStatusCode.ServiceUnavailable, "payment_provider_unavailable")]
    [TestCase(HttpStatusCode.TooManyRequests, "payment_rate_limited")]
    public void ResumeBookingCheckoutAsync_WhenProblemReturned_PreservesStatusCodeAndMessage(
        HttpStatusCode status,
        string code)
    {
        using var handler = new StubHandler((_, _) => Task.FromResult(new HttpResponseMessage(status)
        {
            Content = new StringContent(JsonSerializer.Serialize(new
            {
                status = (int)status,
                detail = "Resume unavailable.",
                code
            }), Encoding.UTF8, "application/problem+json")
        }));
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://example.test/") };
        var client = new BookingPaymentsApiClient(http);

        var error = Assert.ThrowsAsync<ApiException>(() => client.ResumeBookingCheckoutAsync(Guid.NewGuid()))!;

        Assert.Multiple(() =>
        {
            Assert.That(error.StatusCode, Is.EqualTo(status));
            Assert.That(error.Code, Is.EqualTo(code));
            Assert.That(error.Message, Is.EqualTo("Resume unavailable."));
        });
    }

    [Test]
    public async Task ResumeBookingCheckoutAsync_WhenCancelled_PropagatesCancellationToRequest()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var response = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var handler = new StubHandler(async (_, token) =>
        {
            using var registration = token.Register(() => response.TrySetCanceled(token));
            started.SetResult();
            return await response.Task;
        });
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://example.test/") };
        using var cancellation = new CancellationTokenSource();
        var client = new BookingPaymentsApiClient(http);

        var request = client.ResumeBookingCheckoutAsync(Guid.NewGuid(), cancellation.Token);
        await started.Task;
        await cancellation.CancelAsync();

        Assert.That(async () => await request, Throws.InstanceOf<OperationCanceledException>());
    }

    [Test]
    public async Task CancelBookingAsync_WhenSuccessful_PostsWithoutPayloadAndReadsCancelledBooking()
    {
        var bookingId = Guid.Parse("9c1f6a3e-2b4d-4e8f-8a1c-5d7e9b0f2a46");
        var listingId = Guid.Parse("3a7d9c22-1f5e-4b8a-9c6d-2e0f4a8b1357");
        using var handler = new StubHandler((request, _) =>
        {
            Assert.Multiple(() =>
            {
                Assert.That(request.Method, Is.EqualTo(HttpMethod.Post));
                Assert.That(request.RequestUri!.AbsolutePath, Is.EqualTo($"/api/v1/bookings/{bookingId}/cancel"));
                Assert.That(request.RequestUri.Query, Is.Empty);
                Assert.That(request.Content, Is.Null);
            });
            return Task.FromResult(Json(HttpStatusCode.OK, $$"""
                {
                  "bookingId":"{{bookingId}}",
                  "listingId":"{{listingId}}",
                  "listingTitle":"Phòng gần trường",
                  "listingAddress":"12 Nguyễn Trãi",
                  "amount":5000000,
                  "currency":"VND",
                  "status":"cancelled",
                  "paymentStatus":"failed",
                  "txnRef":"RTR0123456789ABCDEF",
                  "createdAt":"2026-12-01T08:00:00Z",
                  "expiresAt":"2026-12-01T08:15:00Z",
                  "depositedAt":null
                }
                """));
        });
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://example.test/") };
        var client = new BookingPaymentsApiClient(http);

        var result = await client.CancelBookingAsync(bookingId);

        Assert.Multiple(() =>
        {
            Assert.That(result.BookingId, Is.EqualTo(bookingId));
            Assert.That(result.ListingId, Is.EqualTo(listingId));
            Assert.That(result.Status, Is.EqualTo(BookingStatus.Cancelled));
            Assert.That(result.PaymentStatus, Is.EqualTo(PaymentStatus.Failed));
            Assert.That(result.Amount, Is.EqualTo(5_000_000));
        });
    }

    [TestCase(HttpStatusCode.Unauthorized, "unauthorized")]
    [TestCase(HttpStatusCode.NotFound, "booking_not_found")]
    [TestCase(HttpStatusCode.Conflict, "booking_cancellation_not_allowed")]
    [TestCase(HttpStatusCode.TooManyRequests, "payment_rate_limited")]
    public void CancelBookingAsync_WhenProblemReturned_PreservesStatusCodeAndMessage(
        HttpStatusCode status,
        string code)
    {
        using var handler = new StubHandler((_, _) => Task.FromResult(new HttpResponseMessage(status)
        {
            Content = new StringContent(JsonSerializer.Serialize(new
            {
                status = (int)status,
                detail = "Cancel unavailable.",
                code
            }), Encoding.UTF8, "application/problem+json")
        }));
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://example.test/") };
        var client = new BookingPaymentsApiClient(http);

        var error = Assert.ThrowsAsync<ApiException>(() => client.CancelBookingAsync(Guid.NewGuid()))!;

        Assert.Multiple(() =>
        {
            Assert.That(error.StatusCode, Is.EqualTo(status));
            Assert.That(error.Code, Is.EqualTo(code));
            Assert.That(error.Message, Is.EqualTo("Cancel unavailable."));
        });
    }

    [Test]
    public async Task CancelBookingAsync_WhenCancelled_PropagatesCancellationToRequest()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var response = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var handler = new StubHandler(async (_, token) =>
        {
            using var registration = token.Register(() => response.TrySetCanceled(token));
            started.SetResult();
            return await response.Task;
        });
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://example.test/") };
        using var cancellation = new CancellationTokenSource();
        var client = new BookingPaymentsApiClient(http);

        var request = client.CancelBookingAsync(Guid.NewGuid(), cancellation.Token);
        await started.Task;
        await cancellation.CancelAsync();

        Assert.That(async () => await request, Throws.InstanceOf<OperationCanceledException>());
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string json)
        => new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => send(request, cancellationToken);
    }
}
