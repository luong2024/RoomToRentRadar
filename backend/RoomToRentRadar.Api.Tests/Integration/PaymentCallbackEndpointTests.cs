using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RoomToRentRadar.Api.Features.Payments;
using RoomToRentRadar.Api.Tests.Infrastructure;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Ports.Inbound;
using RoomToRentRadar.Ports.Models.Payments;
using RoomToRentRadar.Ports.Outbound.Services;
using RoomToRentRadar.Shared.Auth;
using RoomToRentRadar.Shared.Listings;
using RoomToRentRadar.Shared.Payments;
using RoomToRentRadar.Shared.Serialization;
using RoomToRentRadar.SqliteDataAccess;

namespace RoomToRentRadar.Api.Tests.Integration;

[TestFixture]
public sealed class PaymentCallbackEndpointTests
{
    private static readonly Guid LandlordId = new("bbbbbbbb-0000-0000-0000-000000000001");

    private ListingsApiFactory _factory = null!;
    private HttpClient _webClient = null!;
    private HttpClient _httpsClient = null!;
    private HttpClient _httpClient = null!;
    private Guid _renterId;
    private DepositCheckoutDto _checkout = null!;

    [OneTimeSetUp]
    public async Task OneTimeSetUp()
    {
        _factory = new ListingsApiFactory(services =>
            services.Configure<PaymentsOptions>(options =>
            {
                options.RateLimitPerMinute = 1000;
                options.CallbackRateLimitPerMinute = 1000;
                options.ReadRateLimitPerMinute = 1000;
            }));
        await _factory.InitializeDatabaseAsync();
        _webClient = _factory.CreateClient();
        _httpsClient = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });
        _httpClient = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("http://localhost"),
            AllowAutoRedirect = false
        });
    }

    [SetUp]
    public async Task SetUp()
    {
        await _factory.ResetDataAsync();
        await using var scope = _factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var renter = await TestUsersSeed.SeedAsync(dbContext);
        _renterId = renter.Id;
        await TestUsersSeed.SeedAdditionalAsync(
            dbContext,
            LandlordId,
            "landlord@example.test",
            UserRole.Landlord,
            "Deposit Landlord");

        var now = DateTime.UtcNow;
        var listing = new Listing
        {
            Id = Guid.NewGuid(),
            Title = "Callback test listing",
            Description = "Callback test description",
            Price = 4_000_000,
            Deposit = 4_000_000,
            AreaM2 = 35,
            RoomType = RoomType.Apartment,
            Bedrooms = 2,
            Address = "2 Callback Street",
            Lat = 10.7,
            Lng = 106.7,
            Status = ListingStatus.Published,
            CreatedAt = now,
            UpdatedAt = now,
            OwnerId = LandlordId,
            LandlordName = "Deposit Landlord",
            LandlordPhone = "+84 900 000 002"
        };
        dbContext.Listings.Add(listing);
        await dbContext.SaveChangesAsync();

        var token = await AccessTokenAsync();
        var response = await _webClient.SendAsync(Authorize(
            HttpMethod.Post,
            "/api/v1/bookings",
            token,
            JsonContent.Create(new CreateBookingRequest(listing.Id), options: ApiJson.Options)));
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        _checkout = (await response.Content.ReadFromJsonAsync<DepositCheckoutDto>(ApiJson.Options))!;
    }

    [OneTimeTearDown]
    public void OneTimeTearDown()
    {
        _webClient.Dispose();
        _httpsClient.Dispose();
        _httpClient.Dispose();
        _factory.Dispose();
    }

    [Test]
    public async Task Ipn_SuccessfulPayment_DepositsBookingAndNotifiesBothParties()
    {
        using var response = await SendIpnAsync(_checkout.TxnRef, _checkout.Amount);

        await AssertIpnAsync(response, "confirmed");

        await using var scope = _factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var booking = await dbContext.Bookings.SingleAsync(entry => entry.Id == _checkout.BookingId);
        var payment = await dbContext.Payments.SingleAsync(entry => entry.Id == _checkout.PaymentId);
        var renterNotifications = await dbContext.Notifications
            .Where(notification => notification.UserId == _renterId)
            .ToListAsync();
        var landlordNotifications = await dbContext.Notifications
            .Where(notification => notification.UserId == LandlordId)
            .ToListAsync();
        Assert.Multiple(() =>
        {
            Assert.That(payment.Status, Is.EqualTo(PaymentStatus.Succeeded));
            Assert.That(payment.ProviderTransactionId, Is.EqualTo("14523176"));
            Assert.That(payment.CompletedAt, Is.Not.Null);
            Assert.That(booking.Status, Is.EqualTo(BookingStatus.Deposited));
            Assert.That(booking.DepositedAt, Is.Not.Null);
            Assert.That(renterNotifications, Has.Count.EqualTo(1));
            Assert.That(renterNotifications[0].Title, Is.EqualTo("Đặt cọc thành công"));
            Assert.That(renterNotifications[0].ListingId, Is.EqualTo(_checkout.ListingId));
            Assert.That(landlordNotifications, Has.Count.EqualTo(1));
            Assert.That(landlordNotifications[0].Title, Is.EqualTo("Phòng của bạn đã được đặt cọc"));
        });
    }

    [Test]
    public async Task Ipn_Duplicate_CallbackIsIdempotentAndNotifiedOnce()
    {
        using (var first = await SendIpnAsync(_checkout.TxnRef, _checkout.Amount))
        {
            await AssertIpnAsync(first, "confirmed");
        }

        using var duplicate = await SendIpnAsync(_checkout.TxnRef, _checkout.Amount);

        await AssertIpnAsync(duplicate, "already_confirmed");
        await using var scope = _factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var notifications = await dbContext.Notifications.CountAsync();
        Assert.That(notifications, Is.EqualTo(2));
    }

    [TestCase(null)]
    [TestCase("a-different-secret")]
    [TestCase(ListingsApiFactory.TestSePaySecretKey)]
    public async Task Ipn_InvalidOrMissingSecret_Returns401WithoutStateChange(string? secretKey)
    {
        var json = PaymentTestHelpers.CreateIpnJson(_checkout.TxnRef, _checkout.Amount);
        using var request = PaymentTestHelpers.CreateIpnRequest(json, secretKey);

        using var response = await _httpsClient.SendAsync(request);

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/problem+json"));
        });
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.That(
            document.RootElement.GetProperty("code").GetString(),
            Is.EqualTo(PaymentProblemFactory.InvalidCallbackSecret));
        await AssertPaymentStateAsync(PaymentStatus.Pending, BookingStatus.PendingPayment);
    }

    [Test]
    public async Task Ipn_MalformedPayload_Returns400WithoutStateChange()
    {
        using var request = PaymentTestHelpers.CreateIpnRequest("{broken-json");

        using var response = await _httpsClient.SendAsync(request);

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/problem+json"));
        });
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.That(
            document.RootElement.GetProperty("code").GetString(),
            Is.EqualTo(PaymentProblemFactory.InvalidCallbackPayload));
        await AssertPaymentStateAsync(PaymentStatus.Pending, BookingStatus.PendingPayment);
    }

    [Test]
    public async Task Ipn_UnknownOrder_ReturnsOrderNotFound()
    {
        using var response = await SendIpnAsync("unknown-txn-ref-0000000", _checkout.Amount);

        await AssertIpnAsync(response, "order_not_found");
    }

    [Test]
    public async Task Ipn_AmountMismatch_ReturnsAmountMismatchWithoutStateChange()
    {
        using var response = await SendIpnAsync(_checkout.TxnRef, _checkout.Amount + 1);

        await AssertIpnAsync(response, "amount_mismatch");
        await AssertPaymentStateAsync(PaymentStatus.Pending, BookingStatus.PendingPayment);
    }

    [Test]
    public async Task Ipn_FailedPayment_CancelsBookingAndNotifiesRenter()
    {
        using var response = await SendIpnAsync(
            _checkout.TxnRef,
            _checkout.Amount,
            notificationType: "ORDER_CANCELLED",
            orderStatus: "CANCELLED",
            transactionStatus: "DECLINED");

        await AssertIpnAsync(response, "confirmed");
        await using var scope = _factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var booking = await dbContext.Bookings.SingleAsync(entry => entry.Id == _checkout.BookingId);
        var payment = await dbContext.Payments.SingleAsync(entry => entry.Id == _checkout.PaymentId);
        var renterNotifications = await dbContext.Notifications
            .Where(notification => notification.UserId == _renterId)
            .ToListAsync();
        var landlordNotifications = await dbContext.Notifications
            .Where(notification => notification.UserId == LandlordId)
            .CountAsync();
        Assert.Multiple(() =>
        {
            Assert.That(payment.Status, Is.EqualTo(PaymentStatus.Failed));
            Assert.That(payment.FailureCode, Is.EqualTo("DECLINED"));
            Assert.That(booking.Status, Is.EqualTo(BookingStatus.Cancelled));
            Assert.That(booking.ClosedAt, Is.Not.Null);
            Assert.That(renterNotifications, Has.Count.EqualTo(1));
            Assert.That(renterNotifications[0].Title, Is.EqualTo("Thanh toán đặt cọc thất bại"));
            Assert.That(landlordNotifications, Is.EqualTo(0));
        });
    }

    [Test]
    public async Task Ipn_OverPlainHttp_IsRejected()
    {
        var json = PaymentTestHelpers.CreateIpnJson(_checkout.TxnRef, _checkout.Amount);
        using var request = PaymentTestHelpers.CreateIpnRequest(json);

        using var response = await _httpClient.SendAsync(request);

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/problem+json"));
        });
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.That(document.RootElement.GetProperty("code").GetString(), Is.EqualTo("invalid_payment_callback"));
        await AssertPaymentStateAsync(PaymentStatus.Pending, BookingStatus.PendingPayment);
    }

    [Test]
    public async Task Return_SuccessResult_RedirectsToAppWithProcessingWithoutChangingState()
    {
        using var response = await _httpsClient.GetAsync(
            $"{PaymentTestHelpers.ReturnPath}?booking_id={_checkout.BookingId}&result=success");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Found));
        var location = response.Headers.Location!.ToString();
        Assert.Multiple(() =>
        {
            Assert.That(location, Does.StartWith("roomtoradar://payment/return?"));
            Assert.That(location, Does.Contain($"booking_id={_checkout.BookingId}"));
            Assert.That(location, Does.Contain("result=processing"));
        });
        await AssertPaymentStateAsync(PaymentStatus.Pending, BookingStatus.PendingPayment);
    }

    [Test]
    public async Task Return_CancelResult_RedirectsToAppWithCancelledWithoutChangingState()
    {
        using var response = await _httpsClient.GetAsync(
            $"{PaymentTestHelpers.ReturnPath}?booking_id={_checkout.BookingId}&result=cancel");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Found));
        var location = response.Headers.Location!.ToString();
        Assert.Multiple(() =>
        {
            Assert.That(location, Does.StartWith("roomtoradar://payment/return?"));
            Assert.That(location, Does.Contain($"booking_id={_checkout.BookingId}"));
            Assert.That(location, Does.Contain("result=cancelled"));
        });
        await AssertPaymentStateAsync(PaymentStatus.Pending, BookingStatus.PendingPayment);
    }

    [TestCase("not-a-guid")]
    [TestCase("00000000-0000-0000-0000-000000000000")]
    [TestCase("ffffffff-ffff-ffff-ffff-ffffffffffff")]
    public async Task Return_UnknownOrInvalidBooking_RedirectsWithInvalidResult(string rawBookingId)
    {
        using var response = await _httpsClient.GetAsync(
            $"{PaymentTestHelpers.ReturnPath}?booking_id={rawBookingId}&result=success");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Found));
        Assert.That(response.Headers.Location!.ToString(), Is.EqualTo("roomtoradar://payment/return?result=invalid"));
        await AssertPaymentStateAsync(PaymentStatus.Pending, BookingStatus.PendingPayment);
    }

    [Test]
    public async Task Ipn_AfterExpiry_ReturnsPaidAfterTerminalAndKeepsExpiredState()
    {
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var past = DateTime.UtcNow.AddMinutes(-1);
            await dbContext.Bookings
                .Where(booking => booking.Id == _checkout.BookingId)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(booking => booking.CreatedAt, past.AddMinutes(-5))
                    .SetProperty(booking => booking.ExpiresAt, past));

            var expiry = scope.ServiceProvider.GetRequiredService<IPaymentExpiryUseCase>();
            var expired = await expiry.ExpireDueAsync(DateTime.UtcNow, CancellationToken.None);
            Assert.That(expired, Is.EqualTo(1));
        }

        using var response = await SendIpnAsync(_checkout.TxnRef, _checkout.Amount);

        await AssertIpnAsync(response, "paid_after_terminal");
        await AssertPaymentStateAsync(PaymentStatus.Expired, BookingStatus.Expired);
        await using var verifyScope = _factory.Services.CreateAsyncScope();
        var verifyContext = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
        var notifications = await verifyContext.Notifications
            .Where(notification => notification.UserId == _renterId)
            .ToListAsync();
        Assert.Multiple(() =>
        {
            Assert.That(notifications, Has.Count.EqualTo(1));
            Assert.That(notifications[0].Title, Is.EqualTo("Đặt cọc đã hết hạn"));
        });
    }

    [TestCase(true, PaymentStatus.Succeeded, BookingStatus.Deposited)]
    [TestCase(false, PaymentStatus.Pending, BookingStatus.PendingPayment)]
    public async Task Return_SuccessResult_ActivelyVerifiesOrderStatusWithGateway(
        bool isCaptured,
        PaymentStatus expectedPaymentStatus,
        BookingStatus expectedBookingStatus)
    {
        using var factory = _factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.Replace(ServiceDescriptor.Singleton<IPaymentGateway>(
                new StubOrderStatusGateway(
                    new PaymentOrderStatus(_checkout.TxnRef, _checkout.Amount, isCaptured, "tx-active-01"))))));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });

        using var response = await client.GetAsync(
            $"{PaymentTestHelpers.ReturnPath}?booking_id={_checkout.BookingId}&result=success");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Found));
        await AssertPaymentStateAsync(expectedPaymentStatus, expectedBookingStatus);
    }

    [Test]
    public async Task GetBooking_PendingWithCapturedGatewayOrder_TransitionsToDepositedImmediately()
    {
        using var factory = _factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.Replace(ServiceDescriptor.Singleton<IPaymentGateway>(
                new StubOrderStatusGateway(
                    new PaymentOrderStatus(_checkout.TxnRef, _checkout.Amount, true, "tx-get-01"))))));
        using var client = factory.CreateClient();
        var token = await AccessTokenAsync();

        using var response = await client.SendAsync(
            Authorize(HttpMethod.Get, $"/api/v1/bookings/{_checkout.BookingId}", token));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var detail = (await response.Content.ReadFromJsonAsync<BookingDetailDto>(ApiJson.Options))!;
        Assert.Multiple(() =>
        {
            Assert.That(detail.Status, Is.EqualTo(BookingStatus.Deposited));
            Assert.That(detail.PaymentStatus, Is.EqualTo(PaymentStatus.Succeeded));
            Assert.That(detail.DepositedAt, Is.Not.Null);
        });
        await AssertPaymentStateAsync(PaymentStatus.Succeeded, BookingStatus.Deposited);
    }

    private sealed class StubOrderStatusGateway(PaymentOrderStatus? status) : IPaymentGateway
    {
        public bool IsConfigured => true;

        public bool IsIpnConfigured => true;

        public PaymentCheckoutPayload BuildCheckout(PaymentRequest request)
            => throw new InvalidOperationException("Unexpected checkout call.");

        public bool TryVerifySecretKey(string? providedSecretKey)
            => throw new InvalidOperationException("Unexpected IPN secret check.");

        public bool TryVerifyIpn(
            string? providedSecretKey,
            string rawJsonBody,
            out PaymentIpnData data,
            out bool isSecretValid)
            => throw new InvalidOperationException("Unexpected IPN call.");

        public Task<PaymentOrderStatusResult> GetOrderStatusAsync(string txnRef, CancellationToken cancellationToken)
            => Task.FromResult(status is null
                ? PaymentOrderStatusResult.NotFound()
                : PaymentOrderStatusResult.Found(status));
    }

    private async Task<HttpResponseMessage> SendIpnAsync(
        string txnRef,
        long amount,
        string notificationType = "ORDER_PAID",
        string orderStatus = "CAPTURED",
        string transactionStatus = "APPROVED")
    {
        var json = PaymentTestHelpers.CreateIpnJson(
            txnRef,
            amount,
            notificationType,
            orderStatus,
            transactionStatus);
        using var request = PaymentTestHelpers.CreateIpnRequest(json);
        return await _httpsClient.SendAsync(request);
    }

    private static async Task AssertIpnAsync(HttpResponseMessage response, string expectedStatus)
    {
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var payload = await response.Content.ReadFromJsonAsync<SePayIpnResponse>(ApiJson.Options);
        Assert.Multiple(() =>
        {
            Assert.That(payload!.Success, Is.True);
            Assert.That(payload.Status, Is.EqualTo(expectedStatus));
        });
    }

    private async Task AssertPaymentStateAsync(PaymentStatus paymentStatus, BookingStatus bookingStatus)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var booking = await dbContext.Bookings.SingleAsync(entry => entry.Id == _checkout.BookingId);
        var payment = await dbContext.Payments.SingleAsync(entry => entry.Id == _checkout.PaymentId);
        Assert.Multiple(() =>
        {
            Assert.That(payment.Status, Is.EqualTo(paymentStatus));
            Assert.That(booking.Status, Is.EqualTo(bookingStatus));
        });
    }

    private async Task<string> AccessTokenAsync()
    {
        var response = await _webClient.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(TestUsersSeed.Email, TestUsersSeed.Password),
            ApiJson.Options);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var login = await response.Content.ReadFromJsonAsync<LoginResponse>(ApiJson.Options);
        return login!.AccessToken;
    }

    private static HttpRequestMessage Authorize(
        HttpMethod method,
        string path,
        string token,
        HttpContent? content = null)
    {
        var request = new HttpRequestMessage(method, path) { Content = content };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return request;
    }
}
