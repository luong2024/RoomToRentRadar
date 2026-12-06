using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using RoomToRentRadar.Api.Features.Payments;
using RoomToRentRadar.Api.Tests.Infrastructure;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Infrastructure.Payments;
using RoomToRentRadar.Ports.Inbound;
using RoomToRentRadar.Ports.Models.Payments;
using RoomToRentRadar.Ports.Outbound.Services;
using RoomToRentRadar.Shared.Auth;
using RoomToRentRadar.Shared.Listings;
using RoomToRentRadar.Shared.Payments;
using RoomToRentRadar.Shared.Serialization;
using RoomToRentRadar.SqliteDataAccess;
using RoomToRentRadar.SqliteDataAccess.Repositories;

namespace RoomToRentRadar.Api.Tests.Integration;

[TestFixture]
public sealed class PaymentCheckoutEndpointTests
{
    private static readonly Guid SecondaryId = new("aaaaaaaa-0000-0000-0000-000000000002");

    private ListingsApiFactory _factory = null!;
    private HttpClient _client = null!;
    private WebApplicationFactory<Program> _demoFactory = null!;
    private HttpClient _demoClient = null!;
    private Guid _renterId;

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
        _client = _factory.CreateClient();
        // Isolate the environment/credentials from the existing SePay test host.
        // Both hosts use this fixture's database so real and demo reservations can compete.
        _demoFactory = _factory.WithWebHostBuilder(builder => builder
            .UseEnvironment(Environments.Development)
            .UseSetting("Payments:SePay:MerchantId", string.Empty)
            .UseSetting("Payments:SePay:SecretKey", string.Empty)
            .UseSetting("Payments:SePay:ReturnBaseUrl", string.Empty));
        _demoClient = _demoFactory.CreateClient();
    }

    [SetUp]
    public async Task SetUp()
    {
        await _factory.ResetDataAsync();
        await using var scope = _factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var renter = await TestUsersSeed.SeedAsync(dbContext);
        _renterId = renter.Id;
        await TestUsersSeed.SeedAdditionalAsync(dbContext, SecondaryId, "secondary@example.test");
        await TestListingsSeed.SeedAsync(dbContext);
    }

    [OneTimeTearDown]
    public void OneTimeTearDown()
    {
        _demoClient.Dispose();
        _demoFactory.Dispose();
        _client.Dispose();
        _factory.Dispose();
    }

    [Test]
    public async Task CreateBooking_Anonymous_ReturnsUnauthorized()
    {
        var response = await _client.PostAsJsonAsync(
            "/api/v1/bookings",
            new CreateBookingRequest(TestListingsSeed.IdFor(4)),
            ApiJson.Options);

        await AssertProblemAsync(response, HttpStatusCode.Unauthorized, "unauthorized");
    }

    [Test]
    public async Task CreateBooking_EmptyListingId_ReturnsInvalidListingId()
    {
        var response = await PostCheckoutAsync(await AccessTokenAsync(), Guid.Empty);

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "invalid_listing_id");
    }

    [Test]
    public async Task CreateBooking_UnknownListing_ReturnsListingNotFound()
    {
        var response = await PostCheckoutAsync(await AccessTokenAsync(), Guid.NewGuid());

        await AssertProblemAsync(response, HttpStatusCode.NotFound, "listing_not_found");
    }

    [Test]
    public async Task CreateBooking_UnpublishedListing_ReturnsListingNotAvailable()
    {
        var response = await PostCheckoutAsync(await AccessTokenAsync(), TestListingsSeed.IdFor(20));

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "listing_not_available");
    }

    [Test]
    public async Task CreateBooking_ListingWithoutDeposit_ReturnsDepositNotAvailable()
    {
        var listingId = await AddListingAsync(deposit: 0);

        var response = await PostCheckoutAsync(await AccessTokenAsync(), listingId);

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "deposit_not_available");
    }

    [Test]
    public async Task CreateBooking_OwnListing_ReturnsSelfBookingNotAllowed()
    {
        var listingId = await AddListingAsync(deposit: 2_000_000, ownerId: _renterId);

        var response = await PostCheckoutAsync(await AccessTokenAsync(), listingId);

        await AssertProblemAsync(response, HttpStatusCode.UnprocessableEntity, "self_booking_not_allowed");
    }

    [Test]
    public async Task CreateBooking_CreatesPendingBookingAndSignedPaymentUrl()
    {
        var token = await AccessTokenAsync();
        var listingId = TestListingsSeed.IdFor(4);

        var response = await PostCheckoutAsync(token, listingId);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var checkout = (await response.Content.ReadFromJsonAsync<DepositCheckoutDto>(ApiJson.Options))!;
        Assert.Multiple(() =>
        {
            Assert.That(checkout.ListingId, Is.EqualTo(listingId));
            Assert.That(checkout.Amount, Is.EqualTo(5_000_000));
            Assert.That(checkout.Currency, Is.EqualTo("VND"));
            Assert.That(checkout.TxnRef, Has.Length.EqualTo(20));
            Assert.That(
                checkout.PaymentUrl,
                Is.EqualTo("https://pay-sandbox.sepay.vn/v1/checkout/init"));
            Assert.That(checkout.CheckoutFields, Is.Not.Null);
            Assert.That(checkout.CheckoutFields!["merchant"], Is.EqualTo(ListingsApiFactory.TestSePayMerchantId));
            Assert.That(checkout.CheckoutFields["currency"], Is.EqualTo("VND"));
            Assert.That(checkout.CheckoutFields["order_amount"], Is.EqualTo("5000000"));
            Assert.That(checkout.CheckoutFields["operation"], Is.EqualTo("PURCHASE"));
            Assert.That(checkout.CheckoutFields["order_invoice_number"], Is.EqualTo(checkout.TxnRef));
            Assert.That(checkout.CheckoutFields["customer_id"], Is.EqualTo(_renterId.ToString("N")));
            Assert.That(
                checkout.CheckoutFields["success_url"],
                Is.EqualTo($"https://localhost/api/v1/payments/sepay/return?booking_id={checkout.BookingId}&result=success"));
            Assert.That(checkout.CheckoutFields["signature"], Is.Not.Empty);
            Assert.That(checkout.ExpiresAt, Is.GreaterThan(DateTime.UtcNow.AddMinutes(10)));
        });

        await using var scope = _factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var booking = await dbContext.Bookings.SingleAsync(entry => entry.Id == checkout.BookingId);
        var payment = await dbContext.Payments.SingleAsync(entry => entry.Id == checkout.PaymentId);
        Assert.Multiple(() =>
        {
            Assert.That(booking.Status, Is.EqualTo(BookingStatus.PendingPayment));
            Assert.That(booking.RenterId, Is.EqualTo(_renterId));
            Assert.That(booking.Amount, Is.EqualTo(5_000_000));
            Assert.That(payment.Status, Is.EqualTo(PaymentStatus.Pending));
            Assert.That(payment.TxnRef, Is.EqualTo(checkout.TxnRef));
            Assert.That(payment.Amount, Is.EqualTo(5_000_000));
        });

        var detailResponse = await GetBookingAsync(token, checkout.BookingId);
        Assert.That(detailResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var detail = (await detailResponse.Content.ReadFromJsonAsync<BookingDetailDto>(ApiJson.Options))!;
        Assert.Multiple(() =>
        {
            Assert.That(detail.BookingId, Is.EqualTo(checkout.BookingId));
            Assert.That(detail.Status, Is.EqualTo(BookingStatus.PendingPayment));
            Assert.That(detail.PaymentStatus, Is.EqualTo(PaymentStatus.Pending));
            Assert.That(detail.TxnRef, Is.EqualTo(checkout.TxnRef));
        });
    }

    [Test]
    public async Task GetBooking_AnotherRenter_ReturnsNotFound()
    {
        var checkout = await CreateCheckoutAsync(await AccessTokenAsync(), TestListingsSeed.IdFor(4));

        var response = await GetBookingAsync(await AccessTokenAsync("secondary@example.test"), checkout.BookingId);

        await AssertProblemAsync(response, HttpStatusCode.NotFound, "booking_not_found");
    }

    [Test]
    public async Task GetBookings_Anonymous_ReturnsUnauthorized()
    {
        // Arrange: the shared client has no default authorization header.
        // Act
        using var response = await _client.GetAsync("/api/v1/bookings");

        // Assert
        await AssertProblemAsync(response, HttpStatusCode.Unauthorized, "unauthorized");
    }

    [Test]
    public async Task GetBookings_NoBookings_ReturnsEmptyJsonArray()
    {
        // Arrange
        var token = await AccessTokenAsync();

        // Act
        using var response = await GetBookingsAsync(token);

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/json"));
        });
        Assert.That(await response.Content.ReadAsStringAsync(), Is.EqualTo("[]"));
    }

    [Test]
    public async Task GetBookings_TwoRenters_ReturnsOnlyEachRentersBookings()
    {
        // Arrange: exercise the real checkout, repository and SQLite database for both renters.
        var token = await AccessTokenAsync();
        var otherToken = await AccessTokenAsync("secondary@example.test");
        var first = await CreateCheckoutAsync(token, TestListingsSeed.IdFor(4));
        var second = await CreateCheckoutAsync(otherToken, await AddListingAsync(deposit: 2_000_000));

        // Act
        using var firstResponse = await GetBookingsAsync(token);
        using var secondResponse = await GetBookingsAsync(otherToken);

        // Assert
        Assert.That(firstResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(secondResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var firstBookings = (await firstResponse.Content.ReadFromJsonAsync<BookingDetailDto[]>(ApiJson.Options))!;
        var secondBookings = (await secondResponse.Content.ReadFromJsonAsync<BookingDetailDto[]>(ApiJson.Options))!;
        Assert.Multiple(() =>
        {
            Assert.That(firstBookings.Select(booking => booking.BookingId), Is.EqualTo(new[] { first.BookingId }));
            Assert.That(secondBookings.Select(booking => booking.BookingId), Is.EqualTo(new[] { second.BookingId }));
        });
    }

    [Test]
    public async Task GetBookings_MixedStatuses_ReturnsAllNewestFirstWithStableTiesAndDetailFields()
    {
        // Arrange: insert out of order, including equal timestamps and a booking without payments.
        var token = await AccessTokenAsync();
        var createdAt = new DateTime(2026, 1, 1, 10, 0, 0, DateTimeKind.Utc);
        var cases = new (int Id, BookingStatus Status, PaymentStatus? PaymentStatus, DateTime CreatedAt)[]
        {
            (3, BookingStatus.Deposited, PaymentStatus.Succeeded, createdAt.AddMinutes(2)),
            (5, BookingStatus.Expired, null, createdAt.AddMinutes(-1)),
            (2, BookingStatus.Cancelled, PaymentStatus.Failed, createdAt.AddMinutes(2)),
            (4, BookingStatus.PendingPayment, PaymentStatus.Pending, createdAt.AddMinutes(3)),
            (1, BookingStatus.Expired, PaymentStatus.Expired, createdAt.AddMinutes(1))
        };
        var expected = new List<BookingDetailDto>();
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            foreach (var item in cases)
            {
                var listingId = await AddListingAsync(deposit: 2_000_000);
                var booking = new Booking
                {
                    Id = Guid.Parse($"bbbbbbbb-0000-0000-0000-{item.Id:D12}"),
                    ListingId = listingId,
                    RenterId = _renterId,
                    Amount = 1_000_000 + item.Id * 100_000,
                    Currency = "VND",
                    Status = item.Status,
                    CreatedAt = item.CreatedAt,
                    ExpiresAt = item.CreatedAt.AddMinutes(15),
                    DepositedAt = item.Status == BookingStatus.Deposited ? item.CreatedAt.AddMinutes(1) : null,
                    ClosedAt = item.Status is BookingStatus.Cancelled or BookingStatus.Expired
                        ? item.CreatedAt.AddMinutes(15) : null
                };
                dbContext.Bookings.Add(booking);
                string? txnRef = null;
                if (item.PaymentStatus is { } paymentStatus)
                {
                    txnRef = $"latest-{item.Id}";
                    // The projection must select the latest payment, not the first inserted payment.
                    dbContext.Payments.AddRange(
                        new Payment
                        {
                            Id = Guid.NewGuid(),
                            BookingId = booking.Id,
                            TxnRef = $"older-{item.Id}",
                            Amount = booking.Amount,
                            Currency = booking.Currency,
                            Status = PaymentStatus.Failed,
                            CreatedAt = booking.CreatedAt,
                            ExpiresAt = booking.ExpiresAt
                        },
                        new Payment
                        {
                            Id = Guid.NewGuid(),
                            BookingId = booking.Id,
                            TxnRef = txnRef,
                            Amount = booking.Amount,
                            Currency = booking.Currency,
                            Status = paymentStatus,
                            CreatedAt = booking.CreatedAt.AddMinutes(1),
                            ExpiresAt = booking.ExpiresAt
                        });
                }

                expected.Add(new BookingDetailDto(
                    booking.Id, listingId, "Deposit test listing", "1 Deposit Street",
                    booking.Amount, booking.Currency, item.Status, item.PaymentStatus, txnRef,
                    booking.CreatedAt, booking.ExpiresAt, booking.DepositedAt));
            }

            await dbContext.SaveChangesAsync();
        }

        // Act
        using var response = await GetBookingsAsync(token);

        // Assert: compare every DTO field to seeded data, then to the existing detail endpoint.
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var bookings = (await response.Content.ReadFromJsonAsync<BookingDetailDto[]>(ApiJson.Options))!;
        Assert.That(bookings, Is.EqualTo(new[] { expected[3], expected[2], expected[0], expected[4], expected[1] }));
        foreach (var booking in bookings)
        {
            using var detailResponse = await GetBookingAsync(token, booking.BookingId);
            Assert.That(detailResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            var detail = await detailResponse.Content.ReadFromJsonAsync<BookingDetailDto>(ApiJson.Options);
            Assert.That(booking, Is.EqualTo(detail));
        }
    }

    [Test]
    public async Task GetBookings_AnotherRentersDemoDeposit_IgnoresRenterIdQueryAndDoesNotExposeDeposit()
    {
        // Arrange: persist a real Development-only simulated deposit.
        var token = await AccessTokenAsync();
        using var created = await PostDemoCheckoutAsync(token, TestListingsSeed.IdFor(4));
        Assert.That(created.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var checkout = (await created.Content.ReadFromJsonAsync<DepositCheckoutDto>(ApiJson.Options))!;
        var otherToken = await AccessTokenAsync("secondary@example.test");

        // Act: a supplied renter id must never override the authenticated identity.
        using var ownResponse = await GetBookingsAsync(token, $"?renterId={SecondaryId}");
        using var otherResponse = await GetBookingsAsync(otherToken, $"?renterId={_renterId}");

        // Assert
        Assert.That(ownResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(otherResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var ownBookings = (await ownResponse.Content.ReadFromJsonAsync<BookingDetailDto[]>(ApiJson.Options))!;
        Assert.That(ownBookings, Has.Length.EqualTo(1));
        Assert.Multiple(() =>
        {
            Assert.That(ownBookings[0].BookingId, Is.EqualTo(checkout.BookingId));
            Assert.That(ownBookings[0].Status, Is.EqualTo(BookingStatus.Deposited));
            Assert.That(ownBookings[0].PaymentStatus, Is.EqualTo(PaymentStatus.Succeeded));
            Assert.That(ownBookings[0].TxnRef, Is.EqualTo(checkout.TxnRef));
            Assert.That(ownBookings[0].TxnRef, Does.StartWith("demo-"));
        });
        Assert.That(await otherResponse.Content.ReadAsStringAsync(), Is.EqualTo("[]"));
    }

    [Test]
    public async Task CreateBooking_DuplicateRenter_ReturnsActiveBookingExists()
    {
        var token = await AccessTokenAsync();
        var listingId = TestListingsSeed.IdFor(4);
        await CreateCheckoutAsync(token, listingId);

        var response = await PostCheckoutAsync(token, listingId);

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "active_booking_exists");
    }

    [Test]
    public async Task CreateBooking_OtherRenter_ReturnsListingAlreadyReserved()
    {
        await CreateCheckoutAsync(await AccessTokenAsync(), TestListingsSeed.IdFor(4));

        var response = await PostCheckoutAsync(
            await AccessTokenAsync("secondary@example.test"),
            TestListingsSeed.IdFor(4));

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "listing_already_reserved");
    }

    [Test]
    public async Task CreateBooking_ConcurrentRenters_OnlyOneReserves()
    {
        var firstToken = await AccessTokenAsync();
        var secondToken = await AccessTokenAsync("secondary@example.test");
        var listingId = TestListingsSeed.IdFor(4);

        var responses = await Task.WhenAll(
            PostCheckoutAsync(firstToken, listingId),
            PostCheckoutAsync(secondToken, listingId));

        var created = responses.Where(response => response.StatusCode == HttpStatusCode.Created).ToList();
        var conflicts = responses.Where(response => response.StatusCode == HttpStatusCode.Conflict).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(created, Has.Count.EqualTo(1));
            Assert.That(conflicts, Has.Count.EqualTo(1));
        });
        await AssertProblemAsync(conflicts[0], HttpStatusCode.Conflict, "listing_already_reserved");

        await using var scope = _factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var activeBookings = await dbContext.Bookings
            .CountAsync(booking => booking.ListingId == listingId
                && (booking.Status == BookingStatus.PendingPayment
                    || booking.Status == BookingStatus.Deposited));
        Assert.That(activeBookings, Is.EqualTo(1));
    }

    [Test]
    public async Task CreateBooking_AfterCancelledPayment_AllowsRetryWithNewTxnRef()
    {
        var token = await AccessTokenAsync();
        var listingId = TestListingsSeed.IdFor(4);
        var first = await CreateCheckoutAsync(token, listingId);

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await dbContext.Payments
                .Where(payment => payment.Id == first.PaymentId)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(payment => payment.Status, PaymentStatus.Failed)
                    .SetProperty(payment => payment.FailureCode, "24"));
            await dbContext.Bookings
                .Where(booking => booking.Id == first.BookingId)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(booking => booking.Status, BookingStatus.Cancelled)
                    .SetProperty(booking => booking.ClosedAt, DateTime.UtcNow));
        }

        var retry = await CreateCheckoutAsync(token, listingId);

        Assert.That(retry.BookingId, Is.Not.EqualTo(first.BookingId));
        Assert.That(retry.TxnRef, Is.Not.EqualTo(first.TxnRef));
    }

    [Test]
    public async Task CreateDemoBooking_WithoutGatewayCredentials_CreatesDepositedBookingAndRoundTrips()
    {
        // Arrange: credentials are explicitly blank only in the Development factory.
        var gatewayOptions = _demoFactory.Services.GetRequiredService<SePayOptions>();
        Assert.Multiple(() =>
        {
            Assert.That(gatewayOptions.MerchantId, Is.Empty);
            Assert.That(gatewayOptions.SecretKey, Is.Empty);
            Assert.That(gatewayOptions.ReturnBaseUrl, Is.Empty);
            Assert.That(gatewayOptions.IsConfigured, Is.False);
            Assert.That(_factory.Services.GetRequiredService<SePayOptions>().IsConfigured, Is.True);
        });
        var token = await AccessTokenAsync();
        var listingId = TestListingsSeed.IdFor(4);
        var before = DateTime.UtcNow;

        // Act: only the explicit POST creates the demo deposit.
        var response = await PostDemoCheckoutAsync(token, listingId);
        var after = DateTime.UtcNow;

        // Assert: the same save persists both terminal states without notifications.
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var checkout = (await response.Content.ReadFromJsonAsync<DepositCheckoutDto>(ApiJson.Options))!;
        Assert.Multiple(() =>
        {
            Assert.That(response.Headers.Location?.ToString(), Is.EqualTo($"/api/v1/bookings/{checkout.BookingId}"));
            Assert.That(checkout.ListingId, Is.EqualTo(listingId));
            Assert.That(checkout.Amount, Is.EqualTo(5_000_000));
            Assert.That(checkout.Currency, Is.EqualTo("VND"));
            Assert.That(checkout.PaymentUrl, Is.Empty);
            Assert.That(checkout.TxnRef, Does.StartWith("demo-"));
            Assert.That(checkout.TxnRef.Length, Is.LessThanOrEqualTo(PaymentLimits.MaximumTxnRefLength));
        });

        await using var scope = _demoFactory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var booking = await dbContext.Bookings.SingleAsync();
        var payment = await dbContext.Payments.SingleAsync();
        Assert.Multiple(() =>
        {
            Assert.That(booking.Id, Is.EqualTo(checkout.BookingId));
            Assert.That(booking.RenterId, Is.EqualTo(_renterId));
            Assert.That(booking.ListingId, Is.EqualTo(listingId));
            Assert.That(booking.Status, Is.EqualTo(BookingStatus.Deposited));
            Assert.That(booking.DepositedAt, Is.InRange(before, after));
            Assert.That(booking.DepositedAt, Is.EqualTo(booking.CreatedAt));
            Assert.That(booking.ClosedAt, Is.Null);
            Assert.That(booking.Amount, Is.EqualTo(checkout.Amount));
            Assert.That(booking.ExpiresAt, Is.EqualTo(checkout.ExpiresAt));
            Assert.That(booking.ExpiresAt, Is.GreaterThan(booking.CreatedAt));
            Assert.That(payment.Id, Is.EqualTo(checkout.PaymentId));
            Assert.That(payment.BookingId, Is.EqualTo(booking.Id));
            Assert.That(payment.Status, Is.EqualTo(PaymentStatus.Succeeded));
            Assert.That(payment.CompletedAt, Is.EqualTo(booking.DepositedAt));
            Assert.That(payment.CompletedAt, Is.EqualTo(payment.CreatedAt));
            Assert.That(payment.TxnRef, Is.EqualTo(checkout.TxnRef));
            Assert.That(payment.ProviderTransactionId, Is.EqualTo(checkout.TxnRef));
            Assert.That(payment.Amount, Is.EqualTo(checkout.Amount));
            Assert.That(payment.Currency, Is.EqualTo(checkout.Currency));
            Assert.That(payment.FailureCode, Is.Null);
        });
        Assert.That(await dbContext.Notifications.CountAsync(), Is.Zero);
        Assert.That(_factory.EmailSink.Sent, Is.Empty);

        var detailResponse = await GetBookingAsync(token, checkout.BookingId, _demoClient);
        Assert.That(detailResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var detail = (await detailResponse.Content.ReadFromJsonAsync<BookingDetailDto>(ApiJson.Options))!;
        Assert.Multiple(() =>
        {
            Assert.That(detail.BookingId, Is.EqualTo(checkout.BookingId));
            Assert.That(detail.Status, Is.EqualTo(BookingStatus.Deposited));
            Assert.That(detail.PaymentStatus, Is.EqualTo(PaymentStatus.Succeeded));
            Assert.That(detail.DepositedAt, Is.EqualTo(booking.DepositedAt));
            Assert.That(detail.TxnRef, Is.EqualTo(checkout.TxnRef));
        });
    }

    [Test]
    public async Task CreateDemoBooking_DoesNotAccessGateway()
    {
        using var factory = _demoFactory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.Replace(ServiceDescriptor.Singleton<IPaymentGateway>(new UnexpectedPaymentGateway()))));
        using var client = factory.CreateClient();

        var response = await PostDemoCheckoutAsync(await AccessTokenAsync(), TestListingsSeed.IdFor(4), client);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created));
    }

    [Test]
    public async Task CreateBooking_DevelopmentWithoutCredentials_StillReturnsProviderUnavailable()
    {
        var response = await PostCheckoutAsync(
            await AccessTokenAsync(), TestListingsSeed.IdFor(4), client: _demoClient);

        await AssertProblemAsync(response, HttpStatusCode.ServiceUnavailable, "payment_provider_unavailable");
        await AssertPaymentRowCountsAsync(0);
    }

    [Test]
    public async Task CreateDemoBooking_Anonymous_ReturnsUnauthorizedWithoutMutation()
    {
        var response = await _demoClient.PostAsJsonAsync(
            "/api/v1/bookings/demo", new CreateBookingRequest(TestListingsSeed.IdFor(4)), ApiJson.Options);

        await AssertProblemAsync(response, HttpStatusCode.Unauthorized, "unauthorized");
        await AssertPaymentRowCountsAsync(0);
    }

    [TestCase("empty", HttpStatusCode.BadRequest, "invalid_listing_id")]
    [TestCase("unknown", HttpStatusCode.NotFound, "listing_not_found")]
    [TestCase("unpublished", HttpStatusCode.Conflict, "listing_not_available")]
    [TestCase("no-deposit", HttpStatusCode.Conflict, "deposit_not_available")]
    [TestCase("own", HttpStatusCode.UnprocessableEntity, "self_booking_not_allowed")]
    public async Task CreateDemoBooking_IneligibleListing_ReturnsProblemWithoutMutation(
        string scenario, HttpStatusCode status, string code)
    {
        var listingId = scenario switch
        {
            "empty" => Guid.Empty,
            "unknown" => Guid.NewGuid(),
            "unpublished" => TestListingsSeed.IdFor(20),
            "no-deposit" => await AddListingAsync(deposit: 0),
            "own" => await AddListingAsync(deposit: 2_000_000, ownerId: _renterId),
            _ => throw new ArgumentOutOfRangeException(nameof(scenario))
        };

        var response = await PostDemoCheckoutAsync(await AccessTokenAsync(), listingId);

        await AssertProblemAsync(response, status, code);
        await AssertPaymentRowCountsAsync(0);
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task CreateDemoBooking_DuplicateClicks_OnlyOneDeposit(bool concurrent)
    {
        var token = await AccessTokenAsync();
        var listingId = TestListingsSeed.IdFor(4);

        var responses = concurrent
            ? await Task.WhenAll(PostDemoCheckoutAsync(token, listingId), PostDemoCheckoutAsync(token, listingId))
            : new[] { await PostDemoCheckoutAsync(token, listingId), await PostDemoCheckoutAsync(token, listingId) };

        Assert.That(responses.Count(response => response.StatusCode == HttpStatusCode.Created), Is.EqualTo(1));
        var conflict = responses.Single(response => response.StatusCode == HttpStatusCode.Conflict);
        await AssertProblemAsync(conflict, HttpStatusCode.Conflict, "active_booking_exists");
        await AssertPaymentRowCountsAsync(1);
    }

    [Test]
    public async Task CreateDemoBooking_AnotherRenter_CannotReadOrReserveDepositedListing()
    {
        var listingId = TestListingsSeed.IdFor(4);
        var created = await PostDemoCheckoutAsync(await AccessTokenAsync(), listingId);
        Assert.That(created.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var checkout = (await created.Content.ReadFromJsonAsync<DepositCheckoutDto>(ApiJson.Options))!;
        var otherToken = await AccessTokenAsync("secondary@example.test");

        var detail = await GetBookingAsync(otherToken, checkout.BookingId, _demoClient);
        var demo = await PostDemoCheckoutAsync(otherToken, listingId);
        var real = await PostCheckoutAsync(otherToken, listingId);

        await AssertProblemAsync(detail, HttpStatusCode.NotFound, "booking_not_found");
        await AssertProblemAsync(demo, HttpStatusCode.Conflict, "listing_already_reserved");
        await AssertProblemAsync(real, HttpStatusCode.Conflict, "listing_already_reserved");
        await AssertPaymentRowCountsAsync(1);
    }

    [TestCase(false, "active_booking_exists")]
    [TestCase(true, "listing_already_reserved")]
    public async Task CreateDemoBooking_PendingRealPayment_NeverSettlesIt(bool anotherRenter, string code)
    {
        var token = await AccessTokenAsync();
        var listingId = TestListingsSeed.IdFor(4);
        var checkout = await CreateCheckoutAsync(token, listingId);
        var demoToken = anotherRenter ? await AccessTokenAsync("secondary@example.test") : token;

        var response = await PostDemoCheckoutAsync(demoToken, listingId);

        await AssertProblemAsync(response, HttpStatusCode.Conflict, code);
        await AssertPaymentRowCountsAsync(1);
        await using var scope = _factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var booking = await dbContext.Bookings.SingleAsync();
        var payment = await dbContext.Payments.SingleAsync();
        Assert.Multiple(() =>
        {
            Assert.That(booking.Id, Is.EqualTo(checkout.BookingId));
            Assert.That(booking.Status, Is.EqualTo(BookingStatus.PendingPayment));
            Assert.That(booking.DepositedAt, Is.Null);
            Assert.That(payment.Status, Is.EqualTo(PaymentStatus.Pending));
            Assert.That(payment.CompletedAt, Is.Null);
            Assert.That(payment.ProviderTransactionId, Is.Null);
            Assert.That(payment.TxnRef, Is.EqualTo(checkout.TxnRef));
        });
    }

    [TestCase("Production")]
    [TestCase("Staging")]
    public async Task CreateDemoBooking_OutsideDevelopment_ReturnsNotFoundBeforeUseCaseOrValidation(string environment)
    {
        var useCase = new UnexpectedBookingPaymentsUseCase();
        using var factory = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            builder.ConfigureTestServices(services => services.Replace(
                ServiceDescriptor.Singleton<IBookingPaymentsUseCase>(useCase)));
        });
        using var client = factory.CreateClient();
        var token = await AccessTokenAsync();

        var response = await PostDemoCheckoutAsync(token, TestListingsSeed.IdFor(4), client);
        var invalid = await PostDemoCheckoutAsync(token, Guid.Empty, client);

        Assert.Multiple(() =>
        {
            Assert.That(factory.Services.GetRequiredService<IHostEnvironment>().EnvironmentName, Is.EqualTo(environment));
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(invalid.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(useCase.DemoCalls, Is.Zero);
        });
        await AssertPaymentRowCountsAsync(0);
    }

    [Test]
    public async Task CreateDemoBooking_ExceedingLimit_ReturnsRateLimitedWithoutMutation()
    {
        using var factory = _demoFactory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.Configure<PaymentsOptions>(options => options.RateLimitPerMinute = 2)));
        using var client = factory.CreateClient();
        var token = await AccessTokenAsync();

        var first = await PostDemoCheckoutAsync(token, Guid.Empty, client);
        var second = await PostDemoCheckoutAsync(token, Guid.Empty, client);
        var third = await PostDemoCheckoutAsync(token, Guid.Empty, client);

        Assert.Multiple(() =>
        {
            Assert.That(first.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(second.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(third.Headers.RetryAfter, Is.Not.Null);
        });
        await AssertProblemAsync(third, HttpStatusCode.TooManyRequests, "payment_rate_limited");
        await AssertPaymentRowCountsAsync(0);
    }

    [Test]
    public async Task CancelDemoBooking_Anonymous_ReturnsUnauthorizedWithoutMutation()
    {
        // Arrange
        var checkout = await CreateDemoCheckoutAsync(await AccessTokenAsync(), TestListingsSeed.IdFor(4));
        var before = await ReadCancellationSnapshotAsync(checkout.BookingId);

        // Act
        using var response = await _demoClient.PostAsync($"/api/v1/bookings/demo/{checkout.BookingId}/cancel", null);

        // Assert
        await AssertProblemAsync(response, HttpStatusCode.Unauthorized, "unauthorized");
        Assert.That(await ReadCancellationSnapshotAsync(checkout.BookingId), Is.EqualTo(before));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task CancelDemoBooking_MissingOrOtherRenter_ReturnsNotFoundWithoutMutation(bool otherRenter)
    {
        // Arrange
        var token = await AccessTokenAsync();
        var checkout = await CreateDemoCheckoutAsync(token, TestListingsSeed.IdFor(4));
        var before = await ReadCancellationSnapshotAsync(checkout.BookingId);
        var callerToken = otherRenter ? await AccessTokenAsync("secondary@example.test") : token;
        var bookingId = otherRenter ? checkout.BookingId : Guid.NewGuid();
        using var request = new HttpRequestMessage(HttpMethod.Post,
            $"/api/v1/bookings/demo/{bookingId}/cancel?renterId={_renterId}")
        {
            Content = JsonContent.Create(new { renterId = _renterId, paymentStatus = "succeeded", txnRef = "demo-forged" })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", callerToken);

        // Act: neither a body nor query can override the authenticated renter.
        using var response = await _demoClient.SendAsync(request);

        // Assert
        await AssertProblemAsync(response, HttpStatusCode.NotFound, "booking_not_found");
        Assert.That(await ReadCancellationSnapshotAsync(checkout.BookingId), Is.EqualTo(before));
    }

    [TestCase("Production")]
    [TestCase("Staging")]
    public async Task CancelDemoBooking_OutsideDevelopment_ReturnsNotFoundWithoutUseCaseCall(string environment)
    {
        // Arrange
        var useCase = new UnexpectedBookingPaymentsUseCase();
        using var factory = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            builder.ConfigureTestServices(services => services.Replace(
                ServiceDescriptor.Singleton<IBookingPaymentsUseCase>(useCase)));
        });
        using var client = factory.CreateClient();
        var token = await AccessTokenAsync();
        var checkout = await CreateDemoCheckoutAsync(token, TestListingsSeed.IdFor(4));
        var before = await ReadCancellationSnapshotAsync(checkout.BookingId);

        // Act
        using var response = await PostCancelDemoAsync(token, checkout.BookingId, client);

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(factory.Services.GetRequiredService<IHostEnvironment>().EnvironmentName, Is.EqualTo(environment));
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(useCase.CancelDemoCalls, Is.Zero);
        });
        Assert.That(await ReadCancellationSnapshotAsync(checkout.BookingId), Is.EqualTo(before));
    }

    [Test]
    public async Task CancelDemoBooking_OwnDeposit_PersistsRefundPreservesAuditAndAllowsRebooking()
    {
        // Arrange: this gateway throws on every access, including IsConfigured.
        using var factory = _demoFactory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.Replace(ServiceDescriptor.Singleton<IPaymentGateway>(new UnexpectedPaymentGateway()))));
        using var client = factory.CreateClient();
        var token = await AccessTokenAsync();
        var listingId = TestListingsSeed.IdFor(4);
        var checkout = await CreateDemoCheckoutAsync(token, listingId);
        var original = await ReadCancellationStateAsync(checkout.BookingId);
        var before = DateTime.UtcNow;

        // Act
        using var response = await PostCancelDemoAsync(token, checkout.BookingId, client);
        var after = DateTime.UtcNow;

        // Assert: the response shape is the existing booking detail, including original deposit time.
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var detail = (await response.Content.ReadFromJsonAsync<BookingDetailDto>(ApiJson.Options))!;
        Assert.That(detail, Is.EqualTo(new BookingDetailDto(
            checkout.BookingId, listingId, checkout.ListingTitle, checkout.ListingAddress,
            checkout.Amount, checkout.Currency, BookingStatus.Cancelled, PaymentStatus.Refunded,
            checkout.TxnRef, original.Booking.CreatedAt, checkout.ExpiresAt, original.Booking.DepositedAt)));
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.That(json.RootElement.GetProperty("paymentStatus").GetString(), Is.EqualTo("refunded"));

        var persisted = await ReadCancellationStateAsync(checkout.BookingId);
        Assert.Multiple(() =>
        {
            Assert.That(persisted.Booking.Status, Is.EqualTo(BookingStatus.Cancelled));
            Assert.That(persisted.Booking.ClosedAt, Is.InRange(before, after));
            Assert.That(persisted.Booking.DepositedAt, Is.EqualTo(original.Booking.DepositedAt));
            Assert.That(persisted.Booking.Amount, Is.EqualTo(original.Booking.Amount));
            Assert.That(persisted.Payment.Status, Is.EqualTo(PaymentStatus.Refunded));
        });
        // Only these three fields may change across the complete persisted entities.
        original.Booking.Status = BookingStatus.Cancelled;
        original.Booking.ClosedAt = persisted.Booking.ClosedAt;
        original.Payment.Status = PaymentStatus.Refunded;
        Assert.That(JsonSerializer.Serialize(persisted.Booking), Is.EqualTo(JsonSerializer.Serialize(original.Booking)));
        Assert.That(JsonSerializer.Serialize(persisted.Payment), Is.EqualTo(JsonSerializer.Serialize(original.Payment)));

        using var listResponse = await GetBookingsAsync(token);
        using var detailResponse = await GetBookingAsync(token, checkout.BookingId);
        Assert.That(listResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(detailResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await listResponse.Content.ReadFromJsonAsync<BookingDetailDto[]>(ApiJson.Options), Is.EqualTo(new[] { detail }));
        Assert.That(await detailResponse.Content.ReadFromJsonAsync<BookingDetailDto>(ApiJson.Options), Is.EqualTo(detail));
        await AssertPaymentRowCountsAsync(1);

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.That((await db.Listings.FindAsync(listingId))!.Status, Is.EqualTo(ListingStatus.Published));
        }

        var replacement = await CreateDemoCheckoutAsync(token, listingId);
        Assert.Multiple(() =>
        {
            Assert.That(replacement.BookingId, Is.Not.EqualTo(checkout.BookingId));
            Assert.That(replacement.TxnRef, Is.Not.EqualTo(checkout.TxnRef));
            Assert.That(_factory.EmailSink.Sent, Is.Empty);
        });
        await AssertPaymentRowCountsAsync(2);
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task CancelDemoBooking_RepeatedOrConcurrent_ReturnsSameRefundWithoutExtraWrites(bool concurrent)
    {
        // Arrange
        var token = await AccessTokenAsync();
        var checkout = await CreateDemoCheckoutAsync(token, TestListingsSeed.IdFor(4));

        // Act
        var responses = concurrent
            ? await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => PostCancelDemoAsync(token, checkout.BookingId)))
            : new[] { await PostCancelDemoAsync(token, checkout.BookingId), await PostCancelDemoAsync(token, checkout.BookingId) };

        // Assert
        foreach (var response in responses)
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        }
        var bodies = await Task.WhenAll(responses.Select(response => response.Content.ReadAsStringAsync()));
        Assert.That(bodies.Distinct().Count(), Is.EqualTo(1));
        foreach (var response in responses)
        {
            response.Dispose();
        }
        var snapshot = await ReadCancellationSnapshotAsync(checkout.BookingId);
        using var repeated = await PostCancelDemoAsync(token, checkout.BookingId);
        Assert.That(repeated.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await repeated.Content.ReadAsStringAsync(), Is.EqualTo(bodies[0]));
        Assert.That(await ReadCancellationSnapshotAsync(checkout.BookingId), Is.EqualTo(snapshot));
        await AssertPaymentRowCountsAsync(1);
    }

    [TestCase(BookingStatus.PendingPayment, PaymentStatus.Pending, "demo")]
    [TestCase(BookingStatus.PendingPayment, PaymentStatus.Pending, "real")]
    [TestCase(BookingStatus.Expired, PaymentStatus.Expired, "demo")]
    [TestCase(BookingStatus.Expired, PaymentStatus.Expired, "real")]
    [TestCase(BookingStatus.Cancelled, PaymentStatus.Failed, "demo")]
    [TestCase(BookingStatus.Cancelled, PaymentStatus.Succeeded, "demo")]
    [TestCase(BookingStatus.Deposited, PaymentStatus.Refunded, "demo")]
    [TestCase(BookingStatus.Deposited, PaymentStatus.Succeeded, "mismatched-provider")]
    [TestCase(BookingStatus.Deposited, PaymentStatus.Succeeded, "missing-provider")]
    [TestCase(BookingStatus.Deposited, PaymentStatus.Succeeded, "uppercase-marker")]
    [TestCase(BookingStatus.Cancelled, PaymentStatus.Refunded, "real")]
    [TestCase(BookingStatus.Cancelled, PaymentStatus.Refunded, "mismatched-provider")]
    public async Task CancelDemoBooking_IneligiblePersistedState_ReturnsConflictWithoutMutation(
        BookingStatus bookingStatus, PaymentStatus paymentStatus, string marker)
    {
        // Arrange
        var token = await AccessTokenAsync();
        var checkout = await CreateDemoCheckoutAsync(token, TestListingsSeed.IdFor(4));
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var booking = await db.Bookings.SingleAsync();
            var payment = await db.Payments.SingleAsync();
            booking.Status = bookingStatus;
            payment.Status = paymentStatus;
            if (marker == "real")
            {
                payment.TxnRef = "real-transaction";
                payment.ProviderTransactionId = "14523176";
            }
            else if (marker == "mismatched-provider")
            {
                payment.ProviderTransactionId = "demo-other";
            }
            else if (marker == "missing-provider")
            {
                payment.ProviderTransactionId = null;
            }
            else if (marker == "uppercase-marker")
            {
                payment.TxnRef = payment.TxnRef.ToUpperInvariant();
                payment.ProviderTransactionId = payment.TxnRef;
            }
            await db.SaveChangesAsync();
        }
        var before = await ReadCancellationSnapshotAsync(checkout.BookingId);

        // Act
        using var response = await PostCancelDemoAsync(token, checkout.BookingId);

        // Assert
        await AssertProblemAsync(response, HttpStatusCode.Conflict, "booking_cancellation_not_allowed");
        Assert.That(await ReadCancellationSnapshotAsync(checkout.BookingId), Is.EqualTo(before));
        await AssertPaymentRowCountsAsync(1);
    }

    [Test]
    public async Task CancelDemoBooking_RealSucceededPayment_IgnoresForgedClientStateAndDoesNotRefund()
    {
        // Arrange: settle a real checkout through the signed callback, not a client status.
        var token = await AccessTokenAsync();
        var checkout = await CreateCheckoutAsync(token, TestListingsSeed.IdFor(4));
        using var ipnRequest = PaymentTestHelpers.CreateIpnRequest(
            PaymentTestHelpers.CreateIpnJson(checkout.TxnRef, checkout.Amount),
            requestUri: $"https://localhost{PaymentTestHelpers.IpnPath}");
        using var ipn = await _client.SendAsync(ipnRequest);
        Assert.That(ipn.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await ReadCancellationStateAsync(checkout.BookingId)).Payment.Status, Is.EqualTo(PaymentStatus.Succeeded));
        var before = await ReadCancellationSnapshotAsync(checkout.BookingId);
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/bookings/demo/{checkout.BookingId}/cancel")
        {
            Content = JsonContent.Create(new { status = "deposited", paymentStatus = "succeeded", txnRef = "demo-forged" })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // Act
        using var response = await _demoClient.SendAsync(request);

        // Assert
        await AssertProblemAsync(response, HttpStatusCode.Conflict, "booking_cancellation_not_allowed");
        Assert.That(await ReadCancellationSnapshotAsync(checkout.BookingId), Is.EqualTo(before));
    }

    [TestCase("bookings")]
    [TestCase("payments")]
    public async Task CancelDemoBooking_ConditionalUpdateFails_RollsBackBothRows(string table)
    {
        // Arrange: make the selected update affect zero rows after eligibility has passed.
        var token = await AccessTokenAsync();
        var checkout = await CreateDemoCheckoutAsync(token, TestListingsSeed.IdFor(4));
        var before = await ReadCancellationSnapshotAsync(checkout.BookingId);
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var sql = table == "bookings"
            ? "CREATE TRIGGER reject_demo_cancel BEFORE UPDATE ON bookings BEGIN SELECT RAISE(IGNORE); END;"
            : "CREATE TRIGGER reject_demo_cancel BEFORE UPDATE ON payments BEGIN SELECT RAISE(IGNORE); END;";
        await db.Database.ExecuteSqlRawAsync(sql);
        try
        {
            // Act
            using var response = await PostCancelDemoAsync(token, checkout.BookingId);

            // Assert
            await AssertProblemAsync(response, HttpStatusCode.Conflict, "booking_cancellation_not_allowed");
            Assert.That(await ReadCancellationSnapshotAsync(checkout.BookingId), Is.EqualTo(before));
        }
        finally
        {
            await db.Database.ExecuteSqlRawAsync("DROP TRIGGER reject_demo_cancel;");
        }
    }

    [TestCase("ORDER_PAID", false)]
    [TestCase("ORDER_CANCELLED", false)]
    [TestCase("ORDER_PAID", true)]
    public async Task CancelDemoBooking_LateCallback_RefundIsTerminalWithoutResurrection(string notificationType, bool wrongAmount)
    {
        // Arrange
        var token = await AccessTokenAsync();
        var checkout = await CreateDemoCheckoutAsync(token, TestListingsSeed.IdFor(4));
        using var cancelled = await PostCancelDemoAsync(token, checkout.BookingId);
        Assert.That(cancelled.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var before = await ReadCancellationSnapshotAsync(checkout.BookingId);
        var orderStatus = notificationType == "ORDER_PAID" ? "CAPTURED" : "CANCELLED";
        var txStatus = notificationType == "ORDER_PAID" ? "APPROVED" : "DECLINED";
        using var ipnRequest = PaymentTestHelpers.CreateIpnRequest(
            PaymentTestHelpers.CreateIpnJson(
                checkout.TxnRef,
                checkout.Amount + (wrongAmount ? 1 : 0),
                notificationType,
                orderStatus,
                txStatus),
            requestUri: $"https://localhost{PaymentTestHelpers.IpnPath}");

        // Act: use the configured merchant host for a valid signed callback to the same database.
        using var response = await _client.SendAsync(ipnRequest);

        // Assert: the terminal guard precedes amount validation; paid IPN reports paid_after_terminal, cancel reports already_confirmed.
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var payload = await response.Content.ReadFromJsonAsync<SePayIpnResponse>(ApiJson.Options);
        var expectedStatus = notificationType == "ORDER_PAID" ? "paid_after_terminal" : "already_confirmed";
        Assert.That(payload!.Status, Is.EqualTo(expectedStatus));
        Assert.That(await ReadCancellationSnapshotAsync(checkout.BookingId), Is.EqualTo(before));
        await AssertPaymentRowCountsAsync(1);
    }

    [Test]
    public async Task CancelDemoBooking_ExceedingPaymentLimit_ReturnsRateLimitedWithoutMutation()
    {
        // Arrange
        var token = await AccessTokenAsync();
        var checkout = await CreateDemoCheckoutAsync(token, TestListingsSeed.IdFor(4));
        var before = await ReadCancellationSnapshotAsync(checkout.BookingId);
        using var factory = _demoFactory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.Configure<PaymentsOptions>(options => options.RateLimitPerMinute = 1)));
        using var client = factory.CreateClient();
        using var consumeLimit = await PostCancelDemoAsync(token, Guid.NewGuid(), client);
        Assert.That(consumeLimit.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));

        // Act
        using var response = await PostCancelDemoAsync(token, checkout.BookingId, client);

        // Assert
        await AssertProblemAsync(response, HttpStatusCode.TooManyRequests, "payment_rate_limited");
        Assert.That(response.Headers.RetryAfter, Is.Not.Null);
        Assert.That(await ReadCancellationSnapshotAsync(checkout.BookingId), Is.EqualTo(before));
    }

    [Test]
    public async Task CancelDemoBooking_LatestPaymentIsReal_DoesNotRefundOlderDemoPayment()
    {
        // Arrange
        var token = await AccessTokenAsync();
        var checkout = await CreateDemoCheckoutAsync(token, TestListingsSeed.IdFor(4));
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var original = await db.Payments.AsNoTracking().SingleAsync();
        db.Payments.Add(new Payment
        {
            Id = Guid.NewGuid(),
            BookingId = checkout.BookingId,
            TxnRef = "later-real-payment",
            ProviderTransactionId = "14523176",
            Amount = checkout.Amount,
            Status = PaymentStatus.Succeeded,
            CreatedAt = original.CreatedAt.AddSeconds(1),
            CompletedAt = original.CreatedAt.AddSeconds(2),
            ExpiresAt = checkout.ExpiresAt
        });
        await db.SaveChangesAsync();

        // Act: also call the adapter directly to verify its own transactional revalidation.
        using var response = await PostCancelDemoAsync(token, checkout.BookingId);
        var applied = await new BookingRepository(db).TryCancelDemoBookingAsync(
            _renterId, checkout.BookingId, DateTime.UtcNow, CancellationToken.None);

        // Assert
        await AssertProblemAsync(response, HttpStatusCode.Conflict, "booking_cancellation_not_allowed");
        Assert.That(applied, Is.False);
        Assert.That(await db.Payments.CountAsync(payment => payment.Status == PaymentStatus.Succeeded), Is.EqualTo(2));
        var booking = await db.Bookings.AsNoTracking().SingleAsync();
        Assert.Multiple(() =>
        {
            Assert.That(booking.Status, Is.EqualTo(BookingStatus.Deposited));
            Assert.That(booking.ClosedAt, Is.Null);
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task CancelDemoBooking_AdapterMissingOrOtherRenter_DoesNotMutate(bool otherRenter)
    {
        // Arrange
        var checkout = await CreateDemoCheckoutAsync(await AccessTokenAsync(), TestListingsSeed.IdFor(4));
        var before = await ReadCancellationSnapshotAsync(checkout.BookingId);
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        // Act
        var applied = await new BookingRepository(db).TryCancelDemoBookingAsync(
            otherRenter ? SecondaryId : _renterId,
            otherRenter ? checkout.BookingId : Guid.NewGuid(), DateTime.UtcNow, CancellationToken.None);

        // Assert
        Assert.That(applied, Is.False);
        Assert.That(await ReadCancellationSnapshotAsync(checkout.BookingId), Is.EqualTo(before));
    }

    [Test]
    public async Task AllowRefundedPaymentStatus_UpgradeThenRefund_RejectsDowngradeWithoutAuditChanges()
    {
        // Arrange: this isolated in-memory SQLite database never touches the running API database.
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        await using var db = new AppDbContext(options);
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync("20261201082533_AddBookingsAndPayments");
        var renter = await TestUsersSeed.SeedAsync(db);
        await TestListingsSeed.SeedAsync(db);
        var now = DateTime.UtcNow;
        var booking = new Booking
        {
            Id = Guid.NewGuid(), ListingId = TestListingsSeed.IdFor(4), RenterId = renter.Id,
            Amount = 5_000_000, Status = BookingStatus.Deposited,
            CreatedAt = now, DepositedAt = now, ExpiresAt = now.AddMinutes(15)
        };
        var payment = new Payment
        {
            Id = Guid.NewGuid(), BookingId = booking.Id, TxnRef = "demo-migration-test",
            ProviderTransactionId = "demo-migration-test", Amount = booking.Amount,
            Status = PaymentStatus.Succeeded, CreatedAt = now, CompletedAt = now,
            ExpiresAt = booking.ExpiresAt
        };
        db.Bookings.Add(booking);
        db.Payments.Add(payment);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var before = JsonSerializer.Serialize(await db.Payments.AsNoTracking().SingleAsync());

        // Act
        await migrator.MigrateAsync();

        // Assert: migration keeps every payment field and the original CHECK still rejects unknown values.
        Assert.That(JsonSerializer.Serialize(await db.Payments.AsNoTracking().SingleAsync()), Is.EqualTo(before));
        Assert.That(await db.Bookings.CountAsync(), Is.EqualTo(1));
        Assert.ThrowsAsync<SqliteException>(async () =>
            await db.Database.ExecuteSqlRawAsync("UPDATE payments SET status = 'unknown';"));
        var applied = await new BookingRepository(db).TryCancelDemoBookingAsync(
            renter.Id, booking.Id, now.AddMinutes(1), CancellationToken.None);
        Assert.That(applied, Is.True);
        var refunded = await db.Payments.AsNoTracking().SingleAsync();
        Assert.Multiple(() =>
        {
            Assert.That(refunded.Status, Is.EqualTo(PaymentStatus.Refunded));
            Assert.That(refunded.CompletedAt, Is.EqualTo(payment.CompletedAt));
            Assert.That(refunded.ProviderTransactionId, Is.EqualTo(payment.ProviderTransactionId));
        });
        var cancelled = await db.Bookings.AsNoTracking().SingleAsync();
        Assert.That(cancelled.Status, Is.EqualTo(BookingStatus.Cancelled));

        // Arrange: snapshot all persisted refund and audit fields before attempting recovery.
        var paymentBeforeDowngrade = JsonSerializer.Serialize(refunded);
        var bookingBeforeDowngrade = JsonSerializer.Serialize(cancelled);
        var migrationsBeforeDowngrade = (await db.Database.GetAppliedMigrationsAsync()).ToArray();

        // Act
        var exception = Assert.ThrowsAsync<NotSupportedException>(async () =>
            await migrator.MigrateAsync("20261201082533_AddBookingsAndPayments"));

        // Assert
        Assert.That(exception!.Message, Does.Contain("irreversible").And.Contain("verified pre-migration backup"));
        Assert.That(JsonSerializer.Serialize(await db.Payments.AsNoTracking().SingleAsync()),
            Is.EqualTo(paymentBeforeDowngrade));
        Assert.That(JsonSerializer.Serialize(await db.Bookings.AsNoTracking().SingleAsync()),
            Is.EqualTo(bookingBeforeDowngrade));
        Assert.That(await db.Database.GetAppliedMigrationsAsync(), Is.EqualTo(migrationsBeforeDowngrade));
    }

    [Test]
    public async Task ResumeCheckout_Anonymous_ReturnsUnauthorized()
    {
        using var response = await _client.PostAsync($"/api/v1/bookings/{Guid.NewGuid()}/checkout", null);

        await AssertProblemAsync(response, HttpStatusCode.Unauthorized, "unauthorized");
    }

    [Test]
    public async Task ResumeCheckout_PendingBooking_ReturnsOkWithSignedCheckoutFieldsAndSameTxnRef()
    {
        var token = await AccessTokenAsync();
        var listingId = TestListingsSeed.IdFor(4);
        var original = await CreateCheckoutAsync(token, listingId);

        using var response = await PostResumeCheckoutAsync(token, original.BookingId);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var resumed = (await response.Content.ReadFromJsonAsync<DepositCheckoutDto>(ApiJson.Options))!;
        Assert.Multiple(() =>
        {
            Assert.That(resumed.BookingId, Is.EqualTo(original.BookingId));
            Assert.That(resumed.PaymentId, Is.EqualTo(original.PaymentId));
            Assert.That(resumed.TxnRef, Is.EqualTo(original.TxnRef));
            Assert.That(resumed.Amount, Is.EqualTo(original.Amount));
            Assert.That(resumed.Currency, Is.EqualTo(original.Currency));
            Assert.That(resumed.ListingId, Is.EqualTo(original.ListingId));
            Assert.That(resumed.ListingTitle, Is.EqualTo(original.ListingTitle));
            Assert.That(resumed.ListingAddress, Is.EqualTo(original.ListingAddress));
            Assert.That(resumed.ExpiresAt, Is.EqualTo(original.ExpiresAt));
            Assert.That(resumed.PaymentUrl, Is.EqualTo("https://pay-sandbox.sepay.vn/v1/checkout/init"));
            Assert.That(resumed.CheckoutFields, Is.Not.Null);
            Assert.That(resumed.CheckoutFields!["merchant"], Is.EqualTo(ListingsApiFactory.TestSePayMerchantId));
            Assert.That(resumed.CheckoutFields["currency"], Is.EqualTo("VND"));
            Assert.That(resumed.CheckoutFields["order_amount"], Is.EqualTo("5000000"));
            Assert.That(resumed.CheckoutFields["operation"], Is.EqualTo("PURCHASE"));
            Assert.That(resumed.CheckoutFields["order_invoice_number"], Is.EqualTo(original.TxnRef));
            Assert.That(resumed.CheckoutFields["customer_id"], Is.EqualTo(_renterId.ToString("N")));
            Assert.That(
                resumed.CheckoutFields["success_url"],
                Is.EqualTo($"https://localhost/api/v1/payments/sepay/return?booking_id={original.BookingId}&result=success"));
            Assert.That(resumed.CheckoutFields["signature"], Is.Not.Empty);
        });
        await AssertPaymentRowCountsAsync(1);
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task ResumeCheckout_UnknownOrAnotherRenter_ReturnsBookingNotFound(bool otherRenter)
    {
        var token = await AccessTokenAsync();
        var checkout = await CreateCheckoutAsync(token, TestListingsSeed.IdFor(4));
        var callerToken = otherRenter ? await AccessTokenAsync("secondary@example.test") : token;
        var bookingId = otherRenter ? checkout.BookingId : Guid.NewGuid();

        using var response = await PostResumeCheckoutAsync(callerToken, bookingId);

        await AssertProblemAsync(response, HttpStatusCode.NotFound, "booking_not_found");
    }

    [TestCase(BookingStatus.Deposited, PaymentStatus.Succeeded)]
    [TestCase(BookingStatus.Cancelled, PaymentStatus.Failed)]
    public async Task ResumeCheckout_DepositedOrCancelledBooking_ReturnsBookingNotPayable(
        BookingStatus bookingStatus, PaymentStatus paymentStatus)
    {
        var token = await AccessTokenAsync();
        var checkout = await CreateCheckoutAsync(token, TestListingsSeed.IdFor(4));
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Bookings
                .Where(booking => booking.Id == checkout.BookingId)
                .ExecuteUpdateAsync(setters => setters.SetProperty(booking => booking.Status, bookingStatus));
            await db.Payments
                .Where(payment => payment.Id == checkout.PaymentId)
                .ExecuteUpdateAsync(setters => setters.SetProperty(payment => payment.Status, paymentStatus));
        }

        using var response = await PostResumeCheckoutAsync(token, checkout.BookingId);

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "booking_not_payable");
    }

    [Test]
    public async Task ResumeCheckout_ExpiredPendingBooking_ReturnsBookingExpired()
    {
        var token = await AccessTokenAsync();
        var checkout = await CreateCheckoutAsync(token, TestListingsSeed.IdFor(4));
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Bookings
                .Where(booking => booking.Id == checkout.BookingId)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(booking => booking.CreatedAt, DateTime.UtcNow.AddMinutes(-20))
                    .SetProperty(booking => booking.ExpiresAt, DateTime.UtcNow.AddMinutes(-1)));
        }

        using var response = await PostResumeCheckoutAsync(token, checkout.BookingId);

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "booking_expired");
    }

    [Test]
    public async Task ResumeCheckout_UnconfiguredGateway_ReturnsPaymentProviderUnavailable()
    {
        var token = await AccessTokenAsync();
        var checkout = await CreateCheckoutAsync(token, TestListingsSeed.IdFor(4));

        using var response = await PostResumeCheckoutAsync(token, checkout.BookingId, _demoClient);

        await AssertProblemAsync(response, HttpStatusCode.ServiceUnavailable, "payment_provider_unavailable");
    }

    [Test]
    public async Task CancelPendingBooking_Anonymous_ReturnsUnauthorized()
    {
        using var response = await _client.PostAsync($"/api/v1/bookings/{Guid.NewGuid()}/cancel", null);

        await AssertProblemAsync(response, HttpStatusCode.Unauthorized, "unauthorized");
    }

    [Test]
    public async Task CancelPendingBooking_OwnPendingBooking_CancelsMarksPaymentFailedAndReleasesListing()
    {
        var token = await AccessTokenAsync();
        var listingId = TestListingsSeed.IdFor(4);
        var checkout = await CreateCheckoutAsync(token, listingId);
        var before = DateTime.UtcNow;

        using var response = await PostCancelPendingAsync(token, checkout.BookingId);
        var after = DateTime.UtcNow;

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var detail = (await response.Content.ReadFromJsonAsync<BookingDetailDto>(ApiJson.Options))!;
        Assert.Multiple(() =>
        {
            Assert.That(detail.BookingId, Is.EqualTo(checkout.BookingId));
            Assert.That(detail.Status, Is.EqualTo(BookingStatus.Cancelled));
            Assert.That(detail.PaymentStatus, Is.EqualTo(PaymentStatus.Failed));
            Assert.That(detail.TxnRef, Is.EqualTo(checkout.TxnRef));
        });

        var persisted = await ReadCancellationStateAsync(checkout.BookingId);
        Assert.Multiple(() =>
        {
            Assert.That(persisted.Booking.Status, Is.EqualTo(BookingStatus.Cancelled));
            Assert.That(persisted.Booking.ClosedAt, Is.InRange(before, after));
            Assert.That(persisted.Payment.Status, Is.EqualTo(PaymentStatus.Failed));
            Assert.That(persisted.Payment.CompletedAt, Is.InRange(before, after));
        });

        var otherToken = await AccessTokenAsync("secondary@example.test");
        var replacement = await CreateCheckoutAsync(otherToken, listingId);
        Assert.That(replacement.BookingId, Is.Not.EqualTo(checkout.BookingId));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task CancelPendingBooking_UnknownOrAnotherRenter_ReturnsBookingNotFound(bool otherRenter)
    {
        var token = await AccessTokenAsync();
        var checkout = await CreateCheckoutAsync(token, TestListingsSeed.IdFor(4));
        var callerToken = otherRenter ? await AccessTokenAsync("secondary@example.test") : token;
        var bookingId = otherRenter ? checkout.BookingId : Guid.NewGuid();

        using var response = await PostCancelPendingAsync(callerToken, bookingId);

        await AssertProblemAsync(response, HttpStatusCode.NotFound, "booking_not_found");
    }

    [Test]
    public async Task CancelPendingBooking_OwnDepositedBooking_CancelsKeepsSucceededPaymentAndReleasesListing()
    {
        var token = await AccessTokenAsync();
        var listingId = TestListingsSeed.IdFor(4);
        var checkout = await CreateCheckoutAsync(token, listingId);
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var depositedAt = DateTime.UtcNow;
            await db.Bookings
                .Where(booking => booking.Id == checkout.BookingId)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(booking => booking.Status, BookingStatus.Deposited)
                    .SetProperty(booking => booking.DepositedAt, depositedAt));
            await db.Payments
                .Where(payment => payment.Id == checkout.PaymentId)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(payment => payment.Status, PaymentStatus.Succeeded)
                    .SetProperty(payment => payment.CompletedAt, depositedAt));
        }

        var before = DateTime.UtcNow;
        using var response = await PostCancelPendingAsync(token, checkout.BookingId);
        var after = DateTime.UtcNow;

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var detail = (await response.Content.ReadFromJsonAsync<BookingDetailDto>(ApiJson.Options))!;
        Assert.Multiple(() =>
        {
            Assert.That(detail.BookingId, Is.EqualTo(checkout.BookingId));
            Assert.That(detail.Status, Is.EqualTo(BookingStatus.Cancelled));
            Assert.That(detail.PaymentStatus, Is.EqualTo(PaymentStatus.Succeeded));
            Assert.That(detail.TxnRef, Is.EqualTo(checkout.TxnRef));
        });

        var persisted = await ReadCancellationStateAsync(checkout.BookingId);
        Assert.Multiple(() =>
        {
            Assert.That(persisted.Booking.Status, Is.EqualTo(BookingStatus.Cancelled));
            Assert.That(persisted.Booking.ClosedAt, Is.InRange(before, after));
            Assert.That(persisted.Payment.Status, Is.EqualTo(PaymentStatus.Succeeded));
        });

        var otherToken = await AccessTokenAsync("secondary@example.test");
        var replacement = await CreateCheckoutAsync(otherToken, listingId);
        Assert.That(replacement.BookingId, Is.Not.EqualTo(checkout.BookingId));
    }

    [TestCase(BookingStatus.Cancelled, PaymentStatus.Failed)]
    [TestCase(BookingStatus.Expired, PaymentStatus.Expired)]
    public async Task CancelPendingBooking_AlreadyCancelledOrExpired_ReturnsBookingCancellationNotAllowed(
        BookingStatus bookingStatus, PaymentStatus paymentStatus)
    {
        var token = await AccessTokenAsync();
        var checkout = await CreateCheckoutAsync(token, TestListingsSeed.IdFor(4));
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Bookings
                .Where(booking => booking.Id == checkout.BookingId)
                .ExecuteUpdateAsync(setters => setters.SetProperty(booking => booking.Status, bookingStatus));
            await db.Payments
                .Where(payment => payment.Id == checkout.PaymentId)
                .ExecuteUpdateAsync(setters => setters.SetProperty(payment => payment.Status, paymentStatus));
        }

        using var response = await PostCancelPendingAsync(token, checkout.BookingId);

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "booking_cancellation_not_allowed");
    }

    private async Task<HttpResponseMessage> PostCancelPendingAsync(
        string token, Guid bookingId, HttpClient? client = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/bookings/{bookingId}/cancel");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await (client ?? _client).SendAsync(request);
    }

    private async Task<HttpResponseMessage> PostResumeCheckoutAsync(
        string token, Guid bookingId, HttpClient? client = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/bookings/{bookingId}/checkout");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await (client ?? _client).SendAsync(request);
    }

    private async Task<DepositCheckoutDto> CreateDemoCheckoutAsync(string token, Guid listingId)
    {
        using var response = await PostDemoCheckoutAsync(token, listingId);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        return (await response.Content.ReadFromJsonAsync<DepositCheckoutDto>(ApiJson.Options))!;
    }

    private async Task<HttpResponseMessage> PostCancelDemoAsync(string token, Guid bookingId, HttpClient? client = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/bookings/demo/{bookingId}/cancel");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await (client ?? _demoClient).SendAsync(request);
    }

    private async Task<(Booking Booking, Payment Payment)> ReadCancellationStateAsync(Guid bookingId)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return (await db.Bookings.AsNoTracking().SingleAsync(booking => booking.Id == bookingId),
            await db.Payments.AsNoTracking().SingleAsync(payment => payment.BookingId == bookingId));
    }

    private async Task<(string Booking, string Payment)> ReadCancellationSnapshotAsync(Guid bookingId)
    {
        var state = await ReadCancellationStateAsync(bookingId);
        return (JsonSerializer.Serialize(state.Booking), JsonSerializer.Serialize(state.Payment));
    }

    private async Task AssertPaymentRowCountsAsync(int expected)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.That(await dbContext.Bookings.CountAsync(), Is.EqualTo(expected));
        Assert.That(await dbContext.Payments.CountAsync(), Is.EqualTo(expected));
        Assert.That(await dbContext.Notifications.CountAsync(), Is.Zero);
    }

    private Task<HttpResponseMessage> PostDemoCheckoutAsync(string token, Guid listingId, HttpClient? client = null)
        => PostCheckoutAsync(token, listingId, "/api/v1/bookings/demo", client ?? _demoClient);

    private async Task<HttpResponseMessage> PostCheckoutAsync(
        string token, Guid listingId, string path = "/api/v1/bookings", HttpClient? client = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = JsonContent.Create(new CreateBookingRequest(listingId), options: ApiJson.Options)
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await (client ?? _client).SendAsync(request);
    }

    private async Task<DepositCheckoutDto> CreateCheckoutAsync(string token, Guid listingId)
    {
        var response = await PostCheckoutAsync(token, listingId);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        return (await response.Content.ReadFromJsonAsync<DepositCheckoutDto>(ApiJson.Options))!;
    }

    private async Task<HttpResponseMessage> GetBookingsAsync(string token, string query = "")
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/bookings{query}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await _client.SendAsync(request);
    }

    private async Task<HttpResponseMessage> GetBookingAsync(string token, Guid bookingId, HttpClient? client = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/bookings/{bookingId}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await (client ?? _client).SendAsync(request);
    }

    private async Task<string> AccessTokenAsync(string email = TestUsersSeed.Email)
    {
        var response = await _client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(email, TestUsersSeed.Password),
            ApiJson.Options);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var login = await response.Content.ReadFromJsonAsync<LoginResponse>(ApiJson.Options);
        return login!.AccessToken;
    }

    private async Task<Guid> AddListingAsync(long deposit, Guid? ownerId = null)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = DateTime.UtcNow;
        var listing = new Listing
        {
            Id = Guid.NewGuid(),
            Title = "Deposit test listing",
            Description = "Deposit test description",
            Price = 3_000_000,
            Deposit = deposit,
            AreaM2 = 30,
            RoomType = RoomType.Studio,
            Bedrooms = 1,
            Address = "1 Deposit Street",
            Lat = 10.7,
            Lng = 106.7,
            Status = ListingStatus.Published,
            CreatedAt = now,
            UpdatedAt = now,
            OwnerId = ownerId,
            LandlordName = "Deposit Landlord",
            LandlordPhone = "+84 900 000 001"
        };
        dbContext.Listings.Add(listing);
        await dbContext.SaveChangesAsync();
        return listing.Id;
    }

    private sealed class UnexpectedPaymentGateway : IPaymentGateway
    {
        public bool IsConfigured => throw new InvalidOperationException("Demo must not inspect the gateway.");

        public bool IsIpnConfigured => throw new InvalidOperationException("Demo must not inspect the gateway.");

        public PaymentCheckoutPayload BuildCheckout(PaymentRequest request)
            => throw new InvalidOperationException("Demo must not build a gateway checkout payload.");

        public bool TryVerifySecretKey(string? providedSecretKey)
            => throw new InvalidOperationException("Demo must not invoke callbacks.");

        public bool TryVerifyIpn(
            string? providedSecretKey,
            string rawJsonBody,
            out PaymentIpnData data,
            out bool isSecretValid)
            => throw new InvalidOperationException("Demo must not invoke callbacks.");
    }

    private sealed class UnexpectedBookingPaymentsUseCase : IBookingPaymentsUseCase
    {
        public int DemoCalls { get; private set; }
        public int CancelDemoCalls { get; private set; }

        public Task<CancelDemoBookingResult> CancelDemoBookingAsync(
            Guid renterId, Guid bookingId, CancellationToken cancellationToken)
        {
            CancelDemoCalls++;
            throw new InvalidOperationException("Demo cancellation must not run outside Development.");
        }

        public Task<CancelBookingResult> CancelBookingAsync(
            Guid renterId, Guid bookingId, CancellationToken cancellationToken)
            => throw new InvalidOperationException("Unexpected booking cancellation.");

        public Task<CreateBookingResult> CreateDemoBookingAsync(
            Guid renterId, Guid listingId, CancellationToken cancellationToken)
        {
            DemoCalls++;
            throw new InvalidOperationException("Demo use case must not run outside Development.");
        }

        public Task<CreateBookingResult> CreateBookingAsync(
            Guid renterId, Guid listingId, string ipAddress, CancellationToken cancellationToken)
            => throw new InvalidOperationException("Unexpected real checkout.");

        public Task<ResumeBookingCheckoutResult> ResumeCheckoutAsync(
            Guid renterId, Guid bookingId, CancellationToken cancellationToken)
            => throw new InvalidOperationException("Unexpected resume checkout.");

        public Task<IReadOnlyList<BookingDetailDto>> GetBookingsAsync(
            Guid renterId, CancellationToken cancellationToken)
            => throw new InvalidOperationException("Unexpected booking list read.");

        public Task<BookingDetailDto?> GetBookingAsync(
            Guid renterId, Guid bookingId, CancellationToken cancellationToken)
            => throw new InvalidOperationException("Unexpected booking read.");
    }

    private static async Task AssertProblemAsync(
        HttpResponseMessage response,
        HttpStatusCode status,
        string code)
    {
        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(status));
            Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/problem+json"));
        });

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.That(document.RootElement.GetProperty("code").GetString(), Is.EqualTo(code));
    }
}
