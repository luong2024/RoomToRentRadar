using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using RoomToRentRadar.Api.BackgroundJobs;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Payments;
using RoomToRentRadar.Ports.Contracts.Responses.Payments;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadarUnitTests.TestInfrastructure;

namespace RoomToRentRadarUnitTests.Api;

[TestFixture]
public class PaymentsEndpointsIntegrationTests
{
    private const string IpnSecret = "test-ipn-secret";
    private const string PublicBaseUrl = "https://pay.example.test";
    private const string CheckoutInitUrl = "https://pay-sandbox.sepay.vn/v1/checkout/init";
    private const string CheckoutOrigin = "https://pay-sandbox.sepay.vn";
    private const string CardNumberPii = "4111111111111111";
    private const string CardHolderPii = "Nguyen Van A";

    private static readonly DateTime DefaultNow = new(2026, 12, 16, 9, 0, 0, DateTimeKind.Utc);

    private FakeClock _clock = null!;
    private CapturingPushPort _pushCapture = null!;
    private FakePaymentProvider _fakeProvider = null!;
    private TestApiFactory _factory = null!;

    [SetUp]
    public void SetUp()
    {
        _clock = new FakeClock();
        _pushCapture = new CapturingPushPort();
        _fakeProvider = new FakePaymentProvider();
        _factory = CreateFactory(_clock, _pushCapture, _fakeProvider);
    }

    [TearDown]
    public void TearDown()
    {
        _factory.Dispose();
    }


    [Test]
    public async Task CreateOrder_Happy_Returns201EtagAndLaunchAction_ThenIdempotentReplayReturns200WithNullActionAndNoNewRows()
    {
        SeedUser(_factory, "landlord-1", "Landlord", isVerified: true);
        SeedUser(_factory, "payer-1", "Student");
        SeedUser(_factory, "payer-2", "Student");
        SeedRoom(_factory, "room-1", "landlord-1", depositVnd: 500_000);
        SeedRoom(_factory, "room-2", "landlord-1", depositVnd: 500_000);

        using var payer1 = _factory.CreateAuthenticatedClient("payer-1", "Student");
        using var payer2 = _factory.CreateAuthenticatedClient("payer-2", "Student");

        var now = _clock.UtcNow;
        using var createdResponse = await SendCreateOrderAsync(payer1, "key-1", "RoomDeposit", "room-1");
        var createdRaw = await createdResponse.Content.ReadAsStringAsync();
        Assert.That(createdResponse.StatusCode, Is.EqualTo(HttpStatusCode.Created), createdRaw);
        AssertStrongEtag(createdResponse, "\"1\"");

        using var createdDoc = JsonDocument.Parse(createdRaw);
        var createdRoot = createdDoc.RootElement;
        Assert.Multiple(() =>
        {
            Assert.That(createdRoot.TryGetProperty("paymentOrderId", out _), Is.True, "JSON must be camelCase.");
            Assert.That(createdRoot.GetProperty("status").GetString(), Is.EqualTo("Created"));
            Assert.That(createdRoot.GetProperty("attemptCount").GetInt32(), Is.EqualTo(1));
            Assert.That(createdRoot.GetProperty("amountVnd").GetInt64(), Is.EqualTo(500_000));
            Assert.That(createdRoot.GetProperty("currency").GetString(), Is.EqualTo("VND"));
            Assert.That(createdRoot.GetProperty("provider").GetString(), Is.EqualTo("SepayGateway"));
            Assert.That(createdRoot.GetProperty("purposeType").GetString(), Is.EqualTo("RoomDeposit"));
            Assert.That(createdRoot.GetProperty("roomId").GetString(), Is.EqualTo("room-1"));
            Assert.That(ParseUtc(createdRoot.GetProperty("createdAtUtc").GetString()), Is.EqualTo(now));
            Assert.That(ParseUtc(createdRoot.GetProperty("expiresAtUtc").GetString()), Is.EqualTo(now.AddMinutes(15)));
        });

        var orderId = createdRoot.GetProperty("paymentOrderId").GetString()!;
        Assert.That(orderId, Does.Match("^[0-9a-f]{32}$"));

        var checkoutAction = createdRoot.GetProperty("checkoutAction");
        Assert.That(checkoutAction.ValueKind, Is.EqualTo(JsonValueKind.Object));
        var launchType = checkoutAction.GetProperty("launchType").GetString();
        var launchUrl = checkoutAction.GetProperty("launchUrl").GetString()!;
        var actionExpiresAtUtc = ParseUtc(checkoutAction.GetProperty("expiresAtUtc").GetString());
        var rawToken = launchUrl[(launchUrl.LastIndexOf('/') + 1)..];

        Assert.Multiple(() =>
        {
            Assert.That(launchType, Is.EqualTo("ServerLandingPage"));
            Assert.That(launchUrl, Does.StartWith($"{PublicBaseUrl}/api/payments/checkout/"));
            Assert.That(rawToken, Does.Match("^[A-Za-z0-9_-]{43}$"));
            Assert.That(actionExpiresAtUtc, Is.EqualTo(now.AddMinutes(5)));
            Assert.That(actionExpiresAtUtc, Is.LessThanOrEqualTo(now.AddMinutes(15)));
        });

        var expectedHash = Sha256Hex(rawToken);
        var orderRows = Query(_factory, "SELECT * FROM PaymentOrders;");
        var attemptRows = Query(_factory, "SELECT * FROM PaymentAttempts;");
        Assert.Multiple(() =>
        {
            Assert.That(orderRows, Has.Count.EqualTo(1));
            Assert.That(attemptRows, Has.Count.EqualTo(1));
        });

        var orderRow = orderRows.Single();
        var attemptRow = attemptRows.Single();
        var attemptId = (string)attemptRow["Id"]!;
        Assert.Multiple(() =>
        {
            Assert.That(orderRow["Id"], Is.EqualTo(orderId));
            Assert.That(orderRow["PayerUserId"], Is.EqualTo("payer-1"));
            Assert.That(orderRow["Status"], Is.EqualTo("Created"));
            Assert.That(ToLong(orderRow["Version"]), Is.EqualTo(1L));
            Assert.That(attemptRow["PaymentOrderId"], Is.EqualTo(orderId));
            Assert.That(ToLong(attemptRow["AttemptNumber"]), Is.EqualTo(1L));
            Assert.That(attemptRow["Status"], Is.EqualTo("Initiated"));
            Assert.That(attemptRow["ProviderOrderRef"], Is.EqualTo($"RTR-{orderId[..12]}-A1"));
            Assert.That(attemptRow["LaunchTokenHash"], Is.EqualTo(expectedHash));
            Assert.That(attemptRow["LaunchTokenHash"], Is.Not.EqualTo(rawToken));
        });

        var persistedValues = ReadTableTextValues(_factory, "PaymentOrders")
            .Concat(ReadTableTextValues(_factory, "PaymentAttempts"))
            .ToList();
        Assert.That(
            persistedValues.Any(value => value.Contains(rawToken, StringComparison.Ordinal)),
            Is.False,
            "The raw launch token must never be persisted.");
        Assert.That(
            persistedValues.Any(value => value.Contains("/api/payments/checkout/", StringComparison.Ordinal)),
            Is.False,
            "The launch URL must never be persisted.");

        using var replayResponse = await SendCreateOrderAsync(payer1, "key-1", "RoomDeposit", "room-1");
        var replayRaw = await replayResponse.Content.ReadAsStringAsync();
        Assert.That(replayResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK), replayRaw);
        AssertStrongEtag(replayResponse, "\"1\"");

        var replay = Deserialize<PaymentOrderDetailDto>(replayRaw);
        Assert.Multiple(() =>
        {
            Assert.That(replay.PaymentOrderId, Is.EqualTo(orderId));
            Assert.That(replay.CheckoutAction, Is.Null);
            Assert.That(replay.Status, Is.EqualTo(PaymentOrderStatus.Created));
            Assert.That(replay.AttemptCount, Is.EqualTo(1));
            Assert.That(ScalarLong(_factory, "SELECT COUNT(1) FROM PaymentOrders;"), Is.EqualTo(1L));
            Assert.That(ScalarLong(_factory, "SELECT COUNT(1) FROM PaymentAttempts;"), Is.EqualTo(1L));
        });

        using var conflictResponse = await SendCreateOrderAsync(payer1, "key-1", "RoomDeposit", "room-2");
        await AssertProblemAsync(conflictResponse, HttpStatusCode.Conflict, ProblemCodes.PaymentIdempotencyConflict);
        Assert.Multiple(() =>
        {
            Assert.That(ScalarLong(_factory, "SELECT COUNT(1) FROM PaymentOrders;"), Is.EqualTo(1L));
            Assert.That(ScalarLong(_factory, "SELECT COUNT(1) FROM PaymentAttempts;"), Is.EqualTo(1L));
        });

        using var payer2Response = await SendCreateOrderAsync(payer2, "key-1", "RoomDeposit", "room-2");
        var payer2Raw = await payer2Response.Content.ReadAsStringAsync();
        Assert.That(payer2Response.StatusCode, Is.EqualTo(HttpStatusCode.Created), payer2Raw);
        AssertStrongEtag(payer2Response, "\"1\"");
        var payer2Order = Deserialize<PaymentOrderDetailDto>(payer2Raw);
        Assert.Multiple(() =>
        {
            Assert.That(payer2Order.PaymentOrderId, Is.Not.EqualTo(orderId));
            Assert.That(payer2Order.CheckoutAction, Is.Not.Null);
            Assert.That(ScalarLong(_factory, "SELECT COUNT(1) FROM PaymentOrders;"), Is.EqualTo(2L));
            Assert.That(ScalarLong(_factory, "SELECT COUNT(1) FROM PaymentAttempts;"), Is.EqualTo(2L));
            Assert.That(SingleRow(_factory, "SELECT * FROM PaymentOrders WHERE Id = @id;", ("@id", orderId))["Status"], Is.EqualTo("Created"));
            Assert.That(SingleRow(_factory, "SELECT * FROM PaymentAttempts WHERE PaymentOrderId = @id;", ("@id", orderId))["Status"], Is.EqualTo("Initiated"));
            Assert.That(attemptId, Is.Not.Empty);
        });
    }


    [Test]
    public async Task CreateOrder_AuthAndEligibilityMatrix()
    {
        SeedUser(_factory, "landlord-1", "Landlord", isVerified: true);
        SeedUser(_factory, "student-a", "Student");
        SeedUser(_factory, "student-b", "Student");
        SeedUser(_factory, "locked-student", "Student", isLockedByAdmin: true);
        SeedUser(_factory, "admin-1", "Admin");

        SeedRoom(_factory, "room-1", "landlord-1", depositVnd: 500_000);
        SeedRoom(_factory, "room-2", "landlord-1", depositVnd: 500_000);
        SeedRoom(_factory, "room-3", "landlord-1", depositVnd: 500_000);
        SeedRoom(_factory, "room-zero", "landlord-1", depositVnd: 0);
        SeedRoom(_factory, "room-rented", "landlord-1", depositVnd: 500_000, status: ListingStatus.Rented);

        using var studentA = _factory.CreateAuthenticatedClient("student-a", "Student");
        using var studentB = _factory.CreateAuthenticatedClient("student-b", "Student");
        using var landlord = _factory.CreateAuthenticatedClient("landlord-1", "Landlord");
        using var lockedStudent = _factory.CreateAuthenticatedClient("locked-student", "Student");
        using var admin = _factory.CreateAuthenticatedClient("admin-1", "Admin");

        using (var anonymousResponse = await SendCreateOrderAsync(_factory.Client, "anon-key", "RoomDeposit", "room-1"))
        {
            await AssertProblemAsync(anonymousResponse, HttpStatusCode.Unauthorized, ProblemCodes.Unauthorized);
        }

        using (var landlordResponse = await SendCreateOrderAsync(landlord, "landlord-key", "RoomDeposit", "room-1"))
        {
            await AssertProblemAsync(landlordResponse, HttpStatusCode.Forbidden, ProblemCodes.PaymentNotAllowed);
        }

        using (var lockedResponse = await SendCreateOrderAsync(lockedStudent, "locked-key", "RoomDeposit", "room-1"))
        {
            await AssertProblemAsync(lockedResponse, HttpStatusCode.Forbidden, ProblemCodes.AccountLocked);
        }

        foreach (var invalidPurpose in new[] { "Deposit", "1" })
        {
            using var invalidResponse = await SendCreateOrderAsync(studentA, $"bad-purpose-{invalidPurpose}", invalidPurpose, "room-1");
            await AssertProblemAsync(invalidResponse, HttpStatusCode.BadRequest, ProblemCodes.PaymentInvalidPurpose);
        }

        using (var missingKeyResponse = await SendCreateOrderAsync(studentA, idempotencyKey: null, "RoomDeposit", "room-1"))
        {
            await AssertProblemAsync(missingKeyResponse, HttpStatusCode.BadRequest, ProblemCodes.ValidationFailed);
        }

        using (var zeroDepositResponse = await SendCreateOrderAsync(studentA, "zero-key", "RoomDeposit", "room-zero"))
        {
            await AssertProblemAsync(zeroDepositResponse, HttpStatusCode.Conflict, ProblemCodes.RoomNotDepositable);
        }

        using (var rentedRoomResponse = await SendCreateOrderAsync(studentA, "rented-key", "RoomDeposit", "room-rented"))
        {
            await AssertProblemAsync(rentedRoomResponse, HttpStatusCode.Conflict, ProblemCodes.RoomNotDepositable);
        }

        using (var adminResponse = await SendCreateOrderAsync(admin, "admin-key-1", "RoomDeposit", "room-1"))
        {
            var adminRaw = await adminResponse.Content.ReadAsStringAsync();
            Assert.That(adminResponse.StatusCode, Is.EqualTo(HttpStatusCode.Created), adminRaw);
            AssertStrongEtag(adminResponse, "\"1\"");
            Assert.That(Deserialize<PaymentOrderDetailDto>(adminRaw).Status, Is.EqualTo(PaymentOrderStatus.Created));
        }

        using (var roomHoldResponse = await SendCreateOrderAsync(studentB, "b-key-1", "RoomDeposit", "room-1"))
        {
            await AssertProblemAsync(roomHoldResponse, HttpStatusCode.Conflict, ProblemCodes.RoomDepositInProgress);
        }

        using (var studentBFirst = await SendCreateOrderAsync(studentB, "b-key-2", "RoomDeposit", "room-2"))
        {
            Assert.That(studentBFirst.StatusCode, Is.EqualTo(HttpStatusCode.Created), await studentBFirst.Content.ReadAsStringAsync());
        }

        using (var studentBSecond = await SendCreateOrderAsync(studentB, "b-key-3", "RoomDeposit", "room-3"))
        {
            await AssertProblemAsync(studentBSecond, HttpStatusCode.Conflict, ProblemCodes.ActivePaymentOrderExists);
        }
    }


    [Test]
    public async Task PayerReads_AntiIdorAndPaging()
    {
        SeedUser(_factory, "landlord-1", "Landlord", isVerified: true);
        SeedUser(_factory, "payer-1", "Student");
        SeedUser(_factory, "payer-2", "Student");
        SeedRoom(_factory, "room-1", "landlord-1", depositVnd: 500_000);
        SeedRoom(_factory, "room-2", "landlord-1", depositVnd: 500_000);

        using var payer1 = _factory.CreateAuthenticatedClient("payer-1", "Student");
        using var payer2 = _factory.CreateAuthenticatedClient("payer-2", "Student");
        using var landlord = _factory.CreateAuthenticatedClient("landlord-1", "Landlord");

        using var create1Response = await SendCreateOrderAsync(payer1, "payer1-key", "RoomDeposit", "room-1");
        Assert.That(create1Response.StatusCode, Is.EqualTo(HttpStatusCode.Created), await create1Response.Content.ReadAsStringAsync());
        var orderA = Deserialize<PaymentOrderDetailDto>(await create1Response.Content.ReadAsStringAsync());

        using var create2Response = await SendCreateOrderAsync(payer2, "payer2-key", "RoomDeposit", "room-2");
        Assert.That(create2Response.StatusCode, Is.EqualTo(HttpStatusCode.Created), await create2Response.Content.ReadAsStringAsync());
        var orderB = Deserialize<PaymentOrderDetailDto>(await create2Response.Content.ReadAsStringAsync());

        using (var foreignResponse = await payer2.GetAsync($"/api/me/payment-orders/{orderA.PaymentOrderId}"))
        {
            var foreignPayload = await foreignResponse.Content.ReadAsStringAsync();
            await AssertProblemAsync(foreignResponse, HttpStatusCode.NotFound, ProblemCodes.NotFound, foreignPayload);
            using var foreignDoc = JsonDocument.Parse(foreignPayload);
            Assert.Multiple(() =>
            {
                Assert.That(foreignPayload, Does.Not.Contain("room-1"));
                Assert.That(foreignDoc.RootElement.TryGetProperty("paymentOrderId", out _), Is.False);
                Assert.That(foreignDoc.RootElement.TryGetProperty("roomId", out _), Is.False);
                Assert.That(foreignDoc.RootElement.TryGetProperty("items", out _), Is.False);
            });
        }

        using (var ownerResponse = await payer1.GetAsync($"/api/me/payment-orders/{orderA.PaymentOrderId}"))
        {
            var ownerRaw = await ownerResponse.Content.ReadAsStringAsync();
            Assert.That(ownerResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK), ownerRaw);
            AssertStrongEtag(ownerResponse, "\"1\"");
            var ownerOrder = Deserialize<PaymentOrderDetailDto>(ownerRaw);
            Assert.Multiple(() =>
            {
                Assert.That(ownerOrder.PaymentOrderId, Is.EqualTo(orderA.PaymentOrderId));
                Assert.That(ownerOrder.RoomId, Is.EqualTo("room-1"));
                Assert.That(ownerOrder.CheckoutAction, Is.Null);
                Assert.That(ownerOrder.Status, Is.EqualTo(PaymentOrderStatus.Created));
                Assert.That(ownerOrder.AmountVnd, Is.EqualTo(500_000));
            });
        }

        using (var listResponse = await payer1.GetAsync("/api/me/payment-orders?pageNumber=1&pageSize=20"))
        {
            var listRaw = await listResponse.Content.ReadAsStringAsync();
            Assert.That(listResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK), listRaw);
            var page = Deserialize<PagedResult<PaymentOrderSummaryDto>>(listRaw);
            Assert.Multiple(() =>
            {
                Assert.That(page.TotalCount, Is.EqualTo(1));
                Assert.That(page.PageNumber, Is.EqualTo(1));
                Assert.That(page.PageSize, Is.EqualTo(20));
                Assert.That(page.Items, Has.Count.EqualTo(1));
                Assert.That(page.Items[0].PaymentOrderId, Is.EqualTo(orderA.PaymentOrderId));
                Assert.That(page.Items.Select(item => item.PaymentOrderId), Does.Not.Contain(orderB.PaymentOrderId));
            });
        }

        foreach (var badPaging in new[]
                 {
                     "/api/me/payment-orders?pageNumber=0",
                     "/api/me/payment-orders?pageSize=51"
                 })
        {
            using var badResponse = await payer1.GetAsync(badPaging);
            await AssertProblemAsync(badResponse, HttpStatusCode.BadRequest, ProblemCodes.ValidationFailed);
        }

        using (var landlordList = await landlord.GetAsync("/api/me/payment-orders"))
        {
            await AssertProblemAsync(landlordList, HttpStatusCode.Forbidden, ProblemCodes.PaymentNotAllowed);
        }

        using (var landlordDetail = await landlord.GetAsync($"/api/me/payment-orders/{orderA.PaymentOrderId}"))
        {
            await AssertProblemAsync(landlordDetail, HttpStatusCode.Forbidden, ProblemCodes.PaymentNotAllowed);
        }

        using (var anonymousList = await _factory.Client.GetAsync("/api/me/payment-orders"))
        {
            await AssertProblemAsync(anonymousList, HttpStatusCode.Unauthorized, ProblemCodes.Unauthorized);
        }

        using (var anonymousDetail = await _factory.Client.GetAsync($"/api/me/payment-orders/{orderA.PaymentOrderId}"))
        {
            await AssertProblemAsync(anonymousDetail, HttpStatusCode.Unauthorized, ProblemCodes.Unauthorized);
        }
    }


    [Test]
    public async Task Attempts_IfMatchMatrixAndLimit()
    {
        SeedUser(_factory, "landlord-1", "Landlord", isVerified: true);
        SeedUser(_factory, "payer-1", "Student");
        SeedUser(_factory, "other-payer", "Student");
        SeedRoom(_factory, "room-1", "landlord-1", depositVnd: 500_000);

        using var payer = _factory.CreateAuthenticatedClient("payer-1", "Student");
        using var otherPayer = _factory.CreateAuthenticatedClient("other-payer", "Student");
        using var landlord = _factory.CreateAuthenticatedClient("landlord-1", "Landlord");

        using var createResponse = await SendCreateOrderAsync(payer, "attempts-key", "RoomDeposit", "room-1");
        Assert.That(createResponse.StatusCode, Is.EqualTo(HttpStatusCode.Created), await createResponse.Content.ReadAsStringAsync());
        var created = Deserialize<PaymentOrderDetailDto>(await createResponse.Content.ReadAsStringAsync());
        var orderId = created.PaymentOrderId;
        var token1 = ExtractRawToken(created);

        var attemptsUrl = $"/api/me/payment-orders/{orderId}/attempts";

        using (var missingResponse = await SendJsonWithHeadersAsync(payer, HttpMethod.Post, attemptsUrl, body: null))
        {
            await AssertProblemAsync(missingResponse, HttpStatusCode.PreconditionRequired, ProblemCodes.IfMatchRequired);
        }

        using (var weakResponse = await SendJsonWithHeadersAsync(payer, HttpMethod.Post, attemptsUrl, body: null, ("If-Match", "W/\"1\"")))
        {
            await AssertProblemAsync(weakResponse, HttpStatusCode.PreconditionFailed, ProblemCodes.EtagMismatch);
        }

        using (var malformedResponse = await SendJsonWithHeadersAsync(payer, HttpMethod.Post, attemptsUrl, body: null, ("If-Match", "abc")))
        {
            await AssertProblemAsync(malformedResponse, HttpStatusCode.PreconditionFailed, ProblemCodes.EtagMismatch);
        }

        using (var staleResponse = await SendJsonWithHeadersAsync(payer, HttpMethod.Post, attemptsUrl, body: null, ("If-Match", "\"9\"")))
        {
            await AssertProblemAsync(staleResponse, HttpStatusCode.PreconditionFailed, ProblemCodes.EtagMismatch);
        }

        using (var secondAttemptResponse = await SendJsonWithHeadersAsync(payer, HttpMethod.Post, attemptsUrl, body: null, ("If-Match", "\"1\"")))
        {
            var secondRaw = await secondAttemptResponse.Content.ReadAsStringAsync();
            Assert.That(secondAttemptResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK), secondRaw);
            AssertStrongEtag(secondAttemptResponse, "\"2\"");

            var secondAttemptOrder = Deserialize<PaymentOrderDetailDto>(secondRaw);
            var token2 = ExtractRawToken(secondAttemptOrder);
            Assert.Multiple(() =>
            {
                Assert.That(secondAttemptOrder.PaymentOrderId, Is.EqualTo(orderId));
                Assert.That(secondAttemptOrder.AttemptCount, Is.EqualTo(2));
                Assert.That(secondAttemptOrder.Status, Is.EqualTo(PaymentOrderStatus.Pending));
                Assert.That(secondAttemptOrder.CheckoutAction, Is.Not.Null);
                Assert.That(secondAttemptOrder.CheckoutAction!.LaunchType, Is.EqualTo("ServerLandingPage"));
                Assert.That(secondAttemptOrder.CheckoutAction.LaunchUrl, Does.StartWith($"{PublicBaseUrl}/api/payments/checkout/"));
                Assert.That(token2, Is.Not.EqualTo(token1));
            });

            var attemptRowsAfterSecond = Query(
                _factory,
                "SELECT * FROM PaymentAttempts WHERE PaymentOrderId = @id ORDER BY AttemptNumber ASC;",
                ("@id", orderId));
            Assert.Multiple(() =>
            {
                Assert.That(attemptRowsAfterSecond, Has.Count.EqualTo(2));
                Assert.That(attemptRowsAfterSecond[0]["Status"], Is.EqualTo("Initiated"));
                Assert.That(attemptRowsAfterSecond[0]["ProviderOrderRef"], Is.EqualTo($"RTR-{orderId[..12]}-A1"));
                Assert.That(attemptRowsAfterSecond[0]["LaunchTokenHash"], Is.EqualTo(Sha256Hex(token1)));
                Assert.That(attemptRowsAfterSecond[1]["Status"], Is.EqualTo("Initiated"));
                Assert.That(attemptRowsAfterSecond[1]["ProviderOrderRef"], Is.EqualTo($"RTR-{orderId[..12]}-A2"));
                Assert.That(ToLong(attemptRowsAfterSecond[1]["AttemptNumber"]), Is.EqualTo(2L));
                Assert.That(attemptRowsAfterSecond[1]["LaunchTokenHash"], Is.EqualTo(Sha256Hex(token2)));
            });

            var persistedValues = ReadTableTextValues(_factory, "PaymentOrders")
                .Concat(ReadTableTextValues(_factory, "PaymentAttempts"))
                .ToList();
            Assert.Multiple(() =>
            {
                Assert.That(persistedValues.Any(v => v.Contains(token1, StringComparison.Ordinal)), Is.False);
                Assert.That(persistedValues.Any(v => v.Contains(token2, StringComparison.Ordinal)), Is.False);
            });
        }

        string token3;
        using (var thirdAttemptResponse = await SendJsonWithHeadersAsync(payer, HttpMethod.Post, attemptsUrl, body: null, ("If-Match", "\"2\"")))
        {
            var thirdRaw = await thirdAttemptResponse.Content.ReadAsStringAsync();
            Assert.That(thirdAttemptResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK), thirdRaw);
            AssertStrongEtag(thirdAttemptResponse, "\"3\"");
            var thirdOrder = Deserialize<PaymentOrderDetailDto>(thirdRaw);
            token3 = ExtractRawToken(thirdOrder);
            Assert.Multiple(() =>
            {
                Assert.That(thirdOrder.AttemptCount, Is.EqualTo(3));
                Assert.That(thirdOrder.Status, Is.EqualTo(PaymentOrderStatus.Pending));
                Assert.That(thirdOrder.CheckoutAction, Is.Not.Null);
                Assert.That(token3, Is.Not.EqualTo(token1));
            });
        }

        using (var fourthAttemptResponse = await SendJsonWithHeadersAsync(payer, HttpMethod.Post, attemptsUrl, body: null, ("If-Match", "\"3\"")))
        {
            await AssertProblemAsync(fourthAttemptResponse, HttpStatusCode.Conflict, ProblemCodes.PaymentAttemptLimitReached);
        }

        var finalOrderRow = SingleRow(_factory, "SELECT * FROM PaymentOrders WHERE Id = @id;", ("@id", orderId));
        Assert.Multiple(() =>
        {
            Assert.That(finalOrderRow["Status"], Is.EqualTo("Pending"));
            Assert.That(ToLong(finalOrderRow["AttemptCount"]), Is.EqualTo(3L));
            Assert.That(ToLong(finalOrderRow["Version"]), Is.EqualTo(3L));
            Assert.That(ScalarLong(_factory, "SELECT COUNT(1) FROM PaymentAttempts WHERE PaymentOrderId = @id;", ("@id", orderId)), Is.EqualTo(3L));
        });

        using (var foreignResponse = await SendJsonWithHeadersAsync(otherPayer, HttpMethod.Post, attemptsUrl, body: null, ("If-Match", "\"3\"")))
        {
            await AssertProblemAsync(foreignResponse, HttpStatusCode.NotFound, ProblemCodes.NotFound);
        }

        using (var landlordResponse = await SendJsonWithHeadersAsync(landlord, HttpMethod.Post, attemptsUrl, body: null, ("If-Match", "\"3\"")))
        {
            await AssertProblemAsync(landlordResponse, HttpStatusCode.Forbidden, ProblemCodes.PaymentNotAllowed);
        }
    }


    [Test]
    public async Task Cancel_IfMatchAndProviderOutcomes()
    {
        SeedUser(_factory, "landlord-1", "Landlord", isVerified: true);
        for (var i = 1; i <= 4; i++)
        {
            SeedUser(_factory, $"payer-{i}", "Student");
            SeedRoom(_factory, $"room-{i}", "landlord-1", depositVnd: 500_000);
        }

        using var payer1 = _factory.CreateAuthenticatedClient("payer-1", "Student");
        using var payer2 = _factory.CreateAuthenticatedClient("payer-2", "Student");
        using var payer3 = _factory.CreateAuthenticatedClient("payer-3", "Student");
        using var payer4 = _factory.CreateAuthenticatedClient("payer-4", "Student");

        var order1 = await CreateOrderOkAsync(payer1, "cancel-key-1", "room-1");
        var order2 = await CreateOrderOkAsync(payer2, "cancel-key-2", "room-2");
        var order3 = await CreateOrderOkAsync(payer3, "cancel-key-3", "room-3");
        var order4 = await CreateOrderOkAsync(payer4, "cancel-key-4", "room-4");

        var cancelUrl1 = $"/api/me/payment-orders/{order1.PaymentOrderId}/cancel";

        using (var missingResponse = await SendJsonWithHeadersAsync(payer1, HttpMethod.Post, cancelUrl1, body: null))
        {
            await AssertProblemAsync(missingResponse, HttpStatusCode.PreconditionRequired, ProblemCodes.IfMatchRequired);
        }

        using (var weakResponse = await SendJsonWithHeadersAsync(payer1, HttpMethod.Post, cancelUrl1, body: null, ("If-Match", "W/\"1\"")))
        {
            await AssertProblemAsync(weakResponse, HttpStatusCode.PreconditionFailed, ProblemCodes.EtagMismatch);
        }

        using (var staleResponse = await SendJsonWithHeadersAsync(payer1, HttpMethod.Post, cancelUrl1, body: null, ("If-Match", "\"9\"")))
        {
            await AssertProblemAsync(staleResponse, HttpStatusCode.PreconditionFailed, ProblemCodes.EtagMismatch);
        }

        _fakeProvider.LookupHandler = providerOrderRef => PendingLookup(providerOrderRef);
        using (var cancelResponse = await SendJsonWithHeadersAsync(payer1, HttpMethod.Post, cancelUrl1, body: null, ("If-Match", "\"1\"")))
        {
            var cancelRaw = await cancelResponse.Content.ReadAsStringAsync();
            Assert.That(cancelResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK), cancelRaw);
            AssertStrongEtag(cancelResponse, "\"2\"");
            var cancelled = Deserialize<PaymentOrderDetailDto>(cancelRaw);
            Assert.Multiple(() =>
            {
                Assert.That(cancelled.Status, Is.EqualTo(PaymentOrderStatus.Cancelled));
                Assert.That(cancelled.CancelledAtUtc, Is.Not.Null);
                Assert.That(cancelled.CheckoutAction, Is.Null);
            });

            var orderRow = SingleRow(_factory, "SELECT * FROM PaymentOrders WHERE Id = @id;", ("@id", order1.PaymentOrderId));
            var attemptRow = SingleRow(_factory, "SELECT * FROM PaymentAttempts WHERE PaymentOrderId = @id;", ("@id", order1.PaymentOrderId));
            Assert.Multiple(() =>
            {
                Assert.That(orderRow["Status"], Is.EqualTo("Cancelled"));
                Assert.That(orderRow["CancelledAtUtc"], Is.Not.Null);
                Assert.That(ToLong(orderRow["Version"]), Is.EqualTo(2L));
                Assert.That(attemptRow["Status"], Is.EqualTo("Expired"));
            });
        }

        var attemptRef2 = $"RTR-{order2.PaymentOrderId[..12]}-A1";
        _fakeProvider.LookupHandler = providerOrderRef => providerOrderRef == attemptRef2
            ? new PaymentProviderOrderLookupResult(
                PaymentProviderLookupOutcome.Captured,
                providerOrderRef,
                ProviderOrderStatus: "CAPTURED",
                ProviderTransactionStatus: "APPROVED",
                ProviderInternalOrderId: "SP-1",
                ProviderTransactionRef: "TX-CAPTURED",
                ReportedAmountRaw: "500000",
                ReportedCurrency: "VND",
                NormalizedFailureCode: null)
            : PendingLookup(providerOrderRef);

        using (var capturedResponse = await SendJsonWithHeadersAsync(
                   payer2,
                   HttpMethod.Post,
                   $"/api/me/payment-orders/{order2.PaymentOrderId}/cancel",
                   body: null,
                   ("If-Match", "\"1\"")))
        {
            await AssertProblemAsync(capturedResponse, HttpStatusCode.Conflict, ProblemCodes.PaymentInvalidState);
        }

        AssertOrderUnchangedActive(_factory, order2.PaymentOrderId);

        _fakeProvider.LookupHandler = _ => throw new PaymentProviderUnavailableException("Provider outage.");
        using (var unavailableResponse = await SendJsonWithHeadersAsync(
                   payer3,
                   HttpMethod.Post,
                   $"/api/me/payment-orders/{order3.PaymentOrderId}/cancel",
                   body: null,
                   ("If-Match", "\"1\"")))
        {
            await AssertProblemAsync(unavailableResponse, HttpStatusCode.ServiceUnavailable, ProblemCodes.PaymentProviderUnavailable);
        }

        AssertOrderUnchangedActive(_factory, order3.PaymentOrderId);

        _fakeProvider.LookupHandler = providerOrderRef => PendingLookup(providerOrderRef);
        using (var attempt2Response = await SendJsonWithHeadersAsync(
                   payer4,
                   HttpMethod.Post,
                   $"/api/me/payment-orders/{order4.PaymentOrderId}/attempts",
                   body: null,
                   ("If-Match", "\"1\"")))
        {
            Assert.That(attempt2Response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await attempt2Response.Content.ReadAsStringAsync());
        }

        _fakeProvider.ResetLookupCalls();
        using (var multiCancelResponse = await SendJsonWithHeadersAsync(
                   payer4,
                   HttpMethod.Post,
                   $"/api/me/payment-orders/{order4.PaymentOrderId}/cancel",
                   body: null,
                   ("If-Match", "\"2\"")))
        {
            var multiCancelRaw = await multiCancelResponse.Content.ReadAsStringAsync();
            Assert.That(multiCancelResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK), multiCancelRaw);
            AssertStrongEtag(multiCancelResponse, "\"3\"");
            var cancelled = Deserialize<PaymentOrderDetailDto>(multiCancelRaw);
            Assert.Multiple(() =>
            {
                Assert.That(cancelled.Status, Is.EqualTo(PaymentOrderStatus.Cancelled));
                Assert.That(cancelled.CheckoutAction, Is.Null);
            });
        }

        var expectedRefs = new[]
        {
            $"RTR-{order4.PaymentOrderId[..12]}-A1",
            $"RTR-{order4.PaymentOrderId[..12]}-A2"
        };
        var attemptRows4 = Query(
            _factory,
            "SELECT * FROM PaymentAttempts WHERE PaymentOrderId = @id ORDER BY AttemptNumber ASC;",
            ("@id", order4.PaymentOrderId));
        Assert.Multiple(() =>
        {
            Assert.That(_fakeProvider.LookupCalls, Is.EquivalentTo(expectedRefs));
            Assert.That(attemptRows4, Has.Count.EqualTo(2));
            Assert.That(attemptRows4.All(row => (string?)row["Status"] == "Expired"), Is.True);
        });
    }


    [Test]
    public async Task Launcher_FirstGetMarksLaunchedReloadIsIdempotent_InvalidAndExpiredReturn404WithHeaders()
    {
        SeedUser(_factory, "landlord-1", "Landlord", isVerified: true);
        SeedUser(_factory, "payer-1", "Student");
        SeedRoom(_factory, "room-1", "landlord-1", depositVnd: 500_000);

        using var payer = _factory.CreateAuthenticatedClient("payer-1", "Student");
        var order = await CreateOrderOkAsync(payer, "launcher-key", "room-1");
        var rawToken = ExtractRawToken(order);
        var attemptRef = $"RTR-{order.PaymentOrderId[..12]}-A1";

        using (var firstLauncherResponse = await _factory.Client.GetAsync($"/api/payments/checkout/{rawToken}"))
        {
            var html = await firstLauncherResponse.Content.ReadAsStringAsync();
            Assert.That(firstLauncherResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK), html);
            Assert.Multiple(() =>
            {
                Assert.That(firstLauncherResponse.Content.Headers.ContentType?.MediaType, Is.EqualTo("text/html"));
                Assert.That(HeaderContains(firstLauncherResponse, "Cache-Control", "no-store"), Is.True);
                Assert.That(HeaderContains(firstLauncherResponse, "Referrer-Policy", "no-referrer"), Is.True);
                Assert.That(HeaderContains(firstLauncherResponse, "Content-Security-Policy", "form-action " + CheckoutOrigin), Is.True);
                Assert.That(HeaderContains(firstLauncherResponse, "Content-Security-Policy", "default-src 'none'"), Is.True);
                Assert.That(html, Does.Contain($"action=\"{CheckoutInitUrl}\""));
                Assert.That(html, Does.Contain("name=\"order_invoice_number\""));
                Assert.That(html, Does.Contain($"value=\"{attemptRef}\""));
                Assert.That(html, Does.Contain("name=\"amount_vnd\""));
                Assert.That(html, Does.Contain("value=\"500000\""));
                Assert.That(html, Does.Contain("name=\"return_url\""));
                Assert.That(html, Does.Contain($"value=\"{PublicBaseUrl}/api/payments/return?orderId={order.PaymentOrderId}\""));
            });

            var orderRow = SingleRow(_factory, "SELECT * FROM PaymentOrders WHERE Id = @id;", ("@id", order.PaymentOrderId));
            var attemptRow = SingleRow(_factory, "SELECT * FROM PaymentAttempts WHERE PaymentOrderId = @id;", ("@id", order.PaymentOrderId));
            Assert.Multiple(() =>
            {
                Assert.That(orderRow["Status"], Is.EqualTo("Pending"));
                Assert.That(ToLong(orderRow["Version"]), Is.EqualTo(2L));
                Assert.That(attemptRow["Status"], Is.EqualTo("Launched"));
                Assert.That(attemptRow["LaunchedAtUtc"], Is.Not.Null);
            });
        }

        using (var reloadResponse = await _factory.Client.GetAsync($"/api/payments/checkout/{rawToken}"))
        {
            Assert.That(reloadResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK), await reloadResponse.Content.ReadAsStringAsync());
            var orderRow = SingleRow(_factory, "SELECT * FROM PaymentOrders WHERE Id = @id;", ("@id", order.PaymentOrderId));
            var attemptRow = SingleRow(_factory, "SELECT * FROM PaymentAttempts WHERE PaymentOrderId = @id;", ("@id", order.PaymentOrderId));
            Assert.Multiple(() =>
            {
                Assert.That(orderRow["Status"], Is.EqualTo("Pending"));
                Assert.That(ToLong(orderRow["Version"]), Is.EqualTo(2L));
                Assert.That(attemptRow["Status"], Is.EqualTo("Launched"));
            });
        }

        using (var shortTokenResponse = await _factory.Client.GetAsync("/api/payments/checkout/short"))
        {
            await AssertLauncherInvalidAsync(shortTokenResponse);
        }

        var unknownToken = new string('A', 43);
        using (var unknownTokenResponse = await _factory.Client.GetAsync($"/api/payments/checkout/{unknownToken}"))
        {
            await AssertLauncherInvalidAsync(unknownTokenResponse);
        }

        var tokenHash = Sha256Hex(rawToken);
        ExecuteNonQuery(
            _factory,
            "UPDATE PaymentAttempts SET LaunchTokenExpiresAtUtc = @past WHERE LaunchTokenHash = @hash;",
            ("@past", _clock.UtcNow.AddMinutes(-1).ToString("O", CultureInfo.InvariantCulture)),
            ("@hash", tokenHash));
        using (var expiredResponse = await _factory.Client.GetAsync($"/api/payments/checkout/{rawToken}"))
        {
            await AssertLauncherInvalidAsync(expiredResponse);
        }

        var orderRowAfterExpiry = SingleRow(_factory, "SELECT * FROM PaymentOrders WHERE Id = @id;", ("@id", order.PaymentOrderId));
        var attemptRowAfterExpiry = SingleRow(_factory, "SELECT * FROM PaymentAttempts WHERE PaymentOrderId = @id;", ("@id", order.PaymentOrderId));
        Assert.Multiple(() =>
        {
            Assert.That(orderRowAfterExpiry["Status"], Is.EqualTo("Pending"));
            Assert.That(ToLong(orderRowAfterExpiry["Version"]), Is.EqualTo(2L));
            Assert.That(attemptRowAfterExpiry["Status"], Is.EqualTo("Launched"));
            Assert.That(attemptRowAfterExpiry["LaunchedAtUtc"], Is.Not.Null);
        });

        var snapshotBeforeReturn = SnapshotTables(
            _factory,
            "PaymentOrders",
            "PaymentAttempts",
            "PaymentWebhookEvents",
            "Notifications",
            "Rooms");

        using (var returnResponse = await _factory.Client.GetAsync("/api/payments/return?orderId=abc%3Cscript%3E"))
        {
            var returnHtml = await returnResponse.Content.ReadAsStringAsync();
            Assert.That(returnResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK), returnHtml);
            Assert.Multiple(() =>
            {
                Assert.That(returnResponse.Content.Headers.ContentType?.MediaType, Is.EqualTo("text/html"));
                Assert.That(returnHtml, Does.Contain("roomtorentradar://payments/return?orderId=abc%3Cscript%3E"));
                Assert.That(returnHtml, Does.Not.Contain("<script>"));
            });
        }

        using (var bareReturnResponse = await _factory.Client.GetAsync("/api/payments/return"))
        {
            var bareReturnHtml = await bareReturnResponse.Content.ReadAsStringAsync();
            Assert.That(bareReturnResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK), bareReturnHtml);
            Assert.Multiple(() =>
            {
                Assert.That(bareReturnResponse.Content.Headers.ContentType?.MediaType, Is.EqualTo("text/html"));
                Assert.That(bareReturnHtml, Does.Contain("roomtorentradar://payments/return"));
                Assert.That(bareReturnHtml, Does.Not.Contain("orderId="));
            });
        }

        var snapshotAfterReturn = SnapshotTables(
            _factory,
            "PaymentOrders",
            "PaymentAttempts",
            "PaymentWebhookEvents",
            "Notifications",
            "Rooms");
        Assert.That(snapshotAfterReturn, Is.EqualTo(snapshotBeforeReturn), "Return page must never mutate payment state.");
    }


    [Test]
    public async Task Webhook_RejectedAuthBeforeParse_EmptyMalformedSnakeCase_Returns401Unauthorized()
    {
        SeedUser(_factory, "landlord-1", "Landlord", isVerified: true);
        SeedUser(_factory, "payer-1", "Student");
        SeedRoom(_factory, "room-1", "landlord-1", depositVnd: 500_000);

        using var payer = _factory.CreateAuthenticatedClient("payer-1", "Student");
        var order = await CreateOrderOkAsync(payer, "rejected-webhook-key", "room-1");
        var attemptRef = $"RTR-{order.PaymentOrderId[..12]}-A1";

        var snapshotBefore = SnapshotTables(_factory, "PaymentOrders", "PaymentAttempts", "Rooms", "Notifications");

        var validSnakeBody = BuildIpnJson(
            "ORDER_PAID",
            attemptRef,
            "500000",
            "VND",
            "CAPTURED",
            "TX-REJECTED-AUTH",
            "APPROVED",
            "500000",
            "VND");

        var cases = new (byte[] RawBytes, string? SecretKey)[]
        {
            (Array.Empty<byte>(), null),
            (Encoding.UTF8.GetBytes("{not json"), "wrong-secret"),
            (Encoding.UTF8.GetBytes(validSnakeBody), "wrong-secret")
        };

        foreach (var (rawBytes, secretKey) in cases)
        {
            using var response = await PostWebhookAsync(_factory, rawBytes, secretKey);
            await AssertProblemAsync(response, HttpStatusCode.Unauthorized, ProblemCodes.Unauthorized);
        }

        var webhookRows = Query(_factory, "SELECT * FROM PaymentWebhookEvents;");
        Assert.That(webhookRows, Has.Count.EqualTo(cases.Length));

        foreach (var (rawBytes, _) in cases)
        {
            var expectedSha = Sha256Hex(rawBytes);
            var row = webhookRows.Single(candidate => Equals(candidate["PayloadSha256"], expectedSha));
            Assert.Multiple(() =>
            {
                Assert.That(row["Provider"], Is.EqualTo("SepayGateway"));
                Assert.That(row["AuthenticationResult"], Is.EqualTo("Rejected"));
                Assert.That(row["ProcessingStatus"], Is.EqualTo("RejectedAuth"));
                Assert.That(row["ProviderEventKey"], Is.Null);
                Assert.That(row["PaymentOrderId"], Is.Null);
                Assert.That(row["PaymentAttemptId"], Is.Null);
                Assert.That(row["ProviderNotificationType"], Is.Null);
                Assert.That(row["ProviderOrderInvoiceNumber"], Is.Null);
                Assert.That(row["ProviderTransactionRef"], Is.Null);
                Assert.That(row["ReportedAmountRaw"], Is.Null);
                Assert.That(row["ReportedCurrency"], Is.Null);
                Assert.That(row["NoteCode"], Is.Null);
            });
        }

        var webhookValues = ReadTableTextValues(_factory, "PaymentWebhookEvents");
        Assert.Multiple(() =>
        {
            Assert.That(webhookValues.Any(value => value.Contains("not json", StringComparison.Ordinal)), Is.False);
            Assert.That(webhookValues.Any(value => value.Contains("order_invoice_number", StringComparison.Ordinal)), Is.False);
            Assert.That(
                SnapshotTables(_factory, "PaymentOrders", "PaymentAttempts", "Rooms", "Notifications"),
                Is.EqualTo(snapshotBefore));
        });
    }


    [Test]
    public async Task Webhook_AuthenticatedSuccess_Duplicate_Unmatched_AndPiiDiscard()
    {
        SeedUser(_factory, "landlord-1", "Landlord", isVerified: true);
        SeedUser(_factory, "payer-1", "Student");
        SeedRoom(_factory, "room-1", "landlord-1", depositVnd: 500_000);
        SeedDevice(_factory, Guid.NewGuid().ToString("D"), "payer-1", "push-payer-1");
        SeedDevice(_factory, Guid.NewGuid().ToString("D"), "landlord-1", "push-landlord-1");

        using var payer = _factory.CreateAuthenticatedClient("payer-1", "Student");
        var order = await CreateOrderOkAsync(payer, "webhook-success-key", "room-1");
        var orderId = order.PaymentOrderId;
        var attemptRef = $"RTR-{orderId[..12]}-A1";

        var rawJson = BuildIpnJson(
            "ORDER_PAID",
            attemptRef,
            "500000",
            "VND",
            "CAPTURED",
            "TX-1",
            "APPROVED",
            "500000",
            "VND",
            cardNumber: CardNumberPii,
            cardHolderName: CardHolderPii);
        var rawBytes = Encoding.UTF8.GetBytes(rawJson);
        var expectedSha = Sha256Hex(rawBytes);
        var expectedEventKey = $"ORDER_PAID:{attemptRef}:TX-1";

        using (var successResponse = await PostWebhookAsync(_factory, rawBytes, IpnSecret))
        {
            var successRaw = await successResponse.Content.ReadAsStringAsync();
            Assert.That(successResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK), successRaw);
            Assert.Multiple(() =>
            {
                Assert.That(successRaw, Does.Not.Contain(IpnSecret));
                Assert.That(successRaw, Does.Not.Contain(CardNumberPii));
                Assert.That(successRaw, Does.Not.Contain(CardHolderPii));
            });

            var ack = Deserialize<SepayIpnAckDto>(successRaw);
            Assert.Multiple(() =>
            {
                Assert.That(ack.Received, Is.True);
                Assert.That(ack.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.Applied));
                Assert.That(ack.PaymentOrderId, Is.EqualTo(orderId));
            });
        }

        var orderRow = SingleRow(_factory, "SELECT * FROM PaymentOrders WHERE Id = @id;", ("@id", orderId));
        var attemptRow = SingleRow(_factory, "SELECT * FROM PaymentAttempts WHERE PaymentOrderId = @id;", ("@id", orderId));
        var roomRow = SingleRow(_factory, "SELECT * FROM Rooms WHERE Id = 'room-1';");
        var attemptId = (string)attemptRow["Id"]!;
        var notificationRows = Query(_factory, "SELECT * FROM Notifications ORDER BY UserId ASC;");
        var webhookRow = SingleRow(_factory, "SELECT * FROM PaymentWebhookEvents WHERE PaymentOrderId = @id;", ("@id", orderId));

        Assert.Multiple(() =>
        {
            Assert.That(orderRow["Status"], Is.EqualTo("Succeeded"));
            Assert.That(ToLong(orderRow["Version"]), Is.EqualTo(2L));
            Assert.That(orderRow["SucceededAtUtc"], Is.Not.Null);
            Assert.That(ParseUtc((string)orderRow["SucceededAtUtc"]!), Is.EqualTo(_clock.UtcNow));

            Assert.That(attemptRow["Status"], Is.EqualTo("Succeeded"));
            Assert.That(attemptRow["ProviderTransactionRef"], Is.EqualTo("TX-1"));
            Assert.That(attemptRow["CompletedAtUtc"], Is.Not.Null);

            Assert.That(roomRow["Status"], Is.EqualTo("Rented"));
            Assert.That(ToLong(roomRow["Version"]), Is.EqualTo(2L));

            Assert.That(notificationRows, Has.Count.EqualTo(2));
            var payerNotification = notificationRows.Single(r => Equals(r["UserId"], "payer-1"));
            var landlordNotification = notificationRows.Single(r => Equals(r["UserId"], "landlord-1"));
            Assert.That(payerNotification["Type"], Is.EqualTo("DepositPaymentSucceeded"));
            Assert.That(payerNotification["TargetType"], Is.EqualTo("PaymentOrder"));
            Assert.That(payerNotification["TargetId"], Is.EqualTo(orderId));
            Assert.That(landlordNotification["Type"], Is.EqualTo("RoomDepositReceived"));
            Assert.That(landlordNotification["TargetType"], Is.EqualTo("PaymentOrder"));
            Assert.That(landlordNotification["TargetId"], Is.EqualTo(orderId));

            Assert.That(webhookRow["AuthenticationResult"], Is.EqualTo("Accepted"));
            Assert.That(webhookRow["ProcessingStatus"], Is.EqualTo("Applied"));
            Assert.That(webhookRow["PayloadSha256"], Is.EqualTo(expectedSha));
            Assert.That(webhookRow["ProviderEventKey"], Is.EqualTo(expectedEventKey));
            Assert.That(webhookRow["PaymentOrderId"], Is.EqualTo(orderId));
            Assert.That(webhookRow["PaymentAttemptId"], Is.EqualTo(attemptId));
            Assert.That(webhookRow["ProviderNotificationType"], Is.EqualTo("ORDER_PAID"));
            Assert.That(webhookRow["ProviderOrderInvoiceNumber"], Is.EqualTo(attemptRef));
            Assert.That(webhookRow["ProviderTransactionRef"], Is.EqualTo("TX-1"));
            Assert.That(webhookRow["ProviderOrderStatus"], Is.EqualTo("CAPTURED"));
            Assert.That(webhookRow["ProviderTransactionStatus"], Is.EqualTo("APPROVED"));
            Assert.That(webhookRow["ReportedAmountRaw"], Is.EqualTo("500000"));
            Assert.That(webhookRow["ReportedCurrency"], Is.EqualTo("VND"));
            Assert.That(webhookRow["NoteCode"], Is.Null);
        });

        var pushes = _pushCapture.Drain();
        Assert.Multiple(() =>
        {
            Assert.That(pushes, Has.Count.EqualTo(2));
            Assert.That(pushes.Select(p => p.Message.Type), Is.EquivalentTo(new[]
            {
                NotificationType.DepositPaymentSucceeded,
                NotificationType.RoomDepositReceived
            }));
            Assert.That(pushes.All(p => p.Message.TargetType == NotificationTargetType.PaymentOrder && p.Message.TargetId == orderId), Is.True);
            Assert.That(pushes.Single(p => p.Message.Type == NotificationType.DepositPaymentSucceeded).Tokens, Is.EqualTo(new[] { "push-payer-1" }));
            Assert.That(pushes.Single(p => p.Message.Type == NotificationType.RoomDepositReceived).Tokens, Is.EqualTo(new[] { "push-landlord-1" }));
        });

        var storedValues = ReadTableTextValues(_factory, "PaymentWebhookEvents")
            .Concat(ReadTableTextValues(_factory, "Notifications"))
            .Concat(ReadTableTextValues(_factory, "PaymentOrders"))
            .ToList();
        foreach (var forbidden in new[]
                 {
                     rawJson,
                     "card_number",
                     "card_holder_name",
                     CardNumberPii,
                     CardHolderPii
                 })
        {
            Assert.That(
                storedValues.Any(value => value.Contains(forbidden, StringComparison.Ordinal)),
                Is.False,
                $"Forbidden value '{forbidden}' must not be stored.");
        }

        using (var duplicateResponse = await PostWebhookAsync(_factory, rawBytes, IpnSecret))
        {
            var duplicateRaw = await duplicateResponse.Content.ReadAsStringAsync();
            Assert.That(duplicateResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK), duplicateRaw);
            var duplicateAck = Deserialize<SepayIpnAckDto>(duplicateRaw);
            Assert.Multiple(() =>
            {
                Assert.That(duplicateAck.Received, Is.True);
                Assert.That(duplicateAck.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.DuplicateIgnored));
                Assert.That(duplicateAck.PaymentOrderId, Is.EqualTo(orderId));
            });
        }

        Assert.Multiple(() =>
        {
            Assert.That(ScalarLong(_factory, "SELECT COUNT(1) FROM PaymentWebhookEvents;"), Is.EqualTo(1L));
            Assert.That(ScalarLong(_factory, "SELECT COUNT(1) FROM Notifications;"), Is.EqualTo(2L));
            Assert.That(ToLong(SingleRow(_factory, "SELECT * FROM PaymentOrders WHERE Id = @id;", ("@id", orderId))["Version"]), Is.EqualTo(2L));
            Assert.That(ToLong(SingleRow(_factory, "SELECT * FROM Rooms WHERE Id = 'room-1';")["Version"]), Is.EqualTo(2L));
            Assert.That(_pushCapture.Drain(), Is.Empty);
        });

        var unmatchedJson = BuildIpnJson(
            "ORDER_PAID",
            "RTR-UNKNOWN00000-A1",
            "500000",
            "VND",
            "CAPTURED",
            "TX-UNKNOWN",
            "APPROVED",
            "500000",
            "VND");
        var unmatchedBytes = Encoding.UTF8.GetBytes(unmatchedJson);
        var unmatchedSha = Sha256Hex(unmatchedBytes);

        using (var unmatchedResponse = await PostWebhookAsync(_factory, unmatchedBytes, IpnSecret))
        {
            var unmatchedRaw = await unmatchedResponse.Content.ReadAsStringAsync();
            Assert.That(unmatchedResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK), unmatchedRaw);
            var ack = Deserialize<SepayIpnAckDto>(unmatchedRaw);
            Assert.Multiple(() =>
            {
                Assert.That(ack.Received, Is.True);
                Assert.That(ack.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.UnmatchedOrder));
                Assert.That(ack.PaymentOrderId, Is.Null);
            });
        }

        var unmatchedRow = SingleRow(
            _factory,
            "SELECT * FROM PaymentWebhookEvents WHERE PayloadSha256 = @sha;",
            ("@sha", unmatchedSha));
        var orderRowAfterUnmatched = SingleRow(_factory, "SELECT * FROM PaymentOrders WHERE Id = @id;", ("@id", orderId));
        var roomRowAfterUnmatched = SingleRow(_factory, "SELECT * FROM Rooms WHERE Id = 'room-1';");
        Assert.Multiple(() =>
        {
            Assert.That(unmatchedRow["AuthenticationResult"], Is.EqualTo("Accepted"));
            Assert.That(unmatchedRow["ProcessingStatus"], Is.EqualTo("UnmatchedOrder"));
            Assert.That(unmatchedRow["PaymentOrderId"], Is.Null);
            Assert.That(unmatchedRow["PaymentAttemptId"], Is.Null);
            Assert.That(unmatchedRow["NoteCode"], Is.EqualTo("UnmatchedReference"));
            Assert.That(unmatchedRow["ProviderEventKey"], Is.EqualTo("ORDER_PAID:RTR-UNKNOWN00000-A1:TX-UNKNOWN"));
            Assert.That(ScalarLong(_factory, "SELECT COUNT(1) FROM PaymentWebhookEvents;"), Is.EqualTo(2L));
            Assert.That(ScalarLong(_factory, "SELECT COUNT(1) FROM Notifications;"), Is.EqualTo(2L));
            Assert.That(orderRowAfterUnmatched["Status"], Is.EqualTo("Succeeded"));
            Assert.That(ToLong(orderRowAfterUnmatched["Version"]), Is.EqualTo(2L));
            Assert.That(roomRowAfterUnmatched["Status"], Is.EqualTo("Rented"));
            Assert.That(ToLong(roomRowAfterUnmatched["Version"]), Is.EqualTo(2L));
        });
    }


    [Test]
    public async Task Webhook_RealParser_ChangedEvidenceSameIds_StoresContradictionAndReplayRemainsIdempotent()
    {
        using var realFactory = CreateRealSepayFactory(_clock, _pushCapture);
        SeedUser(realFactory, "landlord-1", "Landlord", isVerified: true);
        SeedUser(realFactory, "payer-1", "Student");
        SeedUser(realFactory, "admin-1", "Admin");
        SeedRoom(realFactory, "room-1", "landlord-1", depositVnd: 500_000);

        using var payer = realFactory.CreateAuthenticatedClient("payer-1", "Student");
        var order = await CreateOrderOkAsync(payer, "real-parser-contradiction", "room-1");
        var orderId = order.PaymentOrderId;
        var attemptRef = $"RTR-{orderId[..12]}-A1";

        var firstJson = BuildIpnJson(
            "ORDER_PAID",
            attemptRef,
            "499999",
            "VND",
            "CAPTURED",
            "TX-REAL-CONTRA",
            "APPROVED",
            "499999",
            "VND");
        using (var firstResponse = await PostWebhookAsync(realFactory, Encoding.UTF8.GetBytes(firstJson), IpnSecret))
        {
            var firstRaw = await firstResponse.Content.ReadAsStringAsync();
            Assert.That(firstResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK), firstRaw);
            var firstAck = Deserialize<SepayIpnAckDto>(firstRaw);
            Assert.Multiple(() =>
            {
                Assert.That(firstAck.Received, Is.True);
                Assert.That(firstAck.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.NeedsReview));
                Assert.That(firstAck.PaymentOrderId, Is.EqualTo(orderId));
            });
        }

        var orderFlagged = SingleRow(
            realFactory,
            "SELECT * FROM PaymentOrders WHERE Id = @id;",
            ("@id", orderId));
        var firstEvents = Query(
            realFactory,
            "SELECT * FROM PaymentWebhookEvents WHERE PaymentOrderId = @id ORDER BY ReceivedAtUtc ASC, Id ASC;",
            ("@id", orderId));
        Assert.Multiple(() =>
        {
            Assert.That(orderFlagged["Status"], Is.EqualTo("RequiresReview"));
            Assert.That(orderFlagged["ReviewReasonCode"], Is.EqualTo("AmountMismatch"));
            Assert.That(ToLong(orderFlagged["Version"]), Is.EqualTo(2L));
            Assert.That(firstEvents, Has.Count.EqualTo(1));
            Assert.That(firstEvents[0]["ProcessingStatus"], Is.EqualTo("NeedsReview"));
            Assert.That(firstEvents[0]["NoteCode"], Is.EqualTo("AmountMismatch"));
            Assert.That(firstEvents[0]["ReportedAmountRaw"], Is.EqualTo("499999"));
            Assert.That(firstEvents[0]["ProviderEventKey"], Does.Match("^[0-9a-f]{64}$"));
        });

        var secondJson = BuildIpnJson(
            "ORDER_PAID",
            attemptRef,
            "499998",
            "VND",
            "CAPTURED",
            "TX-REAL-CONTRA",
            "APPROVED",
            "499998",
            "VND");
        using (var secondResponse = await PostWebhookAsync(realFactory, Encoding.UTF8.GetBytes(secondJson), IpnSecret))
        {
            var secondRaw = await secondResponse.Content.ReadAsStringAsync();
            Assert.That(secondResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK), secondRaw);
            var secondAck = Deserialize<SepayIpnAckDto>(secondRaw);
            Assert.Multiple(() =>
            {
                Assert.That(secondAck.Received, Is.True);
                Assert.That(secondAck.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.NeedsReview));
                Assert.That(secondAck.PaymentOrderId, Is.EqualTo(orderId));
            });
        }

        var eventsAfterContradiction = Query(
            realFactory,
            "SELECT * FROM PaymentWebhookEvents WHERE PaymentOrderId = @id;",
            ("@id", orderId));
        var initialEvent = eventsAfterContradiction.Single(row => Equals(row["ReportedAmountRaw"], "499999"));
        var contradictionEvent = eventsAfterContradiction.Single(row => Equals(row["ReportedAmountRaw"], "499998"));
        Assert.Multiple(() =>
        {
            Assert.That(eventsAfterContradiction, Has.Count.EqualTo(2));
            Assert.That(
                initialEvent["ProviderEventKey"],
                Is.Not.EqualTo(contradictionEvent["ProviderEventKey"]));
            Assert.That(contradictionEvent["ProcessingStatus"], Is.EqualTo("NeedsReview"));
        });

        using (var replayResponse = await PostWebhookAsync(realFactory, Encoding.UTF8.GetBytes(firstJson), IpnSecret))
        {
            var replayRaw = await replayResponse.Content.ReadAsStringAsync();
            Assert.That(replayResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK), replayRaw);
            var replayAck = Deserialize<SepayIpnAckDto>(replayRaw);
            Assert.Multiple(() =>
            {
                Assert.That(replayAck.Received, Is.True);
                Assert.That(replayAck.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.DuplicateIgnored));
                Assert.That(replayAck.PaymentOrderId, Is.EqualTo(orderId));
            });
        }

        Assert.Multiple(() =>
        {
            Assert.That(
                ScalarLong(realFactory, "SELECT COUNT(1) FROM PaymentWebhookEvents WHERE PaymentOrderId = @id;", ("@id", orderId)),
                Is.EqualTo(2L));
            Assert.That(
                ToLong(SingleRow(realFactory, "SELECT * FROM PaymentOrders WHERE Id = @id;", ("@id", orderId))["Version"]),
                Is.EqualTo(2L));
        });
    }

    [Test]
    public async Task Webhook_RealParser_ContradictoryAmountAfterSucceeded_IsStoredInsteadOfDuplicateIgnored()
    {
        using var realFactory = CreateRealSepayFactory(_clock, _pushCapture);
        SeedUser(realFactory, "landlord-1", "Landlord", isVerified: true);
        SeedUser(realFactory, "payer-1", "Student");
        SeedUser(realFactory, "admin-1", "Admin");
        SeedRoom(realFactory, "room-1", "landlord-1", depositVnd: 500_000);

        using var payer = realFactory.CreateAuthenticatedClient("payer-1", "Student");
        var order = await CreateOrderOkAsync(payer, "real-parser-succeeded-conflict", "room-1");
        var orderId = order.PaymentOrderId;
        var attemptRef = $"RTR-{orderId[..12]}-A1";

        var validJson = BuildIpnJson(
            "ORDER_PAID",
            attemptRef,
            "500000",
            "VND",
            "CAPTURED",
            "TX-REAL-SUCCEEDED",
            "APPROVED",
            "500000",
            "VND");
        using (var successResponse = await PostWebhookAsync(realFactory, Encoding.UTF8.GetBytes(validJson), IpnSecret))
        {
            var successRaw = await successResponse.Content.ReadAsStringAsync();
            Assert.That(successResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK), successRaw);
            var successAck = Deserialize<SepayIpnAckDto>(successRaw);
            Assert.Multiple(() =>
            {
                Assert.That(successAck.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.Applied));
                Assert.That(successAck.PaymentOrderId, Is.EqualTo(orderId));
            });
        }

        var changedAmountJson = BuildIpnJson(
            "ORDER_PAID",
            attemptRef,
            "500001",
            "VND",
            "CAPTURED",
            "TX-REAL-SUCCEEDED",
            "APPROVED",
            "500001",
            "VND");
        using (var conflictResponse = await PostWebhookAsync(
                   realFactory,
                   Encoding.UTF8.GetBytes(changedAmountJson),
                   IpnSecret))
        {
            var conflictRaw = await conflictResponse.Content.ReadAsStringAsync();
            Assert.That(conflictResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK), conflictRaw);
            var conflictAck = Deserialize<SepayIpnAckDto>(conflictRaw);
            Assert.Multiple(() =>
            {
                Assert.That(conflictAck.Received, Is.True);
                Assert.That(conflictAck.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.NeedsReview));
                Assert.That(conflictAck.PaymentOrderId, Is.EqualTo(orderId));
            });
        }

        var eventsAfterConflict = Query(
            realFactory,
            "SELECT * FROM PaymentWebhookEvents WHERE PaymentOrderId = @id;",
            ("@id", orderId));
        var appliedEvent = eventsAfterConflict.Single(row => Equals(row["ReportedAmountRaw"], "500000"));
        var conflictEvent = eventsAfterConflict.Single(row => Equals(row["ReportedAmountRaw"], "500001"));
        Assert.Multiple(() =>
        {
            Assert.That(eventsAfterConflict, Has.Count.EqualTo(2));
            Assert.That(
                appliedEvent["ProviderEventKey"],
                Is.Not.EqualTo(conflictEvent["ProviderEventKey"]));
            Assert.That(conflictEvent["ProcessingStatus"], Is.EqualTo("NeedsReview"));
            Assert.That(conflictEvent["NoteCode"], Is.EqualTo("ContradictoryEvidence"));
            Assert.That(
                ScalarLong(realFactory, "SELECT COUNT(1) FROM Notifications WHERE UserId = 'admin-1';"),
                Is.EqualTo(1L));
        });

        using (var replayResponse = await PostWebhookAsync(
                   realFactory,
                   Encoding.UTF8.GetBytes(changedAmountJson),
                   IpnSecret))
        {
            var replayRaw = await replayResponse.Content.ReadAsStringAsync();
            var replayAck = Deserialize<SepayIpnAckDto>(replayRaw);
            Assert.That(replayAck.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.DuplicateIgnored));
        }

        Assert.Multiple(() =>
        {
            Assert.That(
                ScalarLong(realFactory, "SELECT COUNT(1) FROM PaymentWebhookEvents WHERE PaymentOrderId = @id;", ("@id", orderId)),
                Is.EqualTo(2L));
            Assert.That(
                SingleRow(realFactory, "SELECT * FROM PaymentOrders WHERE Id = @id;", ("@id", orderId))["Status"],
                Is.EqualTo("Succeeded"));
            Assert.That(
                SingleRow(realFactory, "SELECT * FROM Rooms WHERE Id = 'room-1';")["Status"],
                Is.EqualTo("Rented"));
        });
    }

    [Test]
    [CancelAfter(30000)]
    public async Task Webhook_TwoConcurrentIpnSameOrder_AppliesVerifiedSuccessExactlyOnce()
    {
        SeedUser(_factory, "landlord-1", "Landlord", isVerified: true);
        SeedUser(_factory, "payer-1", "Student");
        SeedRoom(_factory, "room-1", "landlord-1", depositVnd: 500_000);
        SeedDevice(_factory, Guid.NewGuid().ToString("D"), "payer-1", "push-payer-1");
        SeedDevice(_factory, Guid.NewGuid().ToString("D"), "landlord-1", "push-landlord-1");

        using var payer = _factory.CreateAuthenticatedClient("payer-1", "Student");
        var order = await CreateOrderOkAsync(payer, "webhook-race-key", "room-1");
        var orderId = order.PaymentOrderId;
        var attemptRef = $"RTR-{orderId[..12]}-A1";
        var rawJson = BuildIpnJson(
            "ORDER_PAID",
            attemptRef,
            "500000",
            "VND",
            "CAPTURED",
            "TX-RACE",
            "APPROVED",
            "500000",
            "VND");
        var rawBytes = Encoding.UTF8.GetBytes(rawJson);
        using var clientA = _factory.CreateClient();
        using var clientB = _factory.CreateClient();

        var responses = await Task.WhenAll(
            PostWebhookAsync(clientA, rawBytes, IpnSecret),
            PostWebhookAsync(clientB, rawBytes, IpnSecret));
        try
        {
            var acknowledgements = new List<SepayIpnAckDto>();
            foreach (var response in responses)
            {
                var payload = await response.Content.ReadAsStringAsync();
                Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), payload);
                acknowledgements.Add(Deserialize<SepayIpnAckDto>(payload));
            }

            Assert.Multiple(() =>
            {
                Assert.That(
                    acknowledgements.Select(ack => ack.ProcessingStatus),
                    Is.EquivalentTo(new[]
                    {
                        PaymentWebhookProcessingStatus.Applied,
                        PaymentWebhookProcessingStatus.DuplicateIgnored
                    }));
                Assert.That(
                    acknowledgements.All(ack => ack.Received && ack.PaymentOrderId == orderId),
                    Is.True);
            });

            var orderRow = SingleRow(_factory, "SELECT * FROM PaymentOrders WHERE Id = @id;", ("@id", orderId));
            var attemptRow = SingleRow(
                _factory,
                "SELECT * FROM PaymentAttempts WHERE PaymentOrderId = @id;",
                ("@id", orderId));
            var roomRow = SingleRow(_factory, "SELECT * FROM Rooms WHERE Id = 'room-1';");
            Assert.Multiple(() =>
            {
                Assert.That(orderRow["Status"], Is.EqualTo("Succeeded"));
                Assert.That(ToLong(orderRow["Version"]), Is.EqualTo(2L));
                Assert.That(attemptRow["Status"], Is.EqualTo("Succeeded"));
                Assert.That(attemptRow["ProviderTransactionRef"], Is.EqualTo("TX-RACE"));
                Assert.That(roomRow["Status"], Is.EqualTo("Rented"));
                Assert.That(ToLong(roomRow["Version"]), Is.EqualTo(2L));
                Assert.That(ScalarLong(_factory, "SELECT COUNT(1) FROM PaymentWebhookEvents;"), Is.EqualTo(1L));
                Assert.That(ScalarLong(_factory, "SELECT COUNT(1) FROM Notifications;"), Is.EqualTo(2L));
                Assert.That(_pushCapture.Drain(), Has.Count.EqualTo(2));
            });
        }
        finally
        {
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }
    }

    [Test]
    public async Task Webhook_MismatchAndRoomUnavailable_NeedsReview_AndAdminListDetailResolveFlow()
    {
        SeedUser(_factory, "landlord-1", "Landlord", isVerified: true);
        SeedUser(_factory, "payer-1", "Student");
        SeedUser(_factory, "payer-2", "Student");
        SeedUser(_factory, "admin-1", "Admin");
        SeedUser(_factory, "admin-locked", "Admin", isLockedByAdmin: true);
        SeedUser(_factory, "admin-temp", "Admin", lockoutEndUtc: _clock.UtcNow.AddHours(2));
        SeedRoom(_factory, "room-1", "landlord-1", depositVnd: 500_000);
        SeedRoom(_factory, "room-2", "landlord-1", depositVnd: 500_000);

        using var payer = _factory.CreateAuthenticatedClient("payer-1", "Student");
        using var admin = _factory.CreateAuthenticatedClient("admin-1", "Admin");

        var order = await CreateOrderOkAsync(payer, "review-key", "room-1");
        var orderId = order.PaymentOrderId;
        var attemptRef = $"RTR-{orderId[..12]}-A1";

        var mismatchRaw = BuildIpnJson(
            "ORDER_PAID",
            attemptRef,
            "999999",
            "VND",
            "CAPTURED",
            "TX-MISMATCH",
            "APPROVED",
            "999999",
            "VND",
            cardNumber: CardNumberPii,
            cardHolderName: CardHolderPii);
        var mismatchBytes = Encoding.UTF8.GetBytes(mismatchRaw);
        var mismatchSha = Sha256Hex(mismatchBytes);

        using (var mismatchResponse = await PostWebhookAsync(_factory, mismatchBytes, IpnSecret))
        {
            var mismatchResponseRaw = await mismatchResponse.Content.ReadAsStringAsync();
            Assert.That(mismatchResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK), mismatchResponseRaw);
            var ack = Deserialize<SepayIpnAckDto>(mismatchResponseRaw);
            Assert.Multiple(() =>
            {
                Assert.That(ack.Received, Is.True);
                Assert.That(ack.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.NeedsReview));
                Assert.That(ack.PaymentOrderId, Is.EqualTo(orderId));
            });
        }

        var orderRow = SingleRow(_factory, "SELECT * FROM PaymentOrders WHERE Id = @id;", ("@id", orderId));
        var attemptRow = SingleRow(_factory, "SELECT * FROM PaymentAttempts WHERE PaymentOrderId = @id;", ("@id", orderId));
        var roomRow = SingleRow(_factory, "SELECT * FROM Rooms WHERE Id = 'room-1';");
        var webhookRow = SingleRow(_factory, "SELECT * FROM PaymentWebhookEvents WHERE PaymentOrderId = @id;", ("@id", orderId));
        var notificationRows = Query(_factory, "SELECT * FROM Notifications;");
        var attemptId = (string)attemptRow["Id"]!;
        var activeAdminIds = GetActiveAdminIds(_factory, _clock.UtcNow);

        Assert.Multiple(() =>
        {
            Assert.That(orderRow["Status"], Is.EqualTo("RequiresReview"));
            Assert.That(orderRow["ReviewReasonCode"], Is.EqualTo("AmountMismatch"));
            Assert.That(ToLong(orderRow["Version"]), Is.EqualTo(2L));
            Assert.That(orderRow["SucceededAtUtc"], Is.Null);
            Assert.That(attemptRow["Status"], Is.EqualTo("Initiated"));
            Assert.That(attemptRow["ProviderTransactionRef"], Is.Null);
            Assert.That(roomRow["Status"], Is.EqualTo("Available"));
            Assert.That(ToLong(roomRow["Version"]), Is.EqualTo(1L));

            Assert.That(webhookRow["AuthenticationResult"], Is.EqualTo("Accepted"));
            Assert.That(webhookRow["ProcessingStatus"], Is.EqualTo("NeedsReview"));
            Assert.That(webhookRow["NoteCode"], Is.EqualTo("AmountMismatch"));
            Assert.That(webhookRow["PayloadSha256"], Is.EqualTo(mismatchSha));
            Assert.That(webhookRow["PaymentOrderId"], Is.EqualTo(orderId));
            Assert.That(webhookRow["PaymentAttemptId"], Is.EqualTo(attemptId));
            Assert.That(webhookRow["ProviderOrderInvoiceNumber"], Is.EqualTo(attemptRef));
            Assert.That(webhookRow["ProviderTransactionRef"], Is.EqualTo("TX-MISMATCH"));
            Assert.That(webhookRow["ReportedAmountRaw"], Is.EqualTo("999999"));
            Assert.That(webhookRow["ReportedCurrency"], Is.EqualTo("VND"));

            Assert.That(activeAdminIds, Does.Contain("admin-1"));
            Assert.That(activeAdminIds, Does.Not.Contain("admin-locked"));
            Assert.That(activeAdminIds, Does.Not.Contain("admin-temp"));
            Assert.That(notificationRows, Has.Count.EqualTo(activeAdminIds.Count));
            Assert.That(
                notificationRows.Select(r => (string)r["UserId"]!).ToArray(),
                Is.EquivalentTo(activeAdminIds));
            Assert.That(
                notificationRows.All(r =>
                    Equals(r["Type"], "DepositPaymentRequiresReview") &&
                    Equals(r["TargetType"], "PaymentOrder") &&
                    Equals(r["TargetId"], orderId)),
                Is.True);
            Assert.That(notificationRows.Any(r => Equals(r["UserId"], "admin-locked") || Equals(r["UserId"], "admin-temp")), Is.False);
            Assert.That(notificationRows.Any(r => Equals(r["Type"], "DepositPaymentSucceeded")), Is.False);
            Assert.That(notificationRows.Any(r => Equals(r["Type"], "RoomDepositReceived")), Is.False);
        });

        using (var adminListResponse = await admin.GetAsync("/api/admin/payment-orders"))
        {
            var adminListRaw = await adminListResponse.Content.ReadAsStringAsync();
            Assert.That(adminListResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK), adminListRaw);
            var page = Deserialize<PagedResult<AdminPaymentOrderSummaryDto>>(adminListRaw);
            Assert.Multiple(() =>
            {
                Assert.That(page.TotalCount, Is.EqualTo(1));
                Assert.That(page.Items, Has.Count.EqualTo(1));
                var summary = page.Items[0];
                Assert.That(summary.PaymentOrderId, Is.EqualTo(orderId));
                Assert.That(summary.PayerUserId, Is.EqualTo("payer-1"));
                Assert.That(summary.RoomId, Is.EqualTo("room-1"));
                Assert.That(summary.Status, Is.EqualTo(PaymentOrderStatus.RequiresReview));
                Assert.That(summary.ReviewReasonCode, Is.EqualTo(PaymentReviewReasonCode.AmountMismatch));
                Assert.That(summary.AmountVnd, Is.EqualTo(500_000));
                Assert.That(summary.AttemptCount, Is.EqualTo(1));
            });
        }

        using (var studentAdminListResponse = await payer.GetAsync("/api/admin/payment-orders"))
        {
            await AssertProblemAsync(studentAdminListResponse, HttpStatusCode.Forbidden, ProblemCodes.Forbidden);
        }

        using (var adminDetailResponse = await admin.GetAsync($"/api/admin/payment-orders/{orderId}"))
        {
            var adminDetailRaw = await adminDetailResponse.Content.ReadAsStringAsync();
            Assert.That(adminDetailResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK), adminDetailRaw);
            AssertStrongEtag(adminDetailResponse, "\"2\"");

            var detail = Deserialize<AdminPaymentOrderDetailDto>(adminDetailRaw);
            var storedLaunchTokenHash = (string?)attemptRow["LaunchTokenHash"];
            Assert.Multiple(() =>
            {
                Assert.That(detail.PaymentOrderId, Is.EqualTo(orderId));
                Assert.That(detail.PayerUserId, Is.EqualTo("payer-1"));
                Assert.That(detail.Status, Is.EqualTo(PaymentOrderStatus.RequiresReview));
                Assert.That(detail.ReviewReasonCode, Is.EqualTo(PaymentReviewReasonCode.AmountMismatch));
                Assert.That(detail.AttemptCount, Is.EqualTo(1));
                Assert.That(detail.Attempts, Has.Count.EqualTo(1));
                Assert.That(detail.Attempts[0].Id, Is.EqualTo(attemptId));
                Assert.That(detail.Attempts[0].AttemptNumber, Is.EqualTo(1));
                Assert.That(detail.Attempts[0].ProviderOrderRef, Is.EqualTo(attemptRef));
                Assert.That(detail.Attempts[0].Status, Is.EqualTo(PaymentAttemptStatus.Initiated));
                Assert.That(detail.Attempts[0].LaunchedAtUtc, Is.Null);
                Assert.That(detail.WebhookEvents, Has.Count.EqualTo(1));
                Assert.That(detail.WebhookEvents[0].PayloadSha256, Is.EqualTo(mismatchSha));
                Assert.That(detail.WebhookEvents[0].AuthenticationResult, Is.EqualTo(PaymentWebhookAuthenticationResult.Accepted));
                Assert.That(detail.WebhookEvents[0].ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.NeedsReview));
                Assert.That(detail.WebhookEvents[0].NoteCode, Is.EqualTo("AmountMismatch"));

                Assert.That(adminDetailRaw.Contains("launchTokenHash", StringComparison.OrdinalIgnoreCase), Is.False);
                Assert.That(adminDetailRaw, Does.Not.Contain(storedLaunchTokenHash!));
                Assert.That(adminDetailRaw, Does.Not.Contain(CardNumberPii));
                Assert.That(adminDetailRaw, Does.Not.Contain(CardHolderPii));
                Assert.That(adminDetailRaw.Contains("card_number", StringComparison.OrdinalIgnoreCase), Is.False);
                Assert.That(adminDetailRaw.Contains("card_holder_name", StringComparison.OrdinalIgnoreCase), Is.False);
            });
        }

        var resolveUrl = $"/api/admin/payment-orders/{orderId}/resolve-review";

        using (var missingIfMatch = await SendJsonWithHeadersAsync(
                   admin,
                   HttpMethod.Post,
                   resolveUrl,
                   new { action = "ConfirmSucceeded", note = (string?)null }))
        {
            await AssertProblemAsync(missingIfMatch, HttpStatusCode.PreconditionRequired, ProblemCodes.IfMatchRequired);
        }

        using (var weakIfMatch = await SendJsonWithHeadersAsync(
                   admin,
                   HttpMethod.Post,
                   resolveUrl,
                   new { action = "ConfirmSucceeded", note = (string?)null },
                   ("If-Match", "W/\"2\"")))
        {
            await AssertProblemAsync(weakIfMatch, HttpStatusCode.PreconditionFailed, ProblemCodes.EtagMismatch);
        }

        using (var confirmMismatch = await SendJsonWithHeadersAsync(
                   admin,
                   HttpMethod.Post,
                   resolveUrl,
                   new { action = "ConfirmSucceeded", note = (string?)null },
                   ("If-Match", "\"2\"")))
        {
            await AssertProblemAsync(confirmMismatch, HttpStatusCode.Conflict, ProblemCodes.PaymentInvalidState);
        }

        Assert.Multiple(() =>
        {
            var unchangedOrder = SingleRow(_factory, "SELECT * FROM PaymentOrders WHERE Id = @id;", ("@id", orderId));
            Assert.That(unchangedOrder["Status"], Is.EqualTo("RequiresReview"));
            Assert.That(ToLong(unchangedOrder["Version"]), Is.EqualTo(2L));
            Assert.That(unchangedOrder["ReviewedByUserId"], Is.Null);
            Assert.That(ToLong(SingleRow(_factory, "SELECT * FROM Rooms WHERE Id = 'room-1';")["Version"]), Is.EqualTo(1L));
            Assert.That(ScalarLong(_factory, "SELECT COUNT(1) FROM Notifications;"), Is.EqualTo((long)activeAdminIds.Count));
            Assert.That(
                ScalarLong(_factory, "SELECT COUNT(1) FROM AuditLogs WHERE Action = 'PAYMENT_REVIEW_RESOLVED' AND EntityId = @id;", ("@id", orderId)),
                Is.EqualTo(0L));
        });

        using (var shortNoteResponse = await SendJsonWithHeadersAsync(
                   admin,
                   HttpMethod.Post,
                   resolveUrl,
                   new { action = "ResolveOffline", note = "abcd" },
                   ("If-Match", "\"2\"")))
        {
            await AssertProblemAsync(shortNoteResponse, HttpStatusCode.BadRequest, ProblemCodes.ValidationFailed);
        }

        using (var resolveOfflineResponse = await SendJsonWithHeadersAsync(
                   admin,
                   HttpMethod.Post,
                   resolveUrl,
                   new { action = "ResolveOffline", note = "  Manual refund handled  " },
                   ("If-Match", "\"2\"")))
        {
            var resolveRaw = await resolveOfflineResponse.Content.ReadAsStringAsync();
            Assert.That(resolveOfflineResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK), resolveRaw);
            AssertStrongEtag(resolveOfflineResponse, "\"3\"");

            var resolved = Deserialize<AdminPaymentOrderDetailDto>(resolveRaw);
            Assert.Multiple(() =>
            {
                Assert.That(resolved.Status, Is.EqualTo(PaymentOrderStatus.ResolvedOffline));
                Assert.That(resolved.ReviewReasonCode, Is.EqualTo(PaymentReviewReasonCode.AmountMismatch));
                Assert.That(resolved.ReviewResolutionNote, Is.EqualTo("Manual refund handled"));
                Assert.That(resolved.ReviewedByUserId, Is.EqualTo("admin-1"));
                Assert.That(resolved.ReviewedAtUtc, Is.Not.Null);
                Assert.That(resolved.ReviewedAtUtc, Is.EqualTo(_clock.UtcNow));
                Assert.That(resolved.Attempts, Has.Count.EqualTo(1));
                Assert.That(resolved.Attempts[0].Status, Is.EqualTo(PaymentAttemptStatus.Initiated));
                Assert.That(resolved.SucceededAtUtc, Is.Null);
            });
        }

        var resolvedOrderRow = SingleRow(_factory, "SELECT * FROM PaymentOrders WHERE Id = @id;", ("@id", orderId));
        var resolvedRoomRow = SingleRow(_factory, "SELECT * FROM Rooms WHERE Id = 'room-1';");
        var resolvedAttemptRow = SingleRow(_factory, "SELECT * FROM PaymentAttempts WHERE PaymentOrderId = @id;", ("@id", orderId));
        var auditRow = SingleRow(
            _factory,
            "SELECT * FROM AuditLogs WHERE Action = 'PAYMENT_REVIEW_RESOLVED' AND EntityId = @id;",
            ("@id", orderId));
        var allNotifications = Query(_factory, "SELECT * FROM Notifications;");

        Assert.Multiple(() =>
        {
            Assert.That(resolvedOrderRow["Status"], Is.EqualTo("ResolvedOffline"));
            Assert.That(resolvedOrderRow["ReviewReasonCode"], Is.EqualTo("AmountMismatch"));
            Assert.That(resolvedOrderRow["ReviewResolutionNote"], Is.EqualTo("Manual refund handled"));
            Assert.That(resolvedOrderRow["ReviewedByUserId"], Is.EqualTo("admin-1"));
            Assert.That(resolvedOrderRow["ReviewedAtUtc"], Is.Not.Null);
            Assert.That(ToLong(resolvedOrderRow["Version"]), Is.EqualTo(3L));
            Assert.That(resolvedRoomRow["Status"], Is.EqualTo("Available"));
            Assert.That(ToLong(resolvedRoomRow["Version"]), Is.EqualTo(1L));
            Assert.That(resolvedAttemptRow["Status"], Is.EqualTo("Initiated"));

            Assert.That(auditRow["UserId"], Is.EqualTo("admin-1"));
            Assert.That(auditRow["Role"], Is.EqualTo("Admin"));
            Assert.That(auditRow["EntityType"], Is.EqualTo("PaymentOrder"));
            Assert.That(ToLong(auditRow["IsSuccess"]), Is.EqualTo(1L));
            Assert.That((string?)auditRow["DetailsJson"], Does.Contain("ResolveOffline"));

            Assert.That(allNotifications, Has.Count.EqualTo(activeAdminIds.Count + 1));
            Assert.That(
                allNotifications.Count(r =>
                    activeAdminIds.Contains((string)r["UserId"]!) &&
                    Equals(r["Type"], "DepositPaymentRequiresReview") &&
                    Equals(r["TargetId"], orderId)),
                Is.EqualTo(activeAdminIds.Count));
            var payerResolved = allNotifications.Single(r => Equals(r["UserId"], "payer-1"));
            Assert.That(payerResolved["Type"], Is.EqualTo("DepositReviewResolved"));
            Assert.That(payerResolved["TargetType"], Is.EqualTo("PaymentOrder"));
            Assert.That(payerResolved["TargetId"], Is.EqualTo(orderId));
            Assert.That(allNotifications.Any(r => Equals(r["Type"], "DepositPaymentSucceeded")), Is.False);
            Assert.That(allNotifications.Any(r => Equals(r["Type"], "RoomDepositReceived")), Is.False);
        });

        using (var unknownOrderResponse = await SendJsonWithHeadersAsync(
                   admin,
                   HttpMethod.Post,
                   "/api/admin/payment-orders/unknown-order/resolve-review",
                   new { action = "ResolveOffline", note = "Manual refund handled" },
                   ("If-Match", "\"1\"")))
        {
            await AssertProblemAsync(unknownOrderResponse, HttpStatusCode.NotFound, ProblemCodes.NotFound);
        }

        using (var studentResolveResponse = await SendJsonWithHeadersAsync(
                   payer,
                   HttpMethod.Post,
                   resolveUrl,
                   new { action = "ResolveOffline", note = "Manual refund handled" },
                   ("If-Match", "\"3\"")))
        {
            await AssertProblemAsync(studentResolveResponse, HttpStatusCode.Forbidden, ProblemCodes.Forbidden);
        }

        using var payer2 = _factory.CreateAuthenticatedClient("payer-2", "Student");
        var order2 = await CreateOrderOkAsync(payer2, "room-unavailable-key", "room-2");
        var order2Id = order2.PaymentOrderId;
        var attempt2Ref = $"RTR-{order2Id[..12]}-A1";
        ExecuteNonQuery(_factory, "UPDATE Rooms SET Status = 'Rented', Version = Version + 1 WHERE Id = 'room-2';");

        var roomUnavailableRaw = BuildIpnJson(
            "ORDER_PAID",
            attempt2Ref,
            "500000",
            "VND",
            "CAPTURED",
            "TX-ROOM-2",
            "APPROVED",
            "500000",
            "VND");
        using (var roomUnavailableResponse = await PostWebhookAsync(_factory, Encoding.UTF8.GetBytes(roomUnavailableRaw), IpnSecret))
        {
            var roomUnavailableBody = await roomUnavailableResponse.Content.ReadAsStringAsync();
            Assert.That(roomUnavailableResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK), roomUnavailableBody);
            var ack = Deserialize<SepayIpnAckDto>(roomUnavailableBody);
            Assert.Multiple(() =>
            {
                Assert.That(ack.Received, Is.True);
                Assert.That(ack.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.NeedsReview));
                Assert.That(ack.PaymentOrderId, Is.EqualTo(order2Id));
            });
        }

        var order2Row = SingleRow(_factory, "SELECT * FROM PaymentOrders WHERE Id = @id;", ("@id", order2Id));
        var room2Row = SingleRow(_factory, "SELECT * FROM Rooms WHERE Id = 'room-2';");
        var notificationsAfterRoomUnavailable = Query(_factory, "SELECT * FROM Notifications;");
        Assert.Multiple(() =>
        {
            Assert.That(order2Row["Status"], Is.EqualTo("RequiresReview"));
            Assert.That(order2Row["ReviewReasonCode"], Is.EqualTo("RoomUnavailable"));
            Assert.That(ToLong(order2Row["Version"]), Is.EqualTo(2L));
            Assert.That(order2Row["SucceededAtUtc"], Is.Null);
            Assert.That(room2Row["Status"], Is.EqualTo("Rented"));
            Assert.That(ToLong(room2Row["Version"]), Is.EqualTo(2L));
            Assert.That(notificationsAfterRoomUnavailable, Has.Count.EqualTo((activeAdminIds.Count * 2) + 1));
            Assert.That(
                notificationsAfterRoomUnavailable.Count(r => (string?)r["UserId"] == "admin-1" && Equals(r["Type"], "DepositPaymentRequiresReview")),
                Is.EqualTo(2));
            Assert.That(
                notificationsAfterRoomUnavailable.Count(r =>
                    activeAdminIds.Contains((string)r["UserId"]!) && Equals(r["Type"], "DepositPaymentRequiresReview")),
                Is.EqualTo(activeAdminIds.Count * 2));
            Assert.That(notificationsAfterRoomUnavailable.Any(r => Equals(r["UserId"], "admin-locked")), Is.False);
            Assert.That(notificationsAfterRoomUnavailable.Any(r => Equals(r["UserId"], "admin-temp")), Is.False);
            Assert.That(notificationsAfterRoomUnavailable.Any(r => Equals(r["Type"], "DepositPaymentSucceeded")), Is.False);
            Assert.That(notificationsAfterRoomUnavailable.Any(r => Equals(r["Type"], "RoomDepositReceived")), Is.False);
        });
    }


    [Test]
    public async Task LandlordReceipts_OwnRoomsSucceededOnly_NoPayerPii()
    {
        SeedUser(_factory, "landlord-1", "Landlord", isVerified: true);
        SeedUser(_factory, "landlord-2", "Landlord", isVerified: true);
        SeedUser(_factory, "payer-1", "Student");
        SeedUser(_factory, "payer-2", "Student");
        SeedUser(_factory, "payer-3", "Student");

        const string room1Title = "Phòng trọ landlord một";
        const string room2Title = "Phòng trọ landlord hai";
        const string room3Title = "Phòng trọ landlord ba";
        SeedRoom(_factory, "room-1", "landlord-1", depositVnd: 500_000, title: room1Title);
        SeedRoom(_factory, "room-2", "landlord-2", depositVnd: 500_000, title: room2Title);
        SeedRoom(_factory, "room-3", "landlord-1", depositVnd: 500_000, title: room3Title);

        using var payer1 = _factory.CreateAuthenticatedClient("payer-1", "Student");
        using var payer2 = _factory.CreateAuthenticatedClient("payer-2", "Student");
        using var payer3 = _factory.CreateAuthenticatedClient("payer-3", "Student");
        using var landlord1 = _factory.CreateAuthenticatedClient("landlord-1", "Landlord");
        using var landlord2 = _factory.CreateAuthenticatedClient("landlord-2", "Landlord");

        var order1 = await CreateOrderOkAsync(payer1, "receipts-key-1", "room-1");
        await PostAppliedIpnAsync(
            _factory,
            $"RTR-{order1.PaymentOrderId[..12]}-A1",
            transactionId: "TX-R1",
            amount: "500000");

        var order2 = await CreateOrderOkAsync(payer2, "receipts-key-2", "room-2");
        await PostAppliedIpnAsync(
            _factory,
            $"RTR-{order2.PaymentOrderId[..12]}-A1",
            transactionId: "TX-R2",
            amount: "500000");

        var order3 = await CreateOrderOkAsync(payer3, "receipts-key-3", "room-3");
        var token3 = ExtractRawToken(order3);
        using (var launchResponse = await _factory.Client.GetAsync($"/api/payments/checkout/{token3}"))
        {
            Assert.That(launchResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK), await launchResponse.Content.ReadAsStringAsync());
        }

        Assert.That(
            SingleRow(_factory, "SELECT * FROM PaymentOrders WHERE Id = @id;", ("@id", order3.PaymentOrderId))["Status"],
            Is.EqualTo("Pending"));

        using (var landlord1Response = await landlord1.GetAsync("/api/landlord/payment-orders"))
        {
            var landlord1Raw = await landlord1Response.Content.ReadAsStringAsync();
            Assert.That(landlord1Response.StatusCode, Is.EqualTo(HttpStatusCode.OK), landlord1Raw);
            var page = Deserialize<PagedResult<LandlordDepositReceiptDto>>(landlord1Raw);
            Assert.Multiple(() =>
            {
                Assert.That(page.TotalCount, Is.EqualTo(1));
                Assert.That(page.Items, Has.Count.EqualTo(1));
                var receipt = page.Items[0];
                Assert.That(receipt.PaymentOrderId, Is.EqualTo(order1.PaymentOrderId));
                Assert.That(receipt.RoomId, Is.EqualTo("room-1"));
                Assert.That(receipt.RoomTitle, Is.EqualTo(room1Title));
                Assert.That(receipt.AmountVnd, Is.EqualTo(500_000));
                Assert.That(receipt.Currency, Is.EqualTo(PaymentCurrency.VND));
                Assert.That(receipt.SucceededAtUtc, Is.EqualTo(_clock.UtcNow));
            });

            Assert.Multiple(() =>
            {
                foreach (var forbidden in new[]
                         {
                             "payerUserId",
                             "payer-1",
                             "payer-2",
                             "payer-3",
                             "@example.com",
                             "0912345678",
                             "card_number",
                             "card_holder_name",
                             "TX-R1",
                             "TX-R2",
                             "RTR-",
                             "launchTokenHash",
                             order2.PaymentOrderId,
                             order3.PaymentOrderId
                         })
                {
                    Assert.That(
                        landlord1Raw.Contains(forbidden, StringComparison.OrdinalIgnoreCase),
                        Is.False,
                        $"Landlord receipt JSON must not contain '{forbidden}'.");
                }
            });
        }

        using (var landlord2Response = await landlord2.GetAsync("/api/landlord/payment-orders"))
        {
            var landlord2Raw = await landlord2Response.Content.ReadAsStringAsync();
            Assert.That(landlord2Response.StatusCode, Is.EqualTo(HttpStatusCode.OK), landlord2Raw);
            var page = Deserialize<PagedResult<LandlordDepositReceiptDto>>(landlord2Raw);
            Assert.Multiple(() =>
            {
                Assert.That(page.TotalCount, Is.EqualTo(1));
                Assert.That(page.Items, Has.Count.EqualTo(1));
                Assert.That(page.Items[0].PaymentOrderId, Is.EqualTo(order2.PaymentOrderId));
                Assert.That(page.Items[0].RoomId, Is.EqualTo("room-2"));
                Assert.That(page.Items[0].RoomTitle, Is.EqualTo(room2Title));
                Assert.That(landlord2Raw, Does.Not.Contain(order1.PaymentOrderId));
                Assert.That(landlord2Raw, Does.Not.Contain("payer-1"));
                Assert.That(landlord2Raw, Does.Not.Contain("payer-2"));
                Assert.That(landlord2Raw, Does.Not.Contain("payer-3"));
            });
        }

        using (var studentResponse = await payer1.GetAsync("/api/landlord/payment-orders"))
        {
            await AssertProblemAsync(studentResponse, HttpStatusCode.Forbidden, ProblemCodes.Forbidden);
        }

        using (var anonymousResponse = await _factory.Client.GetAsync("/api/landlord/payment-orders"))
        {
            await AssertProblemAsync(anonymousResponse, HttpStatusCode.Unauthorized, ProblemCodes.Unauthorized);
        }
    }


    [Test]
    public async Task RateLimiting_PaymentsAndWebhook_Return429RateLimited()
    {
        var rateClock = new FakeClock();
        var ratePush = new CapturingPushPort();
        var rateProvider = new FakePaymentProvider();
        using var rateFactory = CreateFactory(
            rateClock,
            ratePush,
            rateProvider,
            new Dictionary<string, string?>
            {
                ["Payments:RateLimitPerMinute"] = "2",
                ["Payments:WebhookRateLimitPerMinute"] = "2"
            });

        SeedUser(rateFactory, "rate-student", "Student");
        using var student = rateFactory.CreateAuthenticatedClient("rate-student", "Student");

        using (var first = await student.GetAsync("/api/me/payment-orders"))
        {
            Assert.That(first.StatusCode, Is.EqualTo(HttpStatusCode.OK), await first.Content.ReadAsStringAsync());
        }

        using (var second = await student.GetAsync("/api/me/payment-orders"))
        {
            Assert.That(second.StatusCode, Is.EqualTo(HttpStatusCode.OK), await second.Content.ReadAsStringAsync());
        }

        using (var third = await student.GetAsync("/api/me/payment-orders"))
        {
            await AssertProblemAsync(third, HttpStatusCode.TooManyRequests, ProblemCodes.RateLimited);
        }

        var webhookBody = Encoding.UTF8.GetBytes("{}");
        for (var i = 0; i < 2; i++)
        {
            using var rejected = await PostWebhookAsync(rateFactory, webhookBody, "wrong-secret");
            await AssertProblemAsync(rejected, HttpStatusCode.Unauthorized, ProblemCodes.Unauthorized);
        }

        using (var rateLimitedWebhook = await PostWebhookAsync(rateFactory, webhookBody, "wrong-secret"))
        {
            await AssertProblemAsync(rateLimitedWebhook, HttpStatusCode.TooManyRequests, ProblemCodes.RateLimited);
        }
    }


    private static TestApiFactory CreateFactory(
        FakeClock clock,
        CapturingPushPort pushCapture,
        FakePaymentProvider fakeProvider,
        IReadOnlyDictionary<string, string?>? extraSettings = null)
    {
        var settings = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["Payments:PublicBaseUrl"] = PublicBaseUrl,
            ["Payments:CheckoutInitUrl"] = CheckoutInitUrl
        };

        if (extraSettings is not null)
        {
            foreach (var (key, value) in extraSettings)
            {
                settings[key] = value;
            }
        }

        return new TestApiFactory(new TestApiHostOptions
        {
            Environment = "Development",
            UseFileDatabase = false,
            SeedDemoRooms = false,
            SeedExtendedDemoData = false,
            SeedDemoPhotos = false,
            UseMockSso = true,
            UseMockPush = true,
            DisableMediaBackgroundJobs = true,
            ExtraSettings = settings,
            ConfigureWebHost = webHost => webHost.ConfigureServices(services =>
            {
                services.RemoveAll<IClock>();
                services.AddSingleton<IClock>(clock);
                services.RemoveAll<IPushNotificationPort>();
                services.AddSingleton<IPushNotificationPort>(pushCapture);
                services.RemoveAll<IPaymentProviderPort>();
                services.AddSingleton<IPaymentProviderPort>(fakeProvider);
            })
        });
    }

    private static TestApiFactory CreateRealSepayFactory(
        FakeClock clock,
        CapturingPushPort pushCapture)
    {
        var settings = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["Payments:UseMockProvider"] = "false",
            ["Payments:MerchantId"] = "merchant-test",
            ["Payments:CheckoutSecretKey"] = "checkout-secret-test",
            ["Payments:IpnSecretKey"] = IpnSecret,
            ["Payments:CheckoutInitUrl"] = CheckoutInitUrl,
            ["Payments:OrderApiBaseUrl"] = "https://pgapi-sandbox.sepay.vn",
            ["Payments:PublicBaseUrl"] = PublicBaseUrl
        };

        return new TestApiFactory(new TestApiHostOptions
        {
            Environment = "Development",
            UseFileDatabase = false,
            SeedDemoRooms = false,
            SeedExtendedDemoData = false,
            SeedDemoPhotos = false,
            UseMockSso = true,
            UseMockPush = true,
            DisableMediaBackgroundJobs = true,
            ExtraSettings = settings,
            ConfigureWebHost = webHost => webHost.ConfigureServices(services =>
            {
                services.RemoveAll<IClock>();
                services.AddSingleton<IClock>(clock);
                services.RemoveAll<IPushNotificationPort>();
                services.AddSingleton<IPushNotificationPort>(pushCapture);
                foreach (var descriptor in services
                             .Where(item =>
                                 item.ServiceType == typeof(IHostedService) &&
                                 item.ImplementationType == typeof(PaymentReconciliationService))
                             .ToList())
                {
                    services.Remove(descriptor);
                }
            })
        });
    }

    private static async Task<HttpResponseMessage> SendCreateOrderAsync(
        HttpClient client,
        string? idempotencyKey,
        string purposeType,
        string roomId)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/me/payment-orders")
        {
            Content = JsonContent.Create(new { purposeType, roomId })
        };
        if (idempotencyKey is not null)
        {
            request.Headers.TryAddWithoutValidation("Idempotency-Key", idempotencyKey);
        }

        return await client.SendAsync(request);
    }

    private static async Task<PaymentOrderDetailDto> CreateOrderOkAsync(
        HttpClient client,
        string idempotencyKey,
        string roomId)
    {
        using var response = await SendCreateOrderAsync(client, idempotencyKey, "RoomDeposit", roomId);
        var payload = await response.Content.ReadAsStringAsync();
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created), payload);
        AssertStrongEtag(response, "\"1\"");
        return Deserialize<PaymentOrderDetailDto>(payload);
    }

    private static async Task<HttpResponseMessage> SendJsonWithHeadersAsync(
        HttpClient client,
        HttpMethod method,
        string url,
        object? body,
        params (string Name, string? Value)[] headers)
    {
        using var request = new HttpRequestMessage(method, url);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        foreach (var (name, value) in headers)
        {
            if (value is not null)
            {
                request.Headers.TryAddWithoutValidation(name, value);
            }
        }

        return await client.SendAsync(request);
    }

    private static Task<HttpResponseMessage> PostWebhookAsync(
        TestApiFactory factory,
        byte[] rawBytes,
        string? secretKey) =>
        PostWebhookAsync(factory.Client, rawBytes, secretKey);

    private static async Task<HttpResponseMessage> PostWebhookAsync(
        HttpClient client,
        byte[] rawBytes,
        string? secretKey)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/webhooks/payments/sepay")
        {
            Content = new ByteArrayContent(rawBytes)
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        if (secretKey is not null)
        {
            request.Headers.TryAddWithoutValidation("X-Secret-Key", secretKey);
        }

        return await client.SendAsync(request);
    }

    private static async Task PostAppliedIpnAsync(
        TestApiFactory factory,
        string orderInvoiceNumber,
        string transactionId,
        string amount)
    {
        var rawJson = BuildIpnJson(
            "ORDER_PAID",
            orderInvoiceNumber,
            amount,
            "VND",
            "CAPTURED",
            transactionId,
            "APPROVED",
            amount,
            "VND");
        using var response = await PostWebhookAsync(factory, Encoding.UTF8.GetBytes(rawJson), IpnSecret);
        var payload = await response.Content.ReadAsStringAsync();
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), payload);
        var ack = Deserialize<SepayIpnAckDto>(payload);
        Assert.Multiple(() =>
        {
            Assert.That(ack.Received, Is.True);
            Assert.That(ack.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.Applied));
            Assert.That(ack.PaymentOrderId, Is.Not.Null);
        });
    }

    private static async Task AssertLauncherInvalidAsync(HttpResponseMessage response)
    {
        await AssertProblemAsync(response, HttpStatusCode.NotFound, ProblemCodes.PaymentLaunchTokenInvalid);
        Assert.Multiple(() =>
        {
            Assert.That(HeaderContains(response, "Cache-Control", "no-store"), Is.True, "404 launcher must be no-store.");
            Assert.That(HeaderContains(response, "Referrer-Policy", "no-referrer"), Is.True, "404 launcher must be no-referrer.");
            Assert.That(
                HeaderContains(response, "Content-Security-Policy", "form-action " + CheckoutOrigin),
                Is.True,
                "404 launcher must restrict form-action to the checkout origin.");
        });
    }

    private static async Task AssertProblemAsync(
        HttpResponseMessage response,
        HttpStatusCode expectedStatus,
        string expectedCode,
        string? preReadPayload = null)
    {
        var payload = preReadPayload ?? await response.Content.ReadAsStringAsync();
        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(expectedStatus), payload);
            Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/problem+json"), payload);
        });

        using var problem = JsonDocument.Parse(payload);
        Assert.That(problem.RootElement.GetProperty("errorCode").GetString(), Is.EqualTo(expectedCode), payload);
    }

    private static T Deserialize<T>(string json) where T : class
    {
        var result = JsonSerializer.Deserialize<T>(json, TestJsonOptions.Default);
        Assert.That(result, Is.Not.Null, json);
        return result!;
    }

    private static void AssertStrongEtag(HttpResponseMessage response, string expectedTag)
    {
        Assert.That(response.Headers.ETag, Is.Not.Null);
        Assert.That(response.Headers.ETag!.Tag, Is.EqualTo(expectedTag));
        Assert.That(response.Headers.ETag.IsWeak, Is.False);
    }

    private static bool HeaderContains(HttpResponseMessage response, string headerName, string expectedFragment)
    {
        if (!response.Headers.TryGetValues(headerName, out var values) && !response.Content.Headers.TryGetValues(headerName, out values))
        {
            return false;
        }

        return values.Any(value => value.Contains(expectedFragment, StringComparison.OrdinalIgnoreCase));
    }

    private static string ExtractRawToken(PaymentOrderDetailDto order)
    {
        Assert.That(order.CheckoutAction, Is.Not.Null);
        var launchUrl = order.CheckoutAction!.LaunchUrl;
        Assert.That(launchUrl, Does.StartWith($"{PublicBaseUrl}/api/payments/checkout/"));
        var token = launchUrl[(launchUrl.LastIndexOf('/') + 1)..];
        Assert.That(token, Does.Match("^[A-Za-z0-9_-]{43}$"));
        return token;
    }

    private static void AssertOrderUnchangedActive(TestApiFactory factory, string paymentOrderId)
    {
        var orderRow = SingleRow(factory, "SELECT * FROM PaymentOrders WHERE Id = @id;", ("@id", paymentOrderId));
        var attemptRow = SingleRow(factory, "SELECT * FROM PaymentAttempts WHERE PaymentOrderId = @id;", ("@id", paymentOrderId));
        Assert.Multiple(() =>
        {
            Assert.That(orderRow["Status"], Is.EqualTo("Created"));
            Assert.That(orderRow["CancelledAtUtc"], Is.Null);
            Assert.That(ToLong(orderRow["Version"]), Is.EqualTo(1L));
            Assert.That(attemptRow["Status"], Is.EqualTo("Initiated"));
        });
    }

    private static string BuildIpnJson(
        string notificationType,
        string orderInvoiceNumber,
        string orderAmount,
        string orderCurrency,
        string orderStatus,
        string transactionId,
        string transactionStatus,
        string transactionAmount,
        string transactionCurrency,
        string? cardNumber = null,
        string? cardHolderName = null)
    {
        var transaction = new Dictionary<string, object?>
        {
            ["id"] = "sepay-tx-internal",
            ["transaction_id"] = transactionId,
            ["payment_method"] = "CARD",
            ["transaction_type"] = "PAYMENT",
            ["transaction_date"] = "2026-12-16 16:00:00",
            ["transaction_status"] = transactionStatus,
            ["transaction_amount"] = transactionAmount,
            ["transaction_currency"] = transactionCurrency
        };

        if (cardNumber is not null)
        {
            transaction["card_number"] = cardNumber;
        }

        if (cardHolderName is not null)
        {
            transaction["card_holder_name"] = cardHolderName;
        }

        var payload = new Dictionary<string, object?>
        {
            ["timestamp"] = 1765872000,
            ["notification_type"] = notificationType,
            ["order"] = new Dictionary<string, object?>
            {
                ["id"] = "sepay-order-internal",
                ["order_id"] = "SP-ORDER-1",
                ["order_invoice_number"] = orderInvoiceNumber,
                ["order_amount"] = orderAmount,
                ["order_currency"] = orderCurrency,
                ["order_status"] = orderStatus,
                ["order_description"] = "Discarded provider description",
                ["user_agent"] = "Mozilla/5.0 Test",
                ["ip_address"] = "203.0.113.10",
                ["custom_data"] = Array.Empty<object>()
            },
            ["transaction"] = transaction,
            ["customer"] = new Dictionary<string, object?>
            {
                ["id"] = "cust-1",
                ["customer_id"] = "cust-ext-1"
            }
        };

        return JsonSerializer.Serialize(payload);
    }


    private static void SeedUser(
        TestApiFactory factory,
        string id,
        string role,
        string preferredLanguage = "en",
        string fullName = "Seed User",
        bool isVerified = true,
        bool isLockedByAdmin = false,
        DateTime? lockoutEndUtc = null)
    {
        var now = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
        var email = $"{id}@example.com";
        ExecuteNonQuery(
            factory,
            """
            INSERT INTO Users (
                Id, Email, NormalizedEmail, FullName, PasswordHash, Role, AuthProvider,
                SsoSubjectId, PhoneNumber, StudentCode, IsVerified, FailedLoginCount,
                LockoutEndUtc, CreatedAtUtc, UpdatedAtUtc, SelectedCampusId, PreferredLanguage,
                IsLockedByAdmin, AdminLockReason, AdminLockedAtUtc, Version
            ) VALUES (
                @id, @email, @normalizedEmail, @fullName, 'hash', @role, 'Local',
                NULL, @phone, NULL, @isVerified, 0,
                @lockoutEndUtc, @now, @now, 'ICTU', @lang,
                @isLockedByAdmin, @adminLockReason, @adminLockedAtUtc, 1
            );
            """,
            ("@id", id),
            ("@email", email),
            ("@normalizedEmail", email.ToLowerInvariant()),
            ("@fullName", fullName),
            ("@role", role),
            ("@phone", role == "Landlord" ? "0912345678" : null),
            ("@isVerified", isVerified ? 1 : 0),
            ("@lockoutEndUtc", lockoutEndUtc?.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)),
            ("@now", now),
            ("@lang", preferredLanguage),
            ("@isLockedByAdmin", isLockedByAdmin ? 1 : 0),
            ("@adminLockReason", isLockedByAdmin ? "Locked for test" : null),
            ("@adminLockedAtUtc", isLockedByAdmin ? now : null));
    }

    private static void SeedRoom(
        TestApiFactory factory,
        string id,
        string landlordId,
        long depositVnd = 500_000,
        ListingStatus status = ListingStatus.Available,
        string? title = null)
    {
        var now = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
        ExecuteNonQuery(
            factory,
            """
            INSERT INTO Rooms (
                Id, LandlordId, Title, Description, RoomType, MonthlyRentVnd, DepositVnd, AreaM2,
                MaxOccupants, Furnishing, AvailableFrom, AddressLine, Ward, District, Latitude, Longitude,
                ElectricityPriceVndPerKwh, WaterPriceVnd, WaterPriceUnit, InternetFeeVnd, ParkingFeeVnd,
                OtherFeesNote, Status, StatusReason, NeedsReReview, IsSafetyVerified, VerifiedAtUtc,
                VerifiedByUserId, PublishedAtUtc, LastUpdatedAtUtc, CreatedAtUtc, Version
            ) VALUES (
                @id, @landlordId, @title, 'Clean room near ICTU', 'BoardingRoom', 2000000, @depositVnd, 22.0,
                2, 'Basic', NULL, '12 Duong Z115', 'Quyet Thang', 'TP. Thai Nguyen', 21.5851, 105.8066,
                NULL, NULL, NULL, NULL, NULL,
                NULL, @status, NULL, 0, 1, @now,
                'seed-admin', @now, @now, @now, 1
            );
            """,
            ("@id", id),
            ("@landlordId", landlordId),
            ("@title", title ?? $"Phòng trọ test {id}"),
            ("@depositVnd", depositVnd),
            ("@status", status.ToString()),
            ("@now", now));
    }

    private static void SeedDevice(TestApiFactory factory, string installationId, string userId, string pushToken)
    {
        var now = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
        ExecuteNonQuery(
            factory,
            """
            INSERT INTO DeviceRegistrations (InstallationId, UserId, PushToken, Platform, CreatedAtUtc, LastSeenAtUtc)
            VALUES (@installationId, @userId, @pushToken, 'Android', @now, @now);
            """,
            ("@installationId", installationId),
            ("@userId", userId),
            ("@pushToken", pushToken),
            ("@now", now));
    }

    private static int ExecuteNonQuery(
        TestApiFactory factory,
        string sql,
        params (string Name, object? Value)[] parameters)
    {
        using var lease = factory.OpenDatabaseConnection();
        using var cmd = lease.Connection.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        return cmd.ExecuteNonQuery();
    }

    private static List<Dictionary<string, object?>> Query(
        TestApiFactory factory,
        string sql,
        params (string Name, object? Value)[] parameters)
    {
        using var lease = factory.OpenDatabaseConnection();
        using var cmd = lease.Connection.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        using var reader = cmd.ExecuteReader();
        var rows = new List<Dictionary<string, object?>>();
        while (reader.Read())
        {
            var row = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < reader.FieldCount; i++)
            {
                row[reader.GetName(i)] = reader.IsDBNull(i) ? null : reader.GetValue(i);
            }

            rows.Add(row);
        }

        return rows;
    }

    private static Dictionary<string, object?> SingleRow(
        TestApiFactory factory,
        string sql,
        params (string Name, object? Value)[] parameters)
    {
        var rows = Query(factory, sql, parameters);
        Assert.That(rows, Has.Count.EqualTo(1), sql);
        return rows[0];
    }

    private static long ScalarLong(
        TestApiFactory factory,
        string sql,
        params (string Name, object? Value)[] parameters)
    {
        using var lease = factory.OpenDatabaseConnection();
        using var cmd = lease.Connection.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        var result = cmd.ExecuteScalar();
        return Convert.ToInt64(result, CultureInfo.InvariantCulture);
    }

    private static List<string> ReadTableTextValues(TestApiFactory factory, string table)
    {
        var rows = Query(factory, $"SELECT * FROM {table};");
        return rows
            .SelectMany(row => row.Values)
            .Where(value => value is not null)
            .Select(value => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty)
            .ToList();
    }

    private static IReadOnlyList<string> GetActiveAdminIds(TestApiFactory factory, DateTime utcNow) =>
        Query(
                factory,
                """
                SELECT Id FROM Users
                WHERE Role = 'Admin'
                  AND IsLockedByAdmin = 0
                  AND (LockoutEndUtc IS NULL OR LockoutEndUtc <= @utcNow)
                ORDER BY Id ASC;
                """,
                ("@utcNow", utcNow.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)))
            .Select(row => (string)row["Id"]!)
            .ToList();

    private static string SnapshotTables(TestApiFactory factory, params string[] tableNames) =>
        string.Join(
            "\n",
            tableNames
                .OrderBy(name => name, StringComparer.Ordinal)
                .Select(tableName =>
                {
                    var rows = Query(factory, $"SELECT * FROM {tableName};")
                        .Select(row => string.Join(
                            ";",
                            row.OrderBy(pair => pair.Key, StringComparer.Ordinal)
                                .Select(pair => $"{pair.Key}={Convert.ToString(pair.Value, CultureInfo.InvariantCulture)}")))
                        .OrderBy(text => text, StringComparer.Ordinal);
                    return $"[{tableName}]\n{string.Join("\n", rows)}";
                }));

    private static long ToLong(object? value) =>
        Convert.ToInt64(value, CultureInfo.InvariantCulture);

    private static string Sha256Hex(string value) => Sha256Hex(Encoding.UTF8.GetBytes(value));

    private static string Sha256Hex(ReadOnlySpan<byte> bytes) =>
        Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private static DateTime ParseUtc(string? value) =>
        DateTime.Parse(value!, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);


    private static PaymentProviderOrderLookupResult PendingLookup(string providerOrderRef) =>
        new(
            PaymentProviderLookupOutcome.Pending,
            providerOrderRef,
            ProviderOrderStatus: "PENDING",
            ProviderTransactionStatus: "PENDING",
            ProviderInternalOrderId: null,
            ProviderTransactionRef: null,
            ReportedAmountRaw: null,
            ReportedCurrency: null,
            NormalizedFailureCode: null);

    private sealed class FakeClock : IClock
    {
        public DateTime UtcNow { get; set; } = DefaultNow;
    }

    private sealed record CapturedPush(IReadOnlyList<string> Tokens, PushMessage Message);

    private sealed class CapturingPushPort : IPushNotificationPort
    {
        private readonly ConcurrentQueue<CapturedPush> _sent = new();

        public IReadOnlyList<CapturedPush> Drain()
        {
            var items = new List<CapturedPush>();
            while (_sent.TryDequeue(out var item))
            {
                items.Add(item);
            }

            return items;
        }

        public Task<PushSendResult> SendAsync(
            IReadOnlyList<string> pushTokens,
            PushMessage message,
            CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            var tokens = pushTokens.ToArray();
            _sent.Enqueue(new CapturedPush(tokens, message));
            return Task.FromResult(new PushSendResult(tokens.Length, Array.Empty<string>(), HasTransientFailure: false));
        }
    }

    private sealed class FakePaymentProvider : IPaymentProviderPort
    {
        private readonly object _gate = new();
        private readonly List<string> _lookupCalls = [];

        public Func<string, PaymentProviderOrderLookupResult>? LookupHandler { get; set; }

        public PaymentProvider Provider => PaymentProvider.SepayGateway;

        public IReadOnlyList<string> LookupCalls
        {
            get
            {
                lock (_gate)
                {
                    return _lookupCalls.ToArray();
                }
            }
        }

        public void ResetLookupCalls()
        {
            lock (_gate)
            {
                _lookupCalls.Clear();
            }
        }

        public PaymentSignedCheckoutForm BuildSignedCheckoutForm(PaymentCheckoutFormBuildRequest request)
        {
            var fields = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["order_invoice_number"] = request.ProviderOrderRef,
                ["amount_vnd"] = request.AmountVnd.ToString(CultureInfo.InvariantCulture),
                ["return_url"] = request.ReturnUrl.AbsoluteUri
            };

            return new PaymentSignedCheckoutForm(
                new Uri(CheckoutInitUrl),
                CheckoutOrigin,
                fields);
        }

        public PaymentWebhookAuthResult AuthenticateAndNormalizeWebhook(
            ReadOnlySpan<byte> rawBodyUtf8,
            string? secretKeyHeader)
        {
            var payloadSha256 = Sha256Hex(rawBodyUtf8);
            if (!string.Equals(secretKeyHeader, IpnSecret, StringComparison.Ordinal))
            {
                return PaymentWebhookAuthResult.Rejected(payloadSha256);
            }

            try
            {
                using var document = JsonDocument.Parse(rawBodyUtf8.ToArray());
                var root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object ||
                    !TryGetRequiredString(root, "notification_type", out var notificationType) ||
                    !root.TryGetProperty("order", out var order) ||
                    order.ValueKind != JsonValueKind.Object ||
                    !root.TryGetProperty("transaction", out var transaction) ||
                    transaction.ValueKind != JsonValueKind.Object ||
                    !TryGetRequiredString(order, "order_invoice_number", out var orderInvoiceNumber) ||
                    !TryGetRequiredString(order, "order_amount", out var orderAmount) ||
                    !TryGetRequiredString(order, "order_currency", out var orderCurrency) ||
                    !TryGetRequiredString(order, "order_status", out var orderStatus) ||
                    !TryGetRequiredString(transaction, "transaction_id", out var transactionId) ||
                    !TryGetRequiredString(transaction, "transaction_status", out var transactionStatus) ||
                    !TryGetRequiredString(transaction, "transaction_amount", out var transactionAmount) ||
                    !TryGetRequiredString(transaction, "transaction_currency", out var transactionCurrency))
                {
                    return PaymentWebhookAuthResult.Malformed(payloadSha256);
                }

                var notificationId = $"{notificationType}:{orderInvoiceNumber}:{transactionId}";
                return PaymentWebhookAuthResult.Authenticated(
                    payloadSha256,
                    new SepayIpnRequest(
                        notificationId,
                        notificationType,
                        new SepayIpnOrderDto(orderInvoiceNumber, orderAmount, orderCurrency, orderStatus),
                        new SepayIpnTransactionDto(transactionId, transactionStatus, transactionAmount, transactionCurrency)));
            }
            catch (JsonException)
            {
                return PaymentWebhookAuthResult.Malformed(payloadSha256);
            }
        }

        public Task<PaymentProviderOrderLookupResult> LookupOrderAsync(
            string providerOrderRef,
            CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            lock (_gate)
            {
                _lookupCalls.Add(providerOrderRef);
            }

            var handler = LookupHandler;
            return Task.FromResult(handler is null ? PendingLookup(providerOrderRef) : handler(providerOrderRef));
        }

        private static bool TryGetRequiredString(JsonElement parent, string propertyName, out string value)
        {
            value = string.Empty;
            if (!parent.TryGetProperty(propertyName, out var element) ||
                element.ValueKind != JsonValueKind.String)
            {
                return false;
            }

            var text = element.GetString();
            if (string.IsNullOrWhiteSpace(text))
            {
                return false;
            }

            value = text;
            return true;
        }
    }
}
