using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RoomToRentRadar.Adapters.Inbound.WebApi.Contracts;
using RoomToRentRadar.Adapters.Outbound.Payments;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Context;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadar.IntegrationTests;

[TestFixture]
public sealed class DepositPaymentsIntegrationTests
{
    private const string SandboxQrPayload = "sandbox-qr-payload";
    private const string SandboxPartnerCode = "MOMO_INT_PARTNER";
    private const string SandboxAccessKey = "MOMO_INT_ACCESS_KEY";
    private const string SandboxSecretKey = "MOMO_INT_SECRET_KEY_TEST_ONLY_999";

    private sealed class MutableIntegrationClock(DateTimeOffset initial) : TimeProvider
    {
        public DateTimeOffset CurrentUtc { get; set; } = initial;
        public override DateTimeOffset GetUtcNow() => CurrentUtc;
    }

    private sealed class FakeMoMoSandboxHandler : HttpMessageHandler
    {
        public string? PaymentQrPayload { get; set; }
        public int CreateRequestCount => _createRequestCount;
        public int QueryRequestCount => _queryRequestCount;
        private int _createRequestCount;
        private int _queryRequestCount;

        public Func<JsonDocument, HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>? OnCreateAsync { get; set; }
        public Func<JsonDocument, HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>? OnQueryAsync { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.That(request.RequestUri!.Scheme, Is.EqualTo("https"), "Outbound MoMo call must use HTTPS.");
            Assert.That(request.RequestUri.Host, Is.EqualTo("test-payment.momo.vn"), "Outbound MoMo call must target Sandbox host only.");

            var body = await request.Content!.ReadAsStringAsync(cancellationToken);
            using var doc = JsonDocument.Parse(body);

            if (request.RequestUri.AbsolutePath.EndsWith("/create", StringComparison.OrdinalIgnoreCase))
            {
                Interlocked.Increment(ref _createRequestCount);
                if (OnCreateAsync is not null)
                {
                    return await OnCreateAsync(doc, request, cancellationToken);
                }

                var orderId = doc.RootElement.GetProperty("orderId").GetString()!;
                var amount = doc.RootElement.GetProperty("amount").GetInt64();
                return JsonResponse(new
                {
                    partnerCode = SandboxPartnerCode,
                    orderId,
                    requestId = orderId,
                    amount,
                    responseTime = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                    message = "Successful.",
                    resultCode = 0,
                    payUrl = $"https://test-payment.momo.vn/v2/gateway/pay?t={orderId}",
                    qrCodeUrl = PaymentQrPayload
                });
            }

            if (request.RequestUri.AbsolutePath.EndsWith("/query", StringComparison.OrdinalIgnoreCase))
            {
                Interlocked.Increment(ref _queryRequestCount);
                if (OnQueryAsync is not null)
                {
                    return await OnQueryAsync(doc, request, cancellationToken);
                }

                var orderId = doc.RootElement.GetProperty("orderId").GetString()!;
                return JsonResponse(new
                {
                    partnerCode = SandboxPartnerCode,
                    orderId,
                    requestId = doc.RootElement.GetProperty("requestId").GetString()!,
                    extraData = "",
                    amount = 0L,
                    transId = 0L,
                    payType = "",
                    resultCode = 1000,
                    message = "Transaction initiated and waiting for user confirmation.",
                    responseTime = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
                });
            }

            throw new AssertionException($"Unexpected outbound URI: {request.RequestUri}");
        }

        public static HttpResponseMessage JsonResponse(object payload, HttpStatusCode status = HttpStatusCode.OK) =>
            new(status)
            {
                Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
            };
    }

    private AuthWebApplicationFactory _baseFactory = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;
    private FakeMoMoSandboxHandler _momoHandler = null!;
    private MutableIntegrationClock _clock = null!;

    private void InitFactory(int createPermitLimit = 100, int reconcilePermitLimit = 100, int gatewayTimeoutSeconds = 5, bool depositEnabled = true, bool simulateBank = false,
        IDepositTransactionsContainerProvider? depositStorage = null)
    {
        Environment.SetEnvironmentVariable("CosmosDb__AccountEndpoint", "in-memory");
        Environment.SetEnvironmentVariable("CosmosDb__DatabaseName", "IntegrationTestDb");

        _clock = new MutableIntegrationClock(DateTimeOffset.UtcNow);
        _momoHandler = new FakeMoMoSandboxHandler();
        _baseFactory = new AuthWebApplicationFactory();
        _factory = _baseFactory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["DepositPayment:Enabled"] = depositEnabled ? "true" : "false",
                    ["DepositPayment:Provider"] = "MoMo",
                    ["DepositPayment:Environment"] = "Sandbox",
                    ["DepositPayment:PartnerCode"] = SandboxPartnerCode,
                    ["DepositPayment:AccessKey"] = SandboxAccessKey,
                    ["DepositPayment:SecretKey"] = SandboxSecretKey,
                    ["DepositPayment:CreatePaymentUrl"] = "https://test-payment.momo.vn/v2/gateway/api/create",
                    ["DepositPayment:QueryTransactionUrl"] = "https://test-payment.momo.vn/v2/gateway/api/query",
                    ["DepositPayment:RedirectUrl"] = "https://sandbox.roomtorentradar.local/payments/return",
                    ["DepositPayment:IpnUrl"] = "https://sandbox.roomtorentradar.local/api/v1/payments/momo/webhook",
                    ["DepositPayment:GatewayTimeoutSeconds"] = gatewayTimeoutSeconds.ToString(),
                    ["DepositPayment:EnableBackgroundReconciliation"] = "false",
                    ["DepositPayment:CreatePermitLimit"] = createPermitLimit.ToString(),
                    ["DepositPayment:ReconcilePermitLimit"] = reconcilePermitLimit.ToString(),
                    ["DepositPayment:SandboxBankName"] = simulateBank ? "Sandbox Bank" : null,
                    ["DepositPayment:SandboxBankAccountNumber"] = simulateBank ? "DEMO-ACCOUNT" : null,
                    ["DepositPayment:SandboxBankAccountHolder"] = simulateBank ? "Demo Landlord" : null,
                    ["DepositPayment:WebhookPermitLimit"] = "200"
                });
            });

            builder.ConfigureServices(services =>
            {
                if (depositStorage is not null)
                {
                    services.RemoveAll<IDepositTransactionsContainerProvider>();
                    services.AddSingleton(depositStorage);
                }

                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(_clock);

                services.RemoveAll<IDepositPaymentGateway>();
                services.AddScoped<IDepositPaymentGateway>(sp =>
                    new MoMoSandboxPaymentGateway(
                        new HttpClient(_momoHandler, disposeHandler: false),
                        sp.GetRequiredService<IOptions<DepositPaymentOptions>>(),
                        sp.GetRequiredService<ILogger<MoMoSandboxPaymentGateway>>()));
            });
        });

        _client = _factory.CreateClient();
    }

    [TearDown]
    public void TearDown()
    {
        _client?.Dispose();
        _factory?.Dispose();
        _baseFactory?.Dispose();
        _momoHandler?.Dispose();
    }

    [Test]
    public async Task CreateDeposit_AuthenticationAndRoleGuards_BlockGuestLandlordAndAdmin()
    {
        InitFactory();
        var landlord = await RegisterAndLoginAsync($"landlord.{Guid.NewGuid():N}@ictu.edu.vn", "LANDLORD");
        var adminToken = await CreateAdminAccessTokenAsync();
        SeedRoom("room-rbac-1", landlord.UserId, deposit: 1_500_000m);

        using var guestReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/deposits")
        {
            Content = JsonContent.Create(new CreateDepositTransactionRequest("room-rbac-1"))
        };
        guestReq.Headers.Add("Idempotency-Key", "k-guest");
        using var guestRes = await _client.SendAsync(guestReq);

        using var landlordRes = await SendCreateDepositAsync(landlord.AccessToken, "room-rbac-1", "k-landlord");
        using var adminRes = await SendCreateDepositAsync(adminToken, "room-rbac-1", "k-admin");

        Assert.Multiple(() =>
        {
            Assert.That(guestRes.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(landlordRes.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(adminRes.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(_momoHandler.CreateRequestCount, Is.EqualTo(0));
        });
    }

    [Test]
    public async Task CreateDeposit_ValidStudent_IgnoresTamperedClientFieldsAndPreservesAmountSnapshotAfterRoomUpdate()
    {
        InitFactory();
        var landlord = await RegisterAndLoginAsync($"landlord.{Guid.NewGuid():N}@ictu.edu.vn", "LANDLORD");
        var student = await RegisterAndLoginAsync($"student.{Guid.NewGuid():N}@ictu.edu.vn", "STUDENT");
        var room = SeedRoom("room-snap-1", landlord.UserId, deposit: 2_200_000m);

        // Client attempts mass assignment with fake amount, status, studentId, and landlordId.
        var tamperedJson = JsonSerializer.Serialize(new
        {
            roomId = room.Id,
            amountVnd = 1000m,
            amount = 1000m,
            status = "Succeeded",
            studentId = Guid.NewGuid(),
            landlordId = Guid.NewGuid()
        });

        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/deposits")
        {
            Content = new StringContent(tamperedJson, Encoding.UTF8, "application/json")
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", student.AccessToken);
        req.Headers.Add("Idempotency-Key", "idem-tamper-1");

        using var res = await _client.SendAsync(req);
        Assert.That(res.StatusCode, Is.EqualTo(HttpStatusCode.Created));

        var created = (await res.Content.ReadFromJsonAsync<DepositTransactionResponse>())!;
        Assert.Multiple(() =>
        {
            Assert.That(created.StudentId, Is.EqualTo(student.UserId));
            Assert.That(created.LandlordId, Is.EqualTo(landlord.UserId));
            Assert.That(created.AmountVnd, Is.EqualTo(2_200_000m));
            Assert.That(created.Currency, Is.EqualTo("VND"));
            Assert.That(created.Status, Is.EqualTo("Pending"));
            Assert.That(created.Environment, Is.EqualTo("Sandbox"));
            Assert.That(created.PaymentUrl, Does.StartWith("https://test-payment.momo.vn/"));
        });

        // Landlord modifies room deposit afterwards — transaction snapshot remains 2,200,000 VND.
        room.Deposit = 3_500_000m;
        _baseFactory.RoomRepository.Upsert(room);

        using var getRes = await SendAuthorizedAsync(HttpMethod.Get, $"/api/v1/deposits/{created.TransactionId}", student.AccessToken);
        Assert.That(getRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var fetched = (await getRes.Content.ReadFromJsonAsync<DepositTransactionResponse>())!;
        Assert.That(fetched.AmountVnd, Is.EqualTo(2_200_000m));
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task PaymentDetails_ReturnsOptionalQrAndSimulatedBankForOwnerUntilExpiry(bool simulateBank)
    {
        InitFactory(simulateBank: simulateBank);
        _momoHandler.PaymentQrPayload = simulateBank ? SandboxQrPayload : null;
        var landlord = await RegisterAndLoginAsync($"landlord.{Guid.NewGuid():N}@ictu.edu.vn", "LANDLORD");
        var student = await RegisterAndLoginAsync($"student.{Guid.NewGuid():N}@ictu.edu.vn", "STUDENT");
        var otherStudent = await RegisterAndLoginAsync($"student.{Guid.NewGuid():N}@ictu.edu.vn", "STUDENT");
        SeedRoom("room-payment-details", landlord.UserId, deposit: 2_200_000m);
        using var created = await SendCreateDepositAsync(student.AccessToken, "room-payment-details", "payment-details");
        Assert.That(created.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var transaction = (await created.Content.ReadFromJsonAsync<DepositTransactionResponse>())!;
        var route = $"/api/v1/deposits/{transaction.TransactionId}/payment-details";

        using var response = await SendAuthorizedAsync(HttpMethod.Get, route, student.AccessToken);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var details = (await response.Content.ReadFromJsonAsync<DepositPaymentDetailsResponse>())!;
        Assert.Multiple(() =>
        {
            Assert.That(details.TransactionCode, Is.EqualTo(transaction.TransactionCode));
            Assert.That(details.AmountVnd, Is.EqualTo(2_200_000m));
            Assert.That(details.PaymentUrl, Is.EqualTo(transaction.PaymentUrl));
            Assert.That(details.PaymentQrPayload, Is.EqualTo(_momoHandler.PaymentQrPayload));
            Assert.That(details.BankDetails, Is.EqualTo(simulateBank
                ? new SandboxBankDetailsResponse("Sandbox Bank", "DEMO-ACCOUNT", "Demo Landlord")
                : null));
        });

        using var stranger = await SendAuthorizedAsync(HttpMethod.Get, route, otherStudent.AccessToken);
        using var landlordResponse = await SendAuthorizedAsync(HttpMethod.Get, route, landlord.AccessToken);
        _clock.CurrentUtc = details.ExpiresAtUtc;
        using var expired = await SendAuthorizedAsync(HttpMethod.Get, route, student.AccessToken);
        Assert.Multiple(() =>
        {
            Assert.That(stranger.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(landlordResponse.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(expired.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        });
    }

    [TestCase(false, HttpStatusCode.Conflict)]
    [TestCase(true, HttpStatusCode.OK)]
    public async Task PaymentDetails_AfterUnknownBecomesPendingRequiresAUsableMethod(bool simulateBank, HttpStatusCode expected)
    {
        InitFactory(simulateBank: simulateBank);
        _momoHandler.OnCreateAsync = (_, _, _) => Task.FromResult(
            FakeMoMoSandboxHandler.JsonResponse(new { message = "Unavailable" }, HttpStatusCode.ServiceUnavailable));
        var landlord = await RegisterAndLoginAsync($"landlord.{Guid.NewGuid():N}@ictu.edu.vn", "LANDLORD");
        var student = await RegisterAndLoginAsync($"student.{Guid.NewGuid():N}@ictu.edu.vn", "STUDENT");
        var room = SeedRoom("room-payment-details-recovered", landlord.UserId, deposit: 1_500_000m);
        using var created = await SendCreateDepositAsync(student.AccessToken, room.Id, "payment-details-recovered");
        Assert.That(created.StatusCode, Is.EqualTo(HttpStatusCode.Accepted));
        var transaction = (await created.Content.ReadFromJsonAsync<DepositTransactionResponse>())!;
        Assert.That(transaction.Status, Is.EqualTo("Unknown"));
        var route = $"/api/v1/deposits/{transaction.TransactionId}";
        using var reconcile = await SendAuthorizedAsync(HttpMethod.Post, $"{route}/reconcile", student.AccessToken);
        Assert.That(reconcile.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var pending = (await reconcile.Content.ReadFromJsonAsync<DepositTransactionResponse>())!;
        Assert.That(pending.Status, Is.EqualTo("Pending"));

        using var response = await SendAuthorizedAsync(HttpMethod.Get, $"{route}/payment-details", student.AccessToken);

        Assert.That(response.StatusCode, Is.EqualTo(expected));
        if (simulateBank)
        {
            var details = (await response.Content.ReadFromJsonAsync<DepositPaymentDetailsResponse>())!;
            Assert.Multiple(() =>
            {
                Assert.That(details.BankDetails?.IsSimulated, Is.True);
                Assert.That(details.PaymentUrl, Is.Null);
                Assert.That(details.PaymentQrPayload, Is.Null);
            });
        }
        else
        {
            Assert.That(await response.Content.ReadAsStringAsync(), Does.Contain("deposit_payment_method_unavailable"));
        }

        using var persisted = await SendAuthorizedAsync(HttpMethod.Get, route, student.AccessToken);
        Assert.That((await persisted.Content.ReadFromJsonAsync<DepositTransactionResponse>())!.Status, Is.EqualTo("Pending"));
    }

    [Test]
    public async Task DepositHistory_PaginatesTimestampTiesAndExcludesOtherStudents()
    {
        InitFactory();
        var landlord = await RegisterAndLoginAsync($"landlord.{Guid.NewGuid():N}@ictu.edu.vn", "LANDLORD");
        var student = await RegisterAndLoginAsync($"student.{Guid.NewGuid():N}@ictu.edu.vn", "STUDENT");
        var otherStudent = await RegisterAndLoginAsync($"student.{Guid.NewGuid():N}@ictu.edu.vn", "STUDENT");
        var tied = new List<Guid>();
        for (var index = 0; index < 4; index++)
        {
            var room = SeedRoom($"room-history-{index}", landlord.UserId, deposit: 1_500_000m);
            using var created = await SendCreateDepositAsync(student.AccessToken, room.Id, $"history-{index}");
            Assert.That(created.StatusCode, Is.EqualTo(HttpStatusCode.Created));
            tied.Add((await created.Content.ReadFromJsonAsync<DepositTransactionResponse>())!.TransactionId);
        }

        _clock.CurrentUtc = _clock.CurrentUtc.AddSeconds(1);
        var latestRoom = SeedRoom("room-history-latest", landlord.UserId, deposit: 1_500_000m);
        using var latest = await SendCreateDepositAsync(student.AccessToken, latestRoom.Id, "history-newest");
        Assert.That(latest.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var latestId = (await latest.Content.ReadFromJsonAsync<DepositTransactionResponse>())!.TransactionId;

        var otherRoom = SeedRoom("room-history-stranger", landlord.UserId, deposit: 1_500_000m);
        using var other = await SendCreateDepositAsync(otherStudent.AccessToken, otherRoom.Id, "history-other");
        Assert.That(other.StatusCode, Is.EqualTo(HttpStatusCode.Created));

        var seen = new List<Guid>();
        var route = "/api/v1/deposits/history?pageSize=1";
        for (var pageNumber = 1; pageNumber <= 5; pageNumber++)
        {
            using var response = await SendAuthorizedAsync(HttpMethod.Get, route, student.AccessToken);
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            var page = (await response.Content.ReadFromJsonAsync<DepositHistoryResponse>())!;
            seen.Add(page.Items.Single().TransactionId);
            if (pageNumber == 5)
            {
                Assert.That(page.NextCursor, Is.Null);
                break;
            }

            Assert.That(page.NextCursor, Is.Not.Null);
            var cursor = page.NextCursor!;
            route = $"/api/v1/deposits/history?pageSize=1&beforeCreatedAtUtc={Uri.EscapeDataString(cursor.CreatedAtUtc.ToString("O"))}&beforeTransactionId={cursor.TransactionId}";
        }

        using var invalidPage = await SendAuthorizedAsync(HttpMethod.Get, "/api/v1/deposits/history?pageSize=101", student.AccessToken);
        using var partialCursor = await SendAuthorizedAsync(HttpMethod.Get, $"/api/v1/deposits/history?beforeTransactionId={latestId}", student.AccessToken);
        Assert.Multiple(() =>
        {
            Assert.That(seen, Is.EqualTo(tied.Order().Prepend(latestId)));
            Assert.That(invalidPage.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(partialCursor.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        });
    }

    private sealed class UnavailableDepositStorage : IDepositTransactionsContainerProvider
    {
        public ICosmosContainer<DepositTransactionDocument> DepositTransactions { get; } =
            new InMemoryCosmosContainer<DepositTransactionDocument>();

        public Task EnsureContainerAsync(CancellationToken cancellationToken = default) =>
            throw new Microsoft.Azure.Cosmos.CosmosException("Private diagnostics",
                HttpStatusCode.ServiceUnavailable, 1007, "test", 0);
    }

    [Test]
    public async Task ActiveDeposit_CosmosUnavailable_ReturnsSafe503WithoutCallingGateway()
    {
        InitFactory(depositStorage: new UnavailableDepositStorage());
        var student = await RegisterAndLoginAsync($"student.{Guid.NewGuid():N}@ictu.edu.vn", "STUDENT");

        using var response = await SendAuthorizedAsync(HttpMethod.Get,
            "/api/v1/deposits/active?roomId=room-outage", student.AccessToken);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.ServiceUnavailable));
            Assert.That(body, Does.Contain("deposit_storage_unavailable").And.Not.Contain("Private diagnostics"));
            Assert.That(_momoHandler.CreateRequestCount, Is.Zero);
            Assert.That(_momoHandler.QueryRequestCount, Is.Zero);
        });
    }

    [TestCase(false, "Pending")]
    [TestCase(true, "Unknown")]
    public async Task ActiveDeposit_ReturnsOnlyInFlightDepositOfSignedInStudent(bool uncertain, string expectedStatus)
    {
        InitFactory();
        var landlord = await RegisterAndLoginAsync($"landlord.{Guid.NewGuid():N}@ictu.edu.vn", "LANDLORD");
        var student = await RegisterAndLoginAsync($"student.{Guid.NewGuid():N}@ictu.edu.vn", "STUDENT");
        var otherStudent = await RegisterAndLoginAsync($"student.{Guid.NewGuid():N}@ictu.edu.vn", "STUDENT");
        var room = SeedRoom("room-active-deposit", landlord.UserId, deposit: 1_500_000m);
        var route = $"/api/v1/deposits/active?roomId={room.Id}";

        using var missing = await SendAuthorizedAsync(HttpMethod.Get, route, student.AccessToken);
        Assert.That(missing.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        if (uncertain)
        {
            _momoHandler.OnCreateAsync = (_, _, _) => Task.FromResult(
                FakeMoMoSandboxHandler.JsonResponse(new { message = "Unavailable" }, HttpStatusCode.ServiceUnavailable));
        }

        using var created = await SendCreateDepositAsync(student.AccessToken, room.Id, "active");
        Assert.That(created.StatusCode, Is.EqualTo(uncertain ? HttpStatusCode.Accepted : HttpStatusCode.Created));
        var transaction = (await created.Content.ReadFromJsonAsync<DepositTransactionResponse>())!;
        using var response = await SendAuthorizedAsync(HttpMethod.Get, route, student.AccessToken);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var active = (await response.Content.ReadFromJsonAsync<DepositSummaryResponse>())!;
        using var other = await SendAuthorizedAsync(HttpMethod.Get, route, otherStudent.AccessToken);
        using var nonStudent = await SendAuthorizedAsync(HttpMethod.Get, route, landlord.AccessToken);
        using var invalidRoom = await SendAuthorizedAsync(HttpMethod.Get, "/api/v1/deposits/active?roomId=%23", student.AccessToken);
        Assert.Multiple(() =>
        {
            Assert.That(active.TransactionId, Is.EqualTo(transaction.TransactionId));
            Assert.That(active.Status, Is.EqualTo(expectedStatus));
            Assert.That(other.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            Assert.That(nonStudent.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(invalidRoom.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        });
    }

    [Test]
    public async Task CancelDeposit_CancelsOnceReleasesSlotAndFlagsLatePaymentForReview()
    {
        InitFactory();
        var landlord = await RegisterAndLoginAsync($"landlord.{Guid.NewGuid():N}@ictu.edu.vn", "LANDLORD");
        var student = await RegisterAndLoginAsync($"student.{Guid.NewGuid():N}@ictu.edu.vn", "STUDENT");
        var otherStudent = await RegisterAndLoginAsync($"student.{Guid.NewGuid():N}@ictu.edu.vn", "STUDENT");
        var room = SeedRoom("room-cancel-deposit", landlord.UserId, deposit: 1_500_000m);
        using var created = await SendCreateDepositAsync(student.AccessToken, room.Id, "cancel-deposit");
        Assert.That(created.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var transaction = (await created.Content.ReadFromJsonAsync<DepositTransactionResponse>())!;
        var transactionRoute = $"/api/v1/deposits/{transaction.TransactionId}";
        var cancelRoute = $"{transactionRoute}/cancel";

        using var stranger = await SendAuthorizedAsync(HttpMethod.Post, cancelRoute, otherStudent.AccessToken);
        using var nonStudent = await SendAuthorizedAsync(HttpMethod.Post, cancelRoute, landlord.AccessToken);
        Assert.That(_momoHandler.QueryRequestCount, Is.Zero);

        using var cancelled = await SendAuthorizedAsync(HttpMethod.Post, cancelRoute, student.AccessToken);
        using var repeated = await SendAuthorizedAsync(HttpMethod.Post, cancelRoute, student.AccessToken);
        Assert.That(cancelled.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(repeated.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var summary = (await cancelled.Content.ReadFromJsonAsync<DepositSummaryResponse>())!;
        var repeatedSummary = await repeated.Content.ReadFromJsonAsync<DepositSummaryResponse>();
        using var active = await SendAuthorizedAsync(HttpMethod.Get, $"/api/v1/deposits/active?roomId={room.Id}", student.AccessToken);
        using var details = await SendAuthorizedAsync(HttpMethod.Get, $"{transactionRoute}/payment-details", student.AccessToken);
        using var replacement = await SendCreateDepositAsync(otherStudent.AccessToken, room.Id, "replacement-deposit");
        Assert.Multiple(() =>
        {
            Assert.That(stranger.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(nonStudent.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(summary.Status, Is.EqualTo("Failed"));
            Assert.That(summary.FailureCode, Is.EqualTo("deposit_cancelled_by_student"));
            Assert.That(repeatedSummary, Is.EqualTo(summary));
            Assert.That(_momoHandler.QueryRequestCount, Is.EqualTo(1));
            Assert.That(active.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            Assert.That(details.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(replacement.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        });

        using var webhook = await PostWebhookAsync(
            BuildSignedMoMoIpnBody(transaction.TransactionCode, 1_500_000L, 791011L, 0, "Paid"));
        using var get = await SendAuthorizedAsync(HttpMethod.Get, transactionRoute, student.AccessToken);
        var reviewed = (await get.Content.ReadFromJsonAsync<DepositTransactionResponse>())!;
        Assert.Multiple(() =>
        {
            Assert.That(webhook.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            Assert.That(reviewed.Status, Is.EqualTo("RequiresManualReview"));
            Assert.That(reviewed.ProviderTransactionId, Is.EqualTo("791011"));
        });
    }

    [TestCase(0, "Succeeded")]
    [TestCase(7002, "Pending")]
    [TestCase(9000, "Pending")]
    [TestCase(42, "Pending")]
    public async Task CancelDeposit_PreservesPaymentUnlessProviderConfirmsAwaitingUser(int resultCode, string expectedStatus)
    {
        InitFactory();
        var landlord = await RegisterAndLoginAsync($"landlord.{Guid.NewGuid():N}@ictu.edu.vn", "LANDLORD");
        var student = await RegisterAndLoginAsync($"student.{Guid.NewGuid():N}@ictu.edu.vn", "STUDENT");
        var room = SeedRoom("room-cancel-provider-result", landlord.UserId, deposit: 1_500_000m);
        using var created = await SendCreateDepositAsync(student.AccessToken, room.Id, "cancel-provider-result");
        Assert.That(created.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var transaction = (await created.Content.ReadFromJsonAsync<DepositTransactionResponse>())!;
        var route = $"/api/v1/deposits/{transaction.TransactionId}";
        _momoHandler.OnQueryAsync = (doc, _, _) => Task.FromResult(CreateProviderQueryResponse(doc, resultCode));

        using var response = await SendAuthorizedAsync(HttpMethod.Post, $"{route}/cancel", student.AccessToken);
        using var get = await SendAuthorizedAsync(HttpMethod.Get, route, student.AccessToken);
        var fetched = (await get.Content.ReadFromJsonAsync<DepositTransactionResponse>())!;
        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(fetched.Status, Is.EqualTo(expectedStatus));
            Assert.That(fetched.FailureCode, Is.Null);
        });
    }

    [Test]
    public async Task CancelledDeposit_BackgroundFindsLatePaymentWithoutWebhookAfterRetry()
    {
        InitFactory();
        var landlord = await RegisterAndLoginAsync($"landlord.{Guid.NewGuid():N}@ictu.edu.vn", "LANDLORD");
        var student = await RegisterAndLoginAsync($"student.{Guid.NewGuid():N}@ictu.edu.vn", "STUDENT");
        var room = SeedRoom("room-cancel-follow-up", landlord.UserId, deposit: 1_500_000m);
        using var created = await SendCreateDepositAsync(student.AccessToken, room.Id, "cancel-follow-up");
        Assert.That(created.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var transaction = (await created.Content.ReadFromJsonAsync<DepositTransactionResponse>())!;
        var route = $"/api/v1/deposits/{transaction.TransactionId}";
        using var cancelled = await SendAuthorizedAsync(HttpMethod.Post, $"{route}/cancel", student.AccessToken);
        Assert.That(cancelled.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        using var scope = _factory.Services.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IDepositTransactionRepository>();
        var reconciler = scope.ServiceProvider.GetRequiredService<IReconcilePendingDepositsUseCase>();
        var marked = (await repository.GetByIdAsync(transaction.TransactionId))!;
        Assert.That(marked.CancellationReconcileUntilUtc, Is.EqualTo(transaction.ExpiresAtUtc.AddHours(24)));
        Assert.That((await ReadNotificationsAsync(student.AccessToken)).Items, Is.Empty);
        Assert.That((await ReadNotificationsAsync(landlord.AccessToken)).Items, Is.Empty);
        _clock.CurrentUtc = _clock.CurrentUtc.AddMinutes(1);
        _momoHandler.OnQueryAsync = (_, _, _) => Task.FromResult(
            FakeMoMoSandboxHandler.JsonResponse(new { message = "Unavailable" }, HttpStatusCode.ServiceUnavailable));

        var deferred = await reconciler.ExecuteAsync(10, TimeSpan.Zero);
        var backedOff = (await repository.GetByIdAsync(transaction.TransactionId))!;
        var beforeRetry = await reconciler.ExecuteAsync(10, TimeSpan.Zero);
        Assert.Multiple(() =>
        {
            Assert.That(deferred.DeferredCount, Is.EqualTo(1));
            Assert.That(backedOff.Status, Is.EqualTo(DepositTransactionStatus.Failed));
            Assert.That(backedOff.NextReconcileAtUtc, Is.GreaterThan(_clock.CurrentUtc));
            Assert.That(beforeRetry.InspectedCount, Is.Zero);
        });

        _clock.CurrentUtc = backedOff.NextReconcileAtUtc!.Value;
        _momoHandler.OnQueryAsync = (doc, _, _) => Task.FromResult(CreateProviderQueryResponse(doc, resultCode: 0));

        var recovered = await reconciler.ExecuteAsync(10, TimeSpan.Zero);
        var reviewed = (await repository.GetByIdAsync(transaction.TransactionId))!;
        var afterReview = await reconciler.ExecuteAsync(10, TimeSpan.Zero);
        foreach (var token in new[] { student.AccessToken, landlord.AccessToken })
        {
            Assert.That((await ReadNotificationsAsync(token)).Items.Single().Status, Is.EqualTo("RequiresManualReview"));
        }
        Assert.Multiple(() =>
        {
            Assert.That(recovered.UpdatedCount, Is.EqualTo(1));
            Assert.That(reviewed.Status, Is.EqualTo(DepositTransactionStatus.RequiresManualReview));
            Assert.That(reviewed.ProviderTransactionId, Is.EqualTo("791011"));
            Assert.That(reviewed.IsHoldingRoomCapacity, Is.False);
            Assert.That(afterReview.InspectedCount, Is.Zero);
        });
    }

    [TestCase(1006)]
    [TestCase(1005)]
    public async Task CancelledDeposit_BackgroundStopsOnFinalUnpaidProviderResult(int providerCode)
    {
        InitFactory();
        var landlord = await RegisterAndLoginAsync($"landlord.{Guid.NewGuid():N}@ictu.edu.vn", "LANDLORD");
        var student = await RegisterAndLoginAsync($"student.{Guid.NewGuid():N}@ictu.edu.vn", "STUDENT");
        var room = SeedRoom("room-cancel-final", landlord.UserId, deposit: 1_500_000m);
        using var created = await SendCreateDepositAsync(student.AccessToken, room.Id, "cancel-final");
        Assert.That(created.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var transaction = (await created.Content.ReadFromJsonAsync<DepositTransactionResponse>())!;
        using var cancelled = await SendAuthorizedAsync(HttpMethod.Post,
            $"/api/v1/deposits/{transaction.TransactionId}/cancel", student.AccessToken);
        Assert.That(cancelled.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        _clock.CurrentUtc = _clock.CurrentUtc.AddMinutes(1);
        _momoHandler.OnQueryAsync = (doc, _, _) => Task.FromResult(CreateProviderQueryResponse(doc, providerCode));
        using var scope = _factory.Services.CreateScope();
        var reconciler = scope.ServiceProvider.GetRequiredService<IReconcilePendingDepositsUseCase>();
        var repository = scope.ServiceProvider.GetRequiredService<IDepositTransactionRepository>();

        var completed = await reconciler.ExecuteAsync(10, TimeSpan.Zero);
        var final = (await repository.GetByIdAsync(transaction.TransactionId))!;
        var repeated = await reconciler.ExecuteAsync(10, TimeSpan.Zero);
        Assert.Multiple(() =>
        {
            Assert.That(completed.InspectedCount, Is.EqualTo(1));
            Assert.That(final.IsCancelledByStudent, Is.True);
            Assert.That(final.CancellationReconcileUntilUtc, Is.EqualTo(_clock.CurrentUtc));
            Assert.That(repeated.InspectedCount, Is.Zero);
            Assert.That(_momoHandler.QueryRequestCount, Is.EqualTo(2));
        });
    }

    [Test]
    public async Task CancelDeposit_TimeoutKeepsPendingDeposit()
    {
        InitFactory(gatewayTimeoutSeconds: 1);
        var landlord = await RegisterAndLoginAsync($"landlord.{Guid.NewGuid():N}@ictu.edu.vn", "LANDLORD");
        var student = await RegisterAndLoginAsync($"student.{Guid.NewGuid():N}@ictu.edu.vn", "STUDENT");
        var room = SeedRoom("room-cancel-timeout", landlord.UserId, deposit: 1_500_000m);
        using var created = await SendCreateDepositAsync(student.AccessToken, room.Id, "cancel-timeout");
        Assert.That(created.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var transaction = (await created.Content.ReadFromJsonAsync<DepositTransactionResponse>())!;
        var route = $"/api/v1/deposits/{transaction.TransactionId}";
        _momoHandler.OnQueryAsync = async (_, _, token) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            throw new AssertionException("Expected the gateway request to time out.");
        };

        using var response = await SendAuthorizedAsync(HttpMethod.Post, $"{route}/cancel", student.AccessToken);
        using var get = await SendAuthorizedAsync(HttpMethod.Get, route, student.AccessToken);
        var fetched = (await get.Content.ReadFromJsonAsync<DepositTransactionResponse>())!;
        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.GatewayTimeout));
            Assert.That(fetched.Status, Is.EqualTo("Pending"));
            Assert.That(fetched.FailureCode, Is.Null);
        });
    }

    [Test]
    public async Task CancelDeposit_ConcurrentPaymentWebhookWinsBeforeCancellationWrite()
    {
        InitFactory();
        var landlord = await RegisterAndLoginAsync($"landlord.{Guid.NewGuid():N}@ictu.edu.vn", "LANDLORD");
        var student = await RegisterAndLoginAsync($"student.{Guid.NewGuid():N}@ictu.edu.vn", "STUDENT");
        var room = SeedRoom("room-cancel-concurrent", landlord.UserId, deposit: 1_500_000m);
        using var created = await SendCreateDepositAsync(student.AccessToken, room.Id, "cancel-concurrent");
        Assert.That(created.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var transaction = (await created.Content.ReadFromJsonAsync<DepositTransactionResponse>())!;
        var route = $"/api/v1/deposits/{transaction.TransactionId}";
        _momoHandler.OnQueryAsync = async (doc, _, _) =>
        {
            using var webhook = await PostWebhookAsync(
                BuildSignedMoMoIpnBody(transaction.TransactionCode, 1_500_000L, 791011L, 0, "Paid"));
            Assert.That(webhook.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            return CreateProviderQueryResponse(doc, resultCode: 1000);
        };

        using var cancellation = await SendAuthorizedAsync(HttpMethod.Post, $"{route}/cancel", student.AccessToken);
        using var get = await SendAuthorizedAsync(HttpMethod.Get, route, student.AccessToken);
        var fetched = (await get.Content.ReadFromJsonAsync<DepositTransactionResponse>())!;
        Assert.Multiple(() =>
        {
            Assert.That(cancellation.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(fetched.Status, Is.EqualTo("Succeeded"));
            Assert.That(fetched.FailureCode, Is.Null);
            Assert.That(_momoHandler.QueryRequestCount, Is.EqualTo(1));
        });
    }

    private static HttpResponseMessage CreateProviderQueryResponse(JsonDocument request, int resultCode) =>
        FakeMoMoSandboxHandler.JsonResponse(new
        {
            partnerCode = SandboxPartnerCode,
            orderId = request.RootElement.GetProperty("orderId").GetString(),
            requestId = request.RootElement.GetProperty("requestId").GetString(),
            amount = resultCode == 0 ? 1_500_000L : 0L,
            transId = resultCode == 0 ? 791011L : 0L,
            resultCode,
            message = "Sandbox query response.",
            responseTime = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
        });

    [Test]
    public async Task CreateDeposit_InvalidRoomsAndIdempotencyAndConcurrency_EnforcedEndToEnd()
    {
        InitFactory();
        var landlord = await RegisterAndLoginAsync($"landlord.{Guid.NewGuid():N}@ictu.edu.vn", "LANDLORD");
        var studentA = await RegisterAndLoginAsync($"studentA.{Guid.NewGuid():N}@ictu.edu.vn", "STUDENT");
        var studentB = await RegisterAndLoginAsync($"studentB.{Guid.NewGuid():N}@ictu.edu.vn", "STUDENT");
        var studentC = await RegisterAndLoginAsync($"studentC.{Guid.NewGuid():N}@ictu.edu.vn", "STUDENT");

        SeedRoom("room-ok-1", landlord.UserId, deposit: 1_500_000m, availableRoomCount: 1);
        SeedRoom("room-ok-2", landlord.UserId, deposit: 1_800_000m, availableRoomCount: 1);
        SeedRoom("room-zero-dep", landlord.UserId, deposit: 0m, availableRoomCount: 1);
        var hidden = SeedRoom("room-hidden", landlord.UserId, deposit: 1_500_000m, availableRoomCount: 1);
        hidden.MarkAsUnpublished(_clock.CurrentUtc);
        _baseFactory.RoomRepository.Upsert(hidden);

        Assert.That((await SendCreateDepositAsync(studentA.AccessToken, "nonexistent-room", "k-404")).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That((await SendCreateDepositAsync(studentA.AccessToken, "room-hidden", "k-hid")).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That((await SendCreateDepositAsync(studentA.AccessToken, "room-zero-dep", "k-zero")).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));

        // Same Idempotency-Key + same payload -> 201 then 200 replay, only 1 MoMo create call.
        var first = await SendCreateDepositAsync(studentA.AccessToken, "room-ok-1", "idem-replay-1");
        var second = await SendCreateDepositAsync(studentA.AccessToken, "room-ok-1", "idem-replay-1");
        Assert.That(first.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        Assert.That(second.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var tx1 = (await first.Content.ReadFromJsonAsync<DepositTransactionResponse>())!;
        var tx2 = (await second.Content.ReadFromJsonAsync<DepositTransactionResponse>())!;
        Assert.That(tx2.TransactionId, Is.EqualTo(tx1.TransactionId));
        Assert.That(_momoHandler.CreateRequestCount, Is.EqualTo(1));

        // Same Idempotency-Key + different payload -> 409 Conflict.
        var diffPayload = await SendCreateDepositAsync(studentA.AccessToken, "room-ok-2", "idem-replay-1");
        Assert.That(diffPayload.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));

        // Concurrent students competing for 1-unit room-ok-2 -> exactly 1 wins, other gets 409 Conflict.
        var race = await Task.WhenAll(
            SendCreateDepositAsync(studentB.AccessToken, "room-ok-2", "idem-race-b"),
            SendCreateDepositAsync(studentC.AccessToken, "room-ok-2", "idem-race-c"));

        Assert.Multiple(() =>
        {
            Assert.That(race.Count(r => r.StatusCode == HttpStatusCode.Created), Is.EqualTo(1));
            Assert.That(race.Count(r => r.StatusCode == HttpStatusCode.Conflict), Is.EqualTo(1));
        });
    }

    private async Task<DepositNotificationsResponse> ReadNotificationsAsync(string token, string query = "")
    {
        using var response = await SendAuthorizedAsync(HttpMethod.Get, "/api/v1/deposits/notifications" + query, token);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var body = await response.Content.ReadAsStringAsync();
        Assert.That(body, Does.Not.Contain("recipientId").And.Not.Contain("landlordId").And.Not.Contain("studentId")
            .And.Not.Contain("paymentUrl").And.Not.Contain("providerTransactionId").And.Not.Contain("paymentQrPayload"));
        return (await response.Content.ReadFromJsonAsync<DepositNotificationsResponse>())!;
    }

    [Test]
    public async Task Notifications_OnlyParticipantsReceiveOneSuccessDespiteWebhookRetries()
    {
        InitFactory();
        var landlord = await RegisterAndLoginAsync($"owner.{Guid.NewGuid():N}@ictu.edu.vn", "LANDLORD");
        var tenant = await RegisterAndLoginAsync($"student.{Guid.NewGuid():N}@ictu.edu.vn", "STUDENT");
        var other = await RegisterAndLoginAsync($"other.{Guid.NewGuid():N}@ictu.edu.vn", "LANDLORD");
        SeedRoom("room-notice", landlord.UserId, deposit: 1_500_000m);
        using var created = await SendCreateDepositAsync(tenant.AccessToken, "room-notice", "notice-test");
        var tx = (await created.Content.ReadFromJsonAsync<DepositTransactionResponse>())!;
        Assert.That((await ReadNotificationsAsync(tenant.AccessToken)).Items, Is.Empty);

        var paid = BuildSignedMoMoIpnBody(tx.TransactionCode, 1_500_000L, 12345L, 0, "Successful.");
        using var first = await PostWebhookAsync(paid);
        using var retry = await PostWebhookAsync(paid);
        Assert.That(first.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        Assert.That(retry.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        foreach (var token in new[] { tenant.AccessToken, landlord.AccessToken })
        {
            var page = await ReadNotificationsAsync(token);
            var notice = page.Items.Single();
            Assert.That(notice.TransactionId, Is.EqualTo(tx.TransactionId));
            Assert.That(notice.TransactionCode, Is.EqualTo(tx.TransactionCode));
            Assert.That(notice.RoomTitle, Is.EqualTo(tx.RoomTitle));
            Assert.That(notice.Status, Is.EqualTo("Succeeded"));
            Assert.That(page.NextCursor, Is.Null);
        }

        var unrelated = await ReadNotificationsAsync(other.AccessToken, $"?recipientId={landlord.UserId}");
        Assert.That(unrelated.Items, Is.Empty);
        const string path = "/api/v1/deposits/notifications";
        using var guest = await _client.GetAsync(path);
        using var admin = await SendAuthorizedAsync(HttpMethod.Get, path, await CreateAdminAccessTokenAsync());
        using var invalid = await SendAuthorizedAsync(HttpMethod.Get, path + "?before=invalid", tenant.AccessToken);
        using var oversized = await SendAuthorizedAsync(HttpMethod.Get, path + "?pageSize=101", tenant.AccessToken);
        using var invalidState = await SendAuthorizedAsync(HttpMethod.Get,
            $"{path}?before={tx.CreatedAtUtc.UtcTicks:D19}-{tx.TransactionId:N}-4", tenant.AccessToken);
        Assert.That(guest.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        Assert.That(admin.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That(invalid.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(oversized.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(invalidState.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public async Task Notifications_ReconciledExpiryAndLateSuccessRemainSeparateForBothRecipients()
    {
        InitFactory();
        var landlord = await RegisterAndLoginAsync($"owner.{Guid.NewGuid():N}@ictu.edu.vn", "LANDLORD");
        var tenant = await RegisterAndLoginAsync($"student.{Guid.NewGuid():N}@ictu.edu.vn", "STUDENT");
        SeedRoom("room-late-notice", landlord.UserId, deposit: 1_500_000m);
        using var created = await SendCreateDepositAsync(tenant.AccessToken, "room-late-notice", "late-notice");
        var tx = (await created.Content.ReadFromJsonAsync<DepositTransactionResponse>())!;
        _clock.CurrentUtc = tx.ExpiresAtUtc.AddMinutes(1);
        _momoHandler.OnQueryAsync = (doc, _, _) => Task.FromResult(CreateProviderQueryResponse(doc, 1005));
        using var expiry = await SendAuthorizedAsync(HttpMethod.Post,
            $"/api/v1/deposits/{tx.TransactionId}/reconcile", tenant.AccessToken);
        Assert.That(expiry.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var paid = BuildSignedMoMoIpnBody(tx.TransactionCode, 1_500_000L, 23456L, 0, "Successful.");
        using var late = await PostWebhookAsync(paid);
        using var retry = await PostWebhookAsync(paid);
        Assert.That(late.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        Assert.That(retry.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));

        foreach (var token in new[] { tenant.AccessToken, landlord.AccessToken })
        {
            var first = await ReadNotificationsAsync(token, "?pageSize=1");
            Assert.That(first.Items.Single().Status, Is.EqualTo("RequiresManualReview"));
            Assert.That(first.NextCursor, Is.Not.Null);
            var next = await ReadNotificationsAsync(token, $"?pageSize=1&before={first.NextCursor}");
            Assert.That(next.Items.Single().Status, Is.EqualTo("Expired"));
            Assert.That(next.Items.Single().CreatedAtUtc, Is.EqualTo(first.Items.Single().CreatedAtUtc));
            Assert.That(next.NextCursor, Is.Null);
        }
    }

    [Test]
    public async Task Webhook_SignedSuccessDuplicateConcurrentTamperedAndOutOfOrder_ProtectedWithoutMutatingRoomOrUS41()
    {
        InitFactory();
        var landlord = await RegisterAndLoginAsync($"landlord.{Guid.NewGuid():N}@ictu.edu.vn", "LANDLORD");
        var student = await RegisterAndLoginAsync($"student.{Guid.NewGuid():N}@ictu.edu.vn", "STUDENT");
        SeedRoom("room-wh-1", landlord.UserId, deposit: 1_500_000m, availableRoomCount: 1);

        var createRes = await SendCreateDepositAsync(student.AccessToken, "room-wh-1", "idem-wh-1");
        Assert.That(createRes.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var tx = (await createRes.Content.ReadFromJsonAsync<DepositTransactionResponse>())!;

        // 1. Invalid signature -> 401, status remains Pending.
        var badSigBody = BuildSignedMoMoIpnBody(tx.TransactionCode, 1_500_000L, 123456L, 0, "Success", overrideSignature: "deadbeef");
        using var badSigRes = await PostWebhookAsync(badSigBody);
        Assert.That(badSigRes.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

        // 2. Wrong amount (even with valid signature) -> 400, status remains Pending.
        var wrongAmtBody = BuildSignedMoMoIpnBody(tx.TransactionCode, 500_000L, 123457L, 0, "Success");
        using var wrongAmtRes = await PostWebhookAsync(wrongAmtBody);
        Assert.That(wrongAmtRes.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));

        // 3. Wrong currency -> 400, status remains Pending.
        var wrongCurBody = BuildSignedMoMoIpnBody(tx.TransactionCode, 1_500_000L, 123458L, 0, "Success", currency: "USD");
        using var wrongCurRes = await PostWebhookAsync(wrongCurBody);
        Assert.That(wrongCurRes.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));

        // 4. Unknown transaction reference -> 404.
        var unknownRefBody = BuildSignedMoMoIpnBody("DEP_UNKNOWN_REF", 1_500_000L, 123459L, 0, "Success");
        using var unknownRefRes = await PostWebhookAsync(unknownRefBody);
        Assert.That(unknownRefRes.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));

        // 5. Concurrent valid duplicate webhooks -> both acknowledged 204 No Content, single atomic state update.
        var validSuccessBody = BuildSignedMoMoIpnBody(tx.TransactionCode, 1_500_000L, 888999L, 0, "Successful.");
        var concurrentWebhooks = await Task.WhenAll(
            PostWebhookAsync(validSuccessBody),
            PostWebhookAsync(validSuccessBody),
            PostWebhookAsync(validSuccessBody));
        Assert.That(concurrentWebhooks.All(r => r.StatusCode == HttpStatusCode.NoContent), Is.True);

        // 6. Out-of-order Failure webhook after Succeeded -> acknowledged 204, status stays Succeeded!
        var lateFailureBody = BuildSignedMoMoIpnBody(tx.TransactionCode, 1_500_000L, 888999L, 1006, "User cancelled");
        using var lateFailRes = await PostWebhookAsync(lateFailureBody);
        Assert.That(lateFailRes.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));

        using var statusRes = await SendAuthorizedAsync(HttpMethod.Get, $"/api/v1/deposits/{tx.TransactionId}", student.AccessToken);
        var finalTx = (await statusRes.Content.ReadFromJsonAsync<DepositTransactionResponse>())!;
        Assert.Multiple(() =>
        {
            Assert.That(finalTx.Status, Is.EqualTo("Succeeded"));
            Assert.That(finalTx.ProviderTransactionId, Is.EqualTo("888999"));
            Assert.That(finalTx.PaidAtUtc, Is.Not.Null);
        });

        // 7. Verify Room state and US41 RentalConfirmation requests were NOT automatically mutated!
        var storedRoom = await _baseFactory.RoomRepository.GetByIdAsync("room-wh-1");
        Assert.Multiple(() =>
        {
            Assert.That(storedRoom!.Status, Is.EqualTo(Domain.Entities.RoomStatus.Available));
            Assert.That(storedRoom.AvailableRoomCount, Is.EqualTo(1));
            Assert.That(storedRoom.ModerationStatus, Is.EqualTo(ModerationStatus.Approved));
        });

        using var rentalListRes = await SendAuthorizedAsync(HttpMethod.Get, "/api/v1/rental-confirmation-requests", student.AccessToken);
        Assert.That(rentalListRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var rentalBody = await rentalListRes.Content.ReadAsStringAsync();
        Assert.That(rentalBody, Does.Contain("\"items\":[]"));
    }

    [Test]
    public async Task Reconcile_TimeoutDuringCreateAndQueryTimeoutAndLateSuccess_HandledSafely()
    {
        InitFactory(gatewayTimeoutSeconds: 1);
        var landlord = await RegisterAndLoginAsync($"landlord.{Guid.NewGuid():N}@ictu.edu.vn", "LANDLORD");
        var student = await RegisterAndLoginAsync($"student.{Guid.NewGuid():N}@ictu.edu.vn", "STUDENT");
        SeedRoom("room-rec-1", landlord.UserId, deposit: 1_500_000m, availableRoomCount: 1);
        SeedRoom("room-rec-2", landlord.UserId, deposit: 1_500_000m, availableRoomCount: 1);

        // Scenario A: Create times out -> 202 Accepted with status=Unknown (NOT Failed).
        _momoHandler.OnCreateAsync = async (_, _, ct) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(5), ct);
            return FakeMoMoSandboxHandler.JsonResponse(new { });
        };

        var createTimeoutRes = await SendCreateDepositAsync(student.AccessToken, "room-rec-1", "idem-rec-timeout");
        Assert.That(createTimeoutRes.StatusCode, Is.EqualTo(HttpStatusCode.Accepted));
        var unknownTx = (await createTimeoutRes.Content.ReadFromJsonAsync<DepositTransactionResponse>())!;
        Assert.That(unknownTx.Status, Is.EqualTo("Unknown"));

        // Query also times out -> 504 GatewayTimeout, transaction stays Unknown with attempts=1.
        _momoHandler.OnQueryAsync = async (_, _, ct) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(5), ct);
            return FakeMoMoSandboxHandler.JsonResponse(new { });
        };
        using var queryTimeoutRes = await SendAuthorizedAsync(HttpMethod.Post, $"/api/v1/deposits/{unknownTx.TransactionId}/reconcile", student.AccessToken);
        Assert.That(queryTimeoutRes.StatusCode, Is.EqualTo(HttpStatusCode.GatewayTimeout));

        // Connectivity restored -> Provider confirms order was paid -> Reconcile recovers to Succeeded!
        _momoHandler.OnQueryAsync = (doc, _, _) => Task.FromResult(FakeMoMoSandboxHandler.JsonResponse(new
        {
            partnerCode = SandboxPartnerCode,
            orderId = doc.RootElement.GetProperty("orderId").GetString()!,
            requestId = doc.RootElement.GetProperty("requestId").GetString()!,
            extraData = "",
            amount = 1_500_000L,
            transId = 777001L,
            payType = "qr",
            resultCode = 0,
            message = "Successful.",
            responseTime = _clock.CurrentUtc.AddMinutes(1).ToUnixTimeMilliseconds()
        }));

        using var recoverRes = await SendAuthorizedAsync(HttpMethod.Post, $"/api/v1/deposits/{unknownTx.TransactionId}/reconcile", student.AccessToken);
        Assert.That(recoverRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var recovered = (await recoverRes.Content.ReadFromJsonAsync<DepositTransactionResponse>())!;
        Assert.Multiple(() =>
        {
            Assert.That(recovered.Status, Is.EqualTo("Succeeded"));
            Assert.That(recovered.ProviderTransactionId, Is.EqualTo("777001"));
            Assert.That(recovered.ReconciliationAttempts, Is.EqualTo(2));
        });

        // Scenario B: Transaction expires via query -> then late valid success webhook arrives -> RequiresManualReview!
        _momoHandler.OnCreateAsync = null;
        var create2Res = await SendCreateDepositAsync(student.AccessToken, "room-rec-2", "idem-rec-late");
        var tx2 = (await create2Res.Content.ReadFromJsonAsync<DepositTransactionResponse>())!;

        _clock.CurrentUtc = _clock.CurrentUtc.AddMinutes(20);
        _momoHandler.OnQueryAsync = (doc, _, _) => Task.FromResult(FakeMoMoSandboxHandler.JsonResponse(new
        {
            partnerCode = SandboxPartnerCode,
            orderId = doc.RootElement.GetProperty("orderId").GetString()!,
            requestId = doc.RootElement.GetProperty("requestId").GetString()!,
            extraData = "",
            amount = 1_500_000L,
            transId = 0L,
            payType = "",
            resultCode = 1005,
            message = "Transaction expired.",
            responseTime = _clock.CurrentUtc.ToUnixTimeMilliseconds()
        }));

        using var expireRes = await SendAuthorizedAsync(HttpMethod.Post, $"/api/v1/deposits/{tx2.TransactionId}/reconcile", student.AccessToken);
        var expired = (await expireRes.Content.ReadFromJsonAsync<DepositTransactionResponse>())!;
        Assert.That(expired.Status, Is.EqualTo("Expired"));

        var lateSuccessBody = BuildSignedMoMoIpnBody(tx2.TransactionCode, 1_500_000L, 777002L, 0, "Successful.");
        using var lateSuccessRes = await PostWebhookAsync(lateSuccessBody);
        Assert.That(lateSuccessRes.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));

        using var afterLateRes = await SendAuthorizedAsync(HttpMethod.Get, $"/api/v1/deposits/{tx2.TransactionId}", student.AccessToken);
        var reviewed = (await afterLateRes.Content.ReadFromJsonAsync<DepositTransactionResponse>())!;
        Assert.Multiple(() =>
        {
            Assert.That(reviewed.Status, Is.EqualTo("RequiresManualReview"));
            Assert.That(reviewed.ProviderTransactionId, Is.EqualTo("777002"));
            Assert.That(reviewed.ManualReviewReason, Does.Contain("Expired"));
        });
    }

    [Test]
    public async Task Security_CrossStudentAccessBlockedAndReconcileRateLimitEnforced()
    {
        InitFactory(reconcilePermitLimit: 2);
        var landlordOwner = await RegisterAndLoginAsync($"landlord1.{Guid.NewGuid():N}@ictu.edu.vn", "LANDLORD");
        var otherLandlord = await RegisterAndLoginAsync($"landlord2.{Guid.NewGuid():N}@ictu.edu.vn", "LANDLORD");
        var studentA = await RegisterAndLoginAsync($"studentA.{Guid.NewGuid():N}@ictu.edu.vn", "STUDENT");
        var studentB = await RegisterAndLoginAsync($"studentB.{Guid.NewGuid():N}@ictu.edu.vn", "STUDENT");
        var adminToken = await CreateAdminAccessTokenAsync();
        SeedRoom("room-sec-1", landlordOwner.UserId, deposit: 1_500_000m, availableRoomCount: 1);

        var createRes = await SendCreateDepositAsync(studentA.AccessToken, "room-sec-1", "idem-sec-1");
        var tx = (await createRes.Content.ReadFromJsonAsync<DepositTransactionResponse>())!;

        // Object-level authorization checks
        Assert.That((await SendAuthorizedAsync(HttpMethod.Get, $"/api/v1/deposits/{tx.TransactionId}", studentB.AccessToken)).StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That((await SendAuthorizedAsync(HttpMethod.Post, $"/api/v1/deposits/{tx.TransactionId}/reconcile", studentB.AccessToken)).StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That((await SendAuthorizedAsync(HttpMethod.Get, $"/api/v1/deposits/{tx.TransactionId}", otherLandlord.AccessToken)).StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That((await SendAuthorizedAsync(HttpMethod.Get, $"/api/v1/deposits/{tx.TransactionId}", landlordOwner.AccessToken)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await SendAuthorizedAsync(HttpMethod.Post, $"/api/v1/deposits/{tx.TransactionId}/reconcile", landlordOwner.AccessToken)).StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That((await SendAuthorizedAsync(HttpMethod.Get, $"/api/v1/deposits/{tx.TransactionId}", adminToken)).StatusCode, Is.EqualTo(HttpStatusCode.OK));

        // Rate limit on manual reconcile endpoint (permit limit = 2)
        var r1 = await SendAuthorizedAsync(HttpMethod.Post, $"/api/v1/deposits/{tx.TransactionId}/reconcile", studentA.AccessToken);
        var r2 = await SendAuthorizedAsync(HttpMethod.Post, $"/api/v1/deposits/{tx.TransactionId}/reconcile", studentA.AccessToken);
        var r3 = await SendAuthorizedAsync(HttpMethod.Post, $"/api/v1/deposits/{tx.TransactionId}/reconcile", studentA.AccessToken);

        Assert.Multiple(() =>
        {
            Assert.That(r1.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(r2.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(r3.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests));
        });
    }

    [Test]
    public async Task CreateDeposit_ConcurrentSameIdempotencyKey_CreatesOnlySingleGatewayOrder()
    {
        InitFactory();
        var landlord = await RegisterAndLoginAsync($"landlord.{Guid.NewGuid():N}@ictu.edu.vn", "LANDLORD");
        var student = await RegisterAndLoginAsync($"student.{Guid.NewGuid():N}@ictu.edu.vn", "STUDENT");
        SeedRoom("room-idem-conc", landlord.UserId, deposit: 1_500_000m, availableRoomCount: 1);

        var responses = await Task.WhenAll(
            SendCreateDepositAsync(student.AccessToken, "room-idem-conc", "same-concurrent-key"),
            SendCreateDepositAsync(student.AccessToken, "room-idem-conc", "same-concurrent-key"),
            SendCreateDepositAsync(student.AccessToken, "room-idem-conc", "same-concurrent-key"));

        var createdOrReplayed = responses
            .Where(r => r.StatusCode is HttpStatusCode.Created or HttpStatusCode.OK)
            .ToArray();
        var inProgress = responses
            .Where(r => r.StatusCode == HttpStatusCode.Conflict)
            .ToArray();

        Assert.Multiple(() =>
        {
            Assert.That(createdOrReplayed.Length, Is.GreaterThanOrEqualTo(1));
            Assert.That(createdOrReplayed.Length + inProgress.Length, Is.EqualTo(3));
            Assert.That(_momoHandler.CreateRequestCount, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task Webhook_FailedPaymentReleasesRoomSlotSoAnotherStudentCanDeposit()
    {
        InitFactory();
        var landlord = await RegisterAndLoginAsync($"landlord.{Guid.NewGuid():N}@ictu.edu.vn", "LANDLORD");
        var studentA = await RegisterAndLoginAsync($"studentA.{Guid.NewGuid():N}@ictu.edu.vn", "STUDENT");
        var studentB = await RegisterAndLoginAsync($"studentB.{Guid.NewGuid():N}@ictu.edu.vn", "STUDENT");
        SeedRoom("room-fail-release", landlord.UserId, deposit: 1_500_000m, availableRoomCount: 1);

        var resA = await SendCreateDepositAsync(studentA.AccessToken, "room-fail-release", "idem-a-1");
        Assert.That(resA.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var txA = (await resA.Content.ReadFromJsonAsync<DepositTransactionResponse>())!;

        // While Student A is Pending, Student B is blocked (409).
        var blockedB = await SendCreateDepositAsync(studentB.AccessToken, "room-fail-release", "idem-b-1");
        Assert.That(blockedB.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));

        // Signed MoMo Failure webhook arrives for Student A (resultCode 1006 = user cancelled).
        var failBody = BuildSignedMoMoIpnBody(txA.TransactionCode, 1_500_000L, 444555L, 1006, "User cancelled payment.");
        using var whRes = await PostWebhookAsync(failBody);
        Assert.That(whRes.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));

        using var checkA = await SendAuthorizedAsync(HttpMethod.Get, $"/api/v1/deposits/{txA.TransactionId}", studentA.AccessToken);
        var failedA = (await checkA.Content.ReadFromJsonAsync<DepositTransactionResponse>())!;
        Assert.That(failedA.Status, Is.EqualTo("Failed"));

        // Now Student B can reserve the released room slot!
        var retryB = await SendCreateDepositAsync(studentB.AccessToken, "room-fail-release", "idem-b-2");
        Assert.That(retryB.StatusCode, Is.EqualTo(HttpStatusCode.Created));
    }

    [Test]
    public async Task Reconcile_InitiatingTransactionInterruptedBeforePendingSave_RecoversToSucceededViaQuery()
    {
        InitFactory();
        var landlord = await RegisterAndLoginAsync($"landlord.{Guid.NewGuid():N}@ictu.edu.vn", "LANDLORD");
        var student = await RegisterAndLoginAsync($"student.{Guid.NewGuid():N}@ictu.edu.vn", "STUDENT");
        SeedRoom("room-crash-rec", landlord.UserId, deposit: 1_500_000m, availableRoomCount: 1);

        // Simulate a process crash right after persisting Initiating locally and MoMo accepting the order,
        // before the Backend could save Pending.
        var txId = Guid.NewGuid();
        var txCode = DepositTransaction.GenerateTransactionCode(txId, _clock.CurrentUtc);
        var initiating = DepositTransaction.CreateInitiating(
            txId, txCode, student.UserId, landlord.UserId, "room-crash-rec", "Room room-crash-rec",
            1_500_000m, "VND", "MoMo", DepositTransaction.SandboxEnvironment, "crash-key-hash",
            _clock.CurrentUtc, _clock.CurrentUtc.AddMinutes(15));

        using (var scope = _factory.Services.CreateScope())
        {
            var repo = scope.ServiceProvider.GetRequiredService<IDepositTransactionRepository>();
            await repo.CreateInitiatingWithRoomCapacityAsync(initiating, 1, _clock.CurrentUtc);
        }

        _momoHandler.OnQueryAsync = (doc, _, _) => Task.FromResult(FakeMoMoSandboxHandler.JsonResponse(new
        {
            partnerCode = SandboxPartnerCode,
            orderId = doc.RootElement.GetProperty("orderId").GetString()!,
            requestId = doc.RootElement.GetProperty("requestId").GetString()!,
            extraData = "",
            amount = 1_500_000L,
            transId = 999888L,
            payType = "webApp",
            resultCode = 0,
            message = "Successful.",
            responseTime = _clock.CurrentUtc.AddMinutes(2).ToUnixTimeMilliseconds()
        }));

        using var reconcileRes = await SendAuthorizedAsync(HttpMethod.Post, $"/api/v1/deposits/{txId}/reconcile", student.AccessToken);
        Assert.That(reconcileRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var recovered = (await reconcileRes.Content.ReadFromJsonAsync<DepositTransactionResponse>())!;
        Assert.Multiple(() =>
        {
            Assert.That(recovered.Status, Is.EqualTo("Succeeded"));
            Assert.That(recovered.ProviderTransactionId, Is.EqualTo("999888"));
        });
    }

    [Test]
    public async Task CreateDeposit_WhenFeatureDisabledEvenWithCredentials_Returns503WithoutCreatingTransactionOrCallingGateway()
    {
        InitFactory(depositEnabled: false);
        var landlord = await RegisterAndLoginAsync($"landlord.{Guid.NewGuid():N}@ictu.edu.vn", "LANDLORD");
        var student = await RegisterAndLoginAsync($"student.{Guid.NewGuid():N}@ictu.edu.vn", "STUDENT");
        SeedRoom("room-disabled-int", landlord.UserId, deposit: 1_500_000m, availableRoomCount: 1);

        using var response = await SendCreateDepositAsync(student.AccessToken, "room-disabled-int", "idem-disabled-int");
        var body = await response.Content.ReadAsStringAsync();

        using var scope = _factory.Services.CreateScope();
        var repo = scope.ServiceProvider.GetRequiredService<IDepositTransactionRepository>();
        var pending = await repo.ListPendingForReconciliationAsync(_clock.CurrentUtc.AddHours(1), 50);

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.ServiceUnavailable));
            Assert.That(body, Does.Contain("deposit_payment_disabled"));
            Assert.That(_momoHandler.CreateRequestCount, Is.EqualTo(0));
            Assert.That(pending, Is.Empty);
        });
    }

    [Test]
    public async Task CreateDeposit_PendingWebhookArrivesBeforeMoMoCreateReturns_BackfillsPaymentUrlEndToEnd()
    {
        InitFactory();
        var landlord = await RegisterAndLoginAsync($"landlord.{Guid.NewGuid():N}@ictu.edu.vn", "LANDLORD");
        var student = await RegisterAndLoginAsync($"student.{Guid.NewGuid():N}@ictu.edu.vn", "STUDENT");
        SeedRoom("room-url-backfill", landlord.UserId, deposit: 1_500_000m, availableRoomCount: 1);

        _momoHandler.OnCreateAsync = async (doc, _, _) =>
        {
            var orderId = doc.RootElement.GetProperty("orderId").GetString()!;
            var amount = doc.RootElement.GetProperty("amount").GetInt64();

            // Simulate MoMo Pending IPN arriving BEFORE the synchronous create HTTP response completes.
            var pendingIpn = BuildSignedMoMoIpnBody(orderId, amount, 321321L, 1000, "Pending confirmation.");
            using var ipnResponse = await PostWebhookAsync(pendingIpn);
            Assert.That(ipnResponse.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));

            return FakeMoMoSandboxHandler.JsonResponse(new
            {
                partnerCode = SandboxPartnerCode,
                orderId,
                requestId = orderId,
                amount,
                responseTime = _clock.CurrentUtc.ToUnixTimeMilliseconds(),
                message = "Successful.",
                resultCode = 0,
                payUrl = $"https://test-payment.momo.vn/v2/gateway/pay?t={orderId}"
            });
        };

        using var createRes = await SendCreateDepositAsync(student.AccessToken, "room-url-backfill", "idem-url-backfill");
        Assert.That(createRes.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var created = (await createRes.Content.ReadFromJsonAsync<DepositTransactionResponse>())!;

        using var getRes = await SendAuthorizedAsync(HttpMethod.Get, $"/api/v1/deposits/{created.TransactionId}", student.AccessToken);
        var fetched = (await getRes.Content.ReadFromJsonAsync<DepositTransactionResponse>())!;

        Assert.Multiple(() =>
        {
            Assert.That(created.Status, Is.EqualTo("Pending"));
            Assert.That(created.PaymentUrl, Is.EqualTo($"https://test-payment.momo.vn/v2/gateway/pay?t={created.TransactionCode}"));
            Assert.That(fetched.Status, Is.EqualTo("Pending"));
            Assert.That(fetched.PaymentUrl, Is.EqualTo(created.PaymentUrl));
        });
    }

    [Test]
    public async Task Reconcile_IncompleteMoMoQueryResponse_Returns503AndNeverMarksSucceeded()
    {
        InitFactory();
        var landlord = await RegisterAndLoginAsync($"landlord.{Guid.NewGuid():N}@ictu.edu.vn", "LANDLORD");
        var student = await RegisterAndLoginAsync($"student.{Guid.NewGuid():N}@ictu.edu.vn", "STUDENT");
        SeedRoom("room-incomplete-q", landlord.UserId, deposit: 1_500_000m, availableRoomCount: 1);

        using var createRes = await SendCreateDepositAsync(student.AccessToken, "room-incomplete-q", "idem-inc-q");
        var tx = (await createRes.Content.ReadFromJsonAsync<DepositTransactionResponse>())!;

        // Simulate incomplete MoMo query JSON missing resultCode and orderId.
        _momoHandler.OnQueryAsync = (_, _, _) => Task.FromResult(FakeMoMoSandboxHandler.JsonResponse(new
        {
            partnerCode = SandboxPartnerCode,
            amount = 1_500_000L,
            transId = 123456L,
            message = "Incomplete payload"
        }));

        using var reconcileRes = await SendAuthorizedAsync(HttpMethod.Post, $"/api/v1/deposits/{tx.TransactionId}/reconcile", student.AccessToken);
        using var getRes = await SendAuthorizedAsync(HttpMethod.Get, $"/api/v1/deposits/{tx.TransactionId}", student.AccessToken);
        var fetched = (await getRes.Content.ReadFromJsonAsync<DepositTransactionResponse>())!;

        Assert.Multiple(() =>
        {
            Assert.That(reconcileRes.StatusCode, Is.EqualTo(HttpStatusCode.ServiceUnavailable));
            Assert.That(fetched.Status, Is.EqualTo("Pending"));
            Assert.That(fetched.ProviderTransactionId, Is.Null);
        });
    }

    [Test]
    public async Task Webhook_SignedSuccessWithZeroTransId_Returns400AndAllowsSubsequentValidSuccessWebhook()
    {
        InitFactory();
        var landlord = await RegisterAndLoginAsync($"landlord.{Guid.NewGuid():N}@ictu.edu.vn", "LANDLORD");
        var student = await RegisterAndLoginAsync($"student.{Guid.NewGuid():N}@ictu.edu.vn", "STUDENT");
        SeedRoom("room-wh-zero-tx", landlord.UserId, deposit: 1_500_000m, availableRoomCount: 1);

        using var createRes = await SendCreateDepositAsync(student.AccessToken, "room-wh-zero-tx", "idem-wh-zero-tx");
        var tx = (await createRes.Content.ReadFromJsonAsync<DepositTransactionResponse>())!;

        // 1. Valid HMAC signature, resultCode = 0, but transId = 0 -> MUST reject with 400 and keep Pending.
        var zeroTransIdBody = BuildSignedMoMoIpnBody(tx.TransactionCode, 1_500_000L, 0L, 0, "Successful.");
        using var badWhRes = await PostWebhookAsync(zeroTransIdBody);
        var badBody = await badWhRes.Content.ReadAsStringAsync();

        using var checkAfterBad = await SendAuthorizedAsync(HttpMethod.Get, $"/api/v1/deposits/{tx.TransactionId}", student.AccessToken);
        var txAfterBad = (await checkAfterBad.Content.ReadFromJsonAsync<DepositTransactionResponse>())!;

        Assert.Multiple(() =>
        {
            Assert.That(badWhRes.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(badBody, Does.Contain("invalid_provider_transaction_id"));
            Assert.That(txAfterBad.Status, Is.EqualTo("Pending"));
            Assert.That(txAfterBad.ProviderTransactionId, Is.Null);
        });

        // 2. Subsequent signed success webhook with real positive transId transitions cleanly to Succeeded.
        var validBody = BuildSignedMoMoIpnBody(tx.TransactionCode, 1_500_000L, 654321L, 0, "Successful.");
        using var validWhRes = await PostWebhookAsync(validBody);
        using var checkAfterValid = await SendAuthorizedAsync(HttpMethod.Get, $"/api/v1/deposits/{tx.TransactionId}", student.AccessToken);
        var txAfterValid = (await checkAfterValid.Content.ReadFromJsonAsync<DepositTransactionResponse>())!;

        Assert.Multiple(() =>
        {
            Assert.That(validWhRes.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            Assert.That(txAfterValid.Status, Is.EqualTo("Succeeded"));
            Assert.That(txAfterValid.ProviderTransactionId, Is.EqualTo("654321"));
        });
    }

    private Room SeedRoom(string roomId, Guid landlordId, decimal? deposit, int? availableRoomCount = 1)
    {
        var room = new Room
        {
            Id = roomId,
            CampusId = "campus-ictu",
            Title = $"Room {roomId}",
            Price = 2_000_000m,
            Deposit = deposit,
            Area = 25,
            Address = "Thai Nguyen",
            LandlordId = landlordId,
            Status = Domain.Entities.RoomStatus.Available,
            ModerationStatus = ModerationStatus.Approved,
            IsPublished = true,
            IsVerified = true,
            RequiresAdminApproval = false,
            AvailableRoomCount = availableRoomCount
        };
        _baseFactory.RoomRepository.Upsert(room);
        return room;
    }

    private async Task<AuthSessionResponse> RegisterAndLoginAsync(string email, string role)
    {
        var reg = await _client.PostAsJsonAsync("/api/v1/auth/register", new RegisterUserRequest(email, "StrongPassword123!", role, TermsAccepted: true, TermsVersion: "2026-01", PrivacyAccepted: true, PrivacyVersion: "2026-01", AgeConfirmed: true, TermsDocumentHash: AuthWebApplicationFactory.TestTermsDocumentHash, PrivacyDocumentHash: AuthWebApplicationFactory.TestPrivacyDocumentHash));
        Assert.That(reg.StatusCode, Is.EqualTo(HttpStatusCode.Created));

        var login = await _client.PostAsJsonAsync("/api/v1/auth/login", new LoginWithEmailRequest(email, "StrongPassword123!"));
        Assert.That(login.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        return (await login.Content.ReadFromJsonAsync<AuthSessionResponse>())!;
    }

    private async Task<string> CreateAdminAccessTokenAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var userRepository = scope.ServiceProvider.GetRequiredService<IUserRepository>();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var tokenService = scope.ServiceProvider.GetRequiredService<ITokenService>();
        var adminUser = User.ProvisionAdminUser(
            EmailAddress.Create($"admin.deposit.{Guid.NewGuid():N}@ictu.edu.vn"),
            "hashed-password",
            DateTimeOffset.UtcNow);
        await userRepository.AddAsync(adminUser);
        await unitOfWork.SaveChangesAsync();
        return tokenService.GenerateAccessToken(adminUser, DateTimeOffset.UtcNow).Token;
    }

    private Task<HttpResponseMessage> SendCreateDepositAsync(string accessToken, string roomId, string idempotencyKey)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/deposits")
        {
            Content = JsonContent.Create(new CreateDepositTransactionRequest(roomId))
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        request.Headers.Add("Idempotency-Key", idempotencyKey);
        return _client.SendAsync(request);
    }

    private Task<HttpResponseMessage> SendAuthorizedAsync(HttpMethod method, string url, string token, object? body = null)
    {
        var request = new HttpRequestMessage(method, url);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return _client.SendAsync(request);
    }

    private Task<HttpResponseMessage> PostWebhookAsync(string rawJsonBody)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/payments/momo/webhook")
        {
            Content = new StringContent(rawJsonBody, Encoding.UTF8, "application/json")
        };
        return _client.SendAsync(request);
    }

    private string BuildSignedMoMoIpnBody(
        string orderId,
        long amount,
        long transId,
        int resultCode,
        string message,
        string? overrideSignature = null,
        string? currency = null)
    {
        var responseTime = _clock.CurrentUtc.AddMinutes(1).ToUnixTimeMilliseconds();
        var rawSig = MoMoSandboxPaymentGateway.BuildIpnRawSignature(
            accessKey: SandboxAccessKey,
            amount: amount,
            extraData: "",
            message: message,
            orderId: orderId,
            orderInfo: $"Room deposit {orderId}",
            orderType: "momo_wallet",
            partnerCode: SandboxPartnerCode,
            payType: "qr",
            requestId: orderId,
            responseTime: responseTime,
            resultCode: resultCode,
            transId: transId);

        var signature = overrideSignature ?? MoMoSandboxPaymentGateway.ComputeHmacSha256Hex(rawSig, SandboxSecretKey);

        var payload = new Dictionary<string, object?>
        {
            ["partnerCode"] = SandboxPartnerCode,
            ["orderId"] = orderId,
            ["requestId"] = orderId,
            ["amount"] = amount,
            ["orderInfo"] = $"Room deposit {orderId}",
            ["orderType"] = "momo_wallet",
            ["transId"] = transId,
            ["resultCode"] = resultCode,
            ["message"] = message,
            ["payType"] = "qr",
            ["responseTime"] = responseTime,
            ["extraData"] = "",
            ["signature"] = signature
        };

        if (!string.IsNullOrWhiteSpace(currency))
        {
            payload["currency"] = currency;
        }

        return JsonSerializer.Serialize(payload);
    }
}
