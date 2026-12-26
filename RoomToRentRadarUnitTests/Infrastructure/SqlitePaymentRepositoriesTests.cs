using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using RoomToRentRadar.Datastore.Sqlite;
using RoomToRentRadar.Datastore.Sqlite.Repositories;
using RoomToRentRadar.Datastore.Sqlite.Transactions;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadar.Ports.Outbound.Transactions;
using RoomToRentRadarUnitTests.TestInfrastructure;

namespace RoomToRentRadarUnitTests.Infrastructure;

[TestFixture]
public class SqlitePaymentRepositoriesTests
{
    private static readonly DateTime FixedNow = new(2026, 12, 10, 9, 0, 0, DateTimeKind.Utc);

    private static int _sequence;

    private InMemorySqliteTestDatabase _db = null!;
    private SqlitePaymentOrderRepository _orders = null!;
    private SqlitePaymentWebhookEventRepository _webhooks = null!;

    [SetUp]
    public void SetUp()
    {
        _db = new InMemorySqliteTestDatabase();
        _orders = new SqlitePaymentOrderRepository(_db.DbContext);
        _webhooks = new SqlitePaymentWebhookEventRepository(_db.DbContext);

        SeedUser("payer-1");
        SeedUser("payer-2");
        SeedUser("payer-3");
        SeedUser("landlord-1", role: "Landlord");
        SeedUser("landlord-2", role: "Landlord");
    }

    [TearDown]
    public void TearDown() => _db.Dispose();


    [Test]
    public async Task ConcurrentCreates_SameRoom_ExactlyOneSucceeds_LoserGetsRoomDepositInProgress()
    {
        SeedRoom("room-shared", "landlord-1");
        var unitOfWork = new SqliteUnitOfWork(_db.DbContext);
        var first = NewOrder("payer-1", "room-shared", "key-payer-1");
        var second = NewOrder("payer-2", "room-shared", "key-payer-2");

        var outcomes = await Task.WhenAll(
            TryCreateAsync(unitOfWork, _orders, first),
            TryCreateAsync(unitOfWork, _orders, second));

        var failure = AssertSingleFailure(outcomes);
        Assert.That(failure.ErrorCode, Is.EqualTo(ProblemCodes.RoomDepositInProgress));
        Assert.That(await _orders.HasActiveOrderForRoomAsync("room-shared", excludePaymentOrderId: null), Is.True);
        Assert.That(_db.ExecuteScalar<long>("SELECT COUNT(1) FROM PaymentOrders;"), Is.EqualTo(1));
    }

    [Test]
    public async Task AddAsync_SecondActiveOrderForSameRoom_ThrowsRoomDepositInProgress()
    {
        SeedRoom("room-1", "landlord-1");
        await _orders.AddAsync(NewOrder("payer-1", "room-1", "key-1"));

        var second = NewOrder("payer-2", "room-1", "key-2");
        var exception = Assert.ThrowsAsync<PaymentConflictException>(async () => await _orders.AddAsync(second));

        Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.RoomDepositInProgress));
    }


    [Test]
    public async Task ConcurrentCreates_SamePayerDifferentRooms_ExactlyOneSucceeds_LoserGetsActivePaymentOrderExists()
    {
        SeedRoom("room-a", "landlord-1");
        SeedRoom("room-b", "landlord-1");
        var unitOfWork = new SqliteUnitOfWork(_db.DbContext);
        var first = NewOrder("payer-1", "room-a", "key-a");
        var second = NewOrder("payer-1", "room-b", "key-b");

        var outcomes = await Task.WhenAll(
            TryCreateAsync(unitOfWork, _orders, first),
            TryCreateAsync(unitOfWork, _orders, second));

        var failure = AssertSingleFailure(outcomes);
        Assert.That(failure.ErrorCode, Is.EqualTo(ProblemCodes.ActivePaymentOrderExists));
        Assert.That(await _orders.HasActiveOrderForPayerAsync("payer-1"), Is.True);
    }

    [Test]
    public async Task AddAsync_SecondActiveOrderForSamePayer_ThrowsActivePaymentOrderExists()
    {
        SeedRoom("room-a", "landlord-1");
        SeedRoom("room-b", "landlord-1");
        await _orders.AddAsync(NewOrder("payer-1", "room-a", "key-a"));

        var second = NewOrder("payer-1", "room-b", "key-b");
        var exception = Assert.ThrowsAsync<PaymentConflictException>(async () => await _orders.AddAsync(second));

        Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.ActivePaymentOrderExists));
    }


    [Test]
    public async Task AddAsync_DuplicatePayerIdempotencyKey_ThrowsPaymentIdempotencyConflict_AndReplayLookupReturnsOrder()
    {
        SeedRoom("room-1", "landlord-1");
        SeedRoom("room-2", "landlord-1");
        var original = NewOrder("payer-1", "room-1", "idem-key", createdAtUtc: FixedNow);
        await _orders.AddAsync(original);

        var replay = await _orders.GetByIdempotencyAsync("payer-1", "idem-key");
        Assert.That(replay, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(replay!.Id, Is.EqualTo(original.Id));
            Assert.That(replay.Attempts, Has.Count.EqualTo(1));
        });

        original.Cancel(FixedNow.AddMinutes(1));
        await _orders.UpdateAsync(original);

        var conflicting = NewOrder("payer-1", "room-2", "idem-key", createdAtUtc: FixedNow.AddMinutes(2));
        var exception = Assert.ThrowsAsync<PaymentConflictException>(async () => await _orders.AddAsync(conflicting));

        Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.PaymentIdempotencyConflict));
    }

    [Test]
    public async Task AddAsync_AttemptProviderOrderRefCollision_TranslatesToPaymentInvalidState_AndRollsBackOrder()
    {
        SeedRoom("room-1", "landlord-1");
        SeedRoom("room-2", "landlord-1");
        var orderIdA = "aaaaaaaaaaaa00000000000000000001";
        var orderIdB = "aaaaaaaaaaaa00000000000000000002";
        var first = NewOrder("payer-1", "room-1", "key-1", id: orderIdA);
        await _orders.AddAsync(first);

        var colliding = NewOrder("payer-2", "room-2", "key-2", id: orderIdB);
        Assert.That(colliding.Attempts[0].ProviderOrderRef, Is.EqualTo(first.Attempts[0].ProviderOrderRef));

        var exception = Assert.ThrowsAsync<PaymentConflictException>(async () => await _orders.AddAsync(colliding));

        Assert.Multiple(() =>
        {
            Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.PaymentInvalidState));
            Assert.That(
                _db.ExecuteScalar<long>("SELECT COUNT(1) FROM PaymentOrders WHERE Id = @id;", ("@id", orderIdB)),
                Is.Zero,
                "The local transaction must roll back the order row when an attempt insert fails.");
        });
    }


    private void SeedUser(
        string id,
        string role = "Student",
        bool isLockedByAdmin = false,
        DateTime? lockoutEndUtc = null)
    {
        var nowText = FixedNow.ToString("O", CultureInfo.InvariantCulture);
        _db.ExecuteNonQuery(
            """
            INSERT INTO Users (
                Id, Email, NormalizedEmail, FullName, Role, AuthProvider, IsVerified, FailedLoginCount,
                LockoutEndUtc, CreatedAtUtc, UpdatedAtUtc, SelectedCampusId, PreferredLanguage, Version,
                IsLockedByAdmin
            ) VALUES (
                @id, @email, @normalizedEmail, @fullName, @role, 'Local', 1, 0,
                @lockoutEndUtc, @createdAtUtc, @updatedAtUtc, 'ICTU', 'en', 1,
                @isLockedByAdmin
            );
            """,
            ("@id", id),
            ("@email", id + "@ictu.edu.vn"),
            ("@normalizedEmail", id.ToUpperInvariant() + "@ICTU.EDU.VN"),
            ("@fullName", "Seed " + id),
            ("@role", role),
            ("@lockoutEndUtc", lockoutEndUtc.HasValue
                ? lockoutEndUtc.Value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)
                : (object?)null),
            ("@createdAtUtc", nowText),
            ("@updatedAtUtc", nowText),
            ("@isLockedByAdmin", isLockedByAdmin ? 1 : 0));
    }

    private void SeedRoom(string roomId, string landlordId)
    {
        var nowText = FixedNow.ToString("O", CultureInfo.InvariantCulture);
        _db.ExecuteNonQuery(
            """
            INSERT INTO Rooms (
                Id, LandlordId, Title, RoomType, MonthlyRentVnd, DepositVnd, AreaM2,
                AddressLine, Ward, District, Latitude, Longitude, Status,
                NeedsReReview, IsSafetyVerified, LastUpdatedAtUtc, CreatedAtUtc, Version
            ) VALUES (
                @id, @landlordId, @title, 'BoardingRoom', 2000000, 2000000, 20,
                '12 Z115', 'Quyết Thắng', 'TP. Thái Nguyên', 21.5855, 105.8070, 'Available',
                0, 0, @lastUpdatedAtUtc, @createdAtUtc, 1
            );
            """,
            ("@id", roomId),
            ("@landlordId", landlordId),
            ("@title", "Phòng trọ gần ICTU " + roomId),
            ("@lastUpdatedAtUtc", nowText),
            ("@createdAtUtc", nowText));
    }

    private static PaymentOrder NewOrder(
        string payerUserId,
        string roomId,
        string idempotencyKey,
        DateTime? createdAtUtc = null,
        string? id = null,
        PaymentProvider provider = PaymentProvider.SepayGateway)
    {
        var createdAt = createdAtUtc ?? FixedNow;
        return PaymentOrder.CreateRoomDeposit(
            id: id ?? NextOrderId(),
            payerUserId: payerUserId,
            roomId: roomId,
            amountVnd: 2_000_000,
            provider: provider,
            idempotencyKey: idempotencyKey,
            requestFingerprint: NextHex(64),
            firstAttemptId: NextHex(32),
            launchTokenHash: NextHex(64),
            launchTokenExpiresAtUtc: createdAt.AddMinutes(5),
            utcNow: createdAt);
    }

    private static string NextOrderId()
    {
        var sequence = Interlocked.Increment(ref _sequence);
        return sequence.ToString("x12", CultureInfo.InvariantCulture).PadLeft(12, '0') + new string('0', 20);
    }

    private static string NextHex(int length)
    {
        var sequence = Interlocked.Increment(ref _sequence);
        return sequence.ToString("x", CultureInfo.InvariantCulture).PadLeft(length, '0');
    }

    private static string NewAttemptId() => NextHex(32);

    private static string NewLaunchTokenHash() => NextHex(64);

    private static async Task<(PaymentOrder Order, PaymentConflictException? Failure)> TryCreateAsync(
        IUnitOfWork unitOfWork,
        IPaymentOrderRepository repository,
        PaymentOrder order)
    {
        try
        {
            await unitOfWork.ExecuteAsync(ct => repository.AddAsync(order, ct));
            return (order, null);
        }
        catch (PaymentConflictException exception)
        {
            return (order, exception);
        }
    }

    private static PaymentConflictException AssertSingleFailure(
        IEnumerable<(PaymentOrder Order, PaymentConflictException? Failure)> outcomes)
    {
        var failures = outcomes
            .Where(outcome => outcome.Failure is not null)
            .Select(outcome => outcome.Failure!)
            .ToList();

        Assert.That(failures, Has.Count.EqualTo(1), "Exactly one concurrent create must fail.");
        return failures[0];
    }


    [Test]
    public async Task AddAndReload_OrderWithOneAttempt_RoundTripsFields_AndNextAttemptUpdateAdvancesVersion()
    {
        SeedRoom("room-1", "landlord-1");
        var created = NewOrder("payer-1", "room-1", "key-roundtrip", createdAtUtc: FixedNow);
        await _orders.AddAsync(created);

        var loaded = await _orders.GetByIdAsync(created.Id);
        Assert.That(loaded, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(loaded!.Id, Is.EqualTo(created.Id));
            Assert.That(loaded.PayerUserId, Is.EqualTo("payer-1"));
            Assert.That(loaded.RoomId, Is.EqualTo("room-1"));
            Assert.That(loaded.PurposeType, Is.EqualTo(PaymentPurposeType.RoomDeposit));
            Assert.That(loaded.AmountVnd, Is.EqualTo(created.AmountVnd));
            Assert.That(loaded.Currency, Is.EqualTo(PaymentCurrency.VND));
            Assert.That(loaded.Provider, Is.EqualTo(PaymentProvider.SepayGateway));
            Assert.That(loaded.Status, Is.EqualTo(PaymentOrderStatus.Created));
            Assert.That(loaded.Version, Is.EqualTo(1));
            Assert.That(loaded.AttemptCount, Is.EqualTo(1));
            Assert.That(loaded.IdempotencyKey, Is.EqualTo("key-roundtrip"));
            Assert.That(loaded.RequestFingerprint, Is.EqualTo(created.RequestFingerprint));
            Assert.That(loaded.CreatedAtUtc, Is.EqualTo(FixedNow));
            Assert.That(loaded.UpdatedAtUtc, Is.EqualTo(FixedNow));
            Assert.That(loaded.ExpiresAtUtc, Is.EqualTo(FixedNow.AddMinutes(15)));
            Assert.That(loaded.Attempts, Has.Count.EqualTo(1));
        });

        var attempt = loaded!.Attempts[0];
        var expectedAttempt = created.Attempts[0];
        Assert.Multiple(() =>
        {
            Assert.That(attempt.Id, Is.EqualTo(expectedAttempt.Id));
            Assert.That(attempt.PaymentOrderId, Is.EqualTo(loaded.Id));
            Assert.That(attempt.AttemptNumber, Is.EqualTo(1));
            Assert.That(attempt.Provider, Is.EqualTo(PaymentProvider.SepayGateway));
            Assert.That(attempt.ProviderOrderRef, Is.EqualTo($"RTR-{loaded.Id[..12]}-A1"));
            Assert.That(attempt.Status, Is.EqualTo(PaymentAttemptStatus.Initiated));
            Assert.That(attempt.LaunchTokenHash, Is.EqualTo(expectedAttempt.LaunchTokenHash));
            Assert.That(attempt.LaunchTokenExpiresAtUtc, Is.EqualTo(expectedAttempt.LaunchTokenExpiresAtUtc));
            Assert.That(attempt.LaunchedAtUtc, Is.Null);
            Assert.That(attempt.CompletedAtUtc, Is.Null);
            Assert.That(attempt.FailureCode, Is.Null);
            Assert.That(attempt.CreatedAtUtc, Is.EqualTo(FixedNow));
        });

        var nextAttempt = loaded.CreateNextAttempt(
            NewAttemptId(), NewLaunchTokenHash(), FixedNow.AddMinutes(2), FixedNow.AddMinutes(1));
        await _orders.UpdateAsync(loaded);

        var reloaded = await _orders.GetByIdAsync(created.Id);
        Assert.That(reloaded, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(reloaded!.AttemptCount, Is.EqualTo(2));
            Assert.That(reloaded.Version, Is.EqualTo(2));
            Assert.That(reloaded.Status, Is.EqualTo(PaymentOrderStatus.Pending));
            Assert.That(reloaded.UpdatedAtUtc, Is.EqualTo(FixedNow.AddMinutes(1)));
            Assert.That(reloaded.Attempts, Has.Count.EqualTo(2));
            Assert.That(reloaded.Attempts[1].Id, Is.EqualTo(nextAttempt.Id));
            Assert.That(reloaded.Attempts[1].AttemptNumber, Is.EqualTo(2));
            Assert.That(reloaded.Attempts[1].Status, Is.EqualTo(PaymentAttemptStatus.Initiated));
        });
    }

    [Test]
    public async Task UpdateAsync_StaleLoadedVersion_ThrowsConcurrencyConflict()
    {
        SeedRoom("room-1", "landlord-1");
        var order = NewOrder("payer-1", "room-1", "key-stale");
        await _orders.AddAsync(order);

        var first = await _orders.GetByIdAsync(order.Id);
        var second = await _orders.GetByIdAsync(order.Id);
        first!.Cancel(FixedNow.AddMinutes(1));
        await _orders.UpdateAsync(first);

        second!.Cancel(FixedNow.AddMinutes(2));
        Assert.ThrowsAsync<ConcurrencyConflictException>(async () => await _orders.UpdateAsync(second));

        var reloaded = await _orders.GetByIdAsync(order.Id);
        Assert.Multiple(() =>
        {
            Assert.That(reloaded, Is.Not.Null);
            Assert.That(reloaded!.Status, Is.EqualTo(PaymentOrderStatus.Cancelled));
            Assert.That(reloaded.Version, Is.EqualTo(2));
            Assert.That(reloaded.CancelledAtUtc, Is.EqualTo(FixedNow.AddMinutes(1)));
        });
    }


    [Test]
    public async Task UpdateAttemptOnlyAsync_FirstAttemptTerminalFailure_KeepsOrderActiveAndHoldUnchanged()
    {
        SeedRoom("room-1", "landlord-1");
        var order = NewOrder("payer-1", "room-1", "key-attempt-failure", createdAtUtc: FixedNow);
        await _orders.AddAsync(order);
        var loaded = await _orders.GetByIdAsync(order.Id);
        loaded!.CreateNextAttempt(NewAttemptId(), NewLaunchTokenHash(), FixedNow.AddMinutes(3), FixedNow.AddMinutes(1));
        await _orders.UpdateAsync(loaded);

        var beforeFailure = await _orders.GetByIdAsync(order.Id);
        var versionBefore = beforeFailure!.Version;
        var expiresAtBefore = beforeFailure.ExpiresAtUtc;
        var firstAttempt = beforeFailure.Attempts[0];
        var secondAttemptBefore = beforeFailure.Attempts[1];

        var failureAt = FixedNow.AddMinutes(2);
        beforeFailure.RecordAttemptTerminalFailure(firstAttempt.Id, "DECLINED", failureAt);
        Assert.That(beforeFailure.Version, Is.EqualTo(versionBefore));
        await _orders.UpdateAttemptOnlyAsync(beforeFailure.Id, firstAttempt);

        var reloaded = await _orders.GetByIdAsync(order.Id);
        Assert.That(reloaded, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(reloaded!.Status, Is.EqualTo(PaymentOrderStatus.Pending));
            Assert.That(reloaded.Version, Is.EqualTo(versionBefore));
            Assert.That(reloaded.UpdatedAtUtc, Is.EqualTo(FixedNow.AddMinutes(1)));
            Assert.That(reloaded.ExpiresAtUtc, Is.EqualTo(expiresAtBefore));
            Assert.That(reloaded.CancelledAtUtc, Is.Null);
            Assert.That(reloaded.ExpiredAtUtc, Is.Null);
            Assert.That(reloaded.FailedAtUtc, Is.Null);
            Assert.That(reloaded.SucceededAtUtc, Is.Null);
            Assert.That(reloaded.Attempts, Has.Count.EqualTo(2));
        });

        var firstAfter = reloaded!.Attempts[0];
        Assert.Multiple(() =>
        {
            Assert.That(firstAfter.Status, Is.EqualTo(PaymentAttemptStatus.Failed));
            Assert.That(firstAfter.FailureCode, Is.EqualTo("DECLINED"));
            Assert.That(firstAfter.CompletedAtUtc, Is.EqualTo(failureAt));
        });

        var secondAfter = reloaded.Attempts[1];
        Assert.Multiple(() =>
        {
            Assert.That(secondAfter.Id, Is.EqualTo(secondAttemptBefore.Id));
            Assert.That(secondAfter.Status, Is.EqualTo(PaymentAttemptStatus.Initiated));
            Assert.That(secondAfter.FailureCode, Is.Null);
            Assert.That(secondAfter.CompletedAtUtc, Is.Null);
            Assert.That(secondAfter.LaunchedAtUtc, Is.Null);
        });
    }


    private static PaymentWebhookEvent NewAcceptedWebhook(
        string id,
        string providerEventKey,
        string paymentOrderId,
        string paymentAttemptId,
        DateTime receivedAtUtc,
        PaymentWebhookProcessingStatus processingStatus = PaymentWebhookProcessingStatus.Applied,
        string? providerTransactionRef = null) =>
        PaymentWebhookEvent.CreateAccepted(
            id: id,
            provider: PaymentProvider.SepayGateway,
            providerEventKey: providerEventKey,
            payloadSha256: NextHex(64),
            paymentOrderId: paymentOrderId,
            paymentAttemptId: paymentAttemptId,
            processingStatus: processingStatus,
            providerNotificationType: "payment.success",
            providerOrderInvoiceNumber: "RTR-INV",
            providerTransactionRef: providerTransactionRef,
            providerOrderStatus: "CAPTURED",
            providerTransactionStatus: "SUCCESS",
            reportedAmountRaw: "2000000",
            reportedCurrency: "VND",
            noteCode: null,
            receivedAtUtc: receivedAtUtc,
            processedAtUtc: receivedAtUtc.AddMinutes(1));

    [Test]
    public async Task WebhookEvents_AcceptedDuplicateReturnsFalse_RejectedRowsAppend_AndReadsAreOrdered()
    {
        SeedRoom("room-1", "landlord-1");
        var order = NewOrder("payer-1", "room-1", "key-webhook", createdAtUtc: FixedNow);
        await _orders.AddAsync(order);
        var loaded = await _orders.GetByIdAsync(order.Id);
        var attempt = loaded!.Attempts[0];

        var accepted = NewAcceptedWebhook(
            NextHex(32), "evt-accepted-1", order.Id, attempt.Id, FixedNow.AddMinutes(1),
            providerTransactionRef: "TX-1");
        Assert.That(await _webhooks.TryAppendAsync(accepted), Is.True);

        var duplicate = NewAcceptedWebhook(
            NextHex(32), "evt-accepted-1", order.Id, attempt.Id, FixedNow.AddMinutes(3));
        Assert.That(await _webhooks.TryAppendAsync(duplicate), Is.False);

        var rejected1 = PaymentWebhookEvent.CreateRejectedAuth(
            NextHex(32), PaymentProvider.SepayGateway, NextHex(64), FixedNow.AddMinutes(4));
        var rejected2 = PaymentWebhookEvent.CreateRejectedAuth(
            NextHex(32), PaymentProvider.SepayGateway, NextHex(64), FixedNow.AddMinutes(5));
        Assert.That(await _webhooks.TryAppendAsync(rejected1), Is.True);
        Assert.That(await _webhooks.TryAppendAsync(rejected2), Is.True);
        Assert.That(
            _db.ExecuteScalar<long>("SELECT COUNT(1) FROM PaymentWebhookEvents WHERE AuthenticationResult = 'Rejected';"),
            Is.EqualTo(2));

        var byKey = await _webhooks.GetByProviderEventKeyAsync(PaymentProvider.SepayGateway, "evt-accepted-1");
        Assert.That(byKey, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(byKey!.Id, Is.EqualTo(accepted.Id));
            Assert.That(byKey.ProviderEventKey, Is.EqualTo("evt-accepted-1"));
            Assert.That(byKey.PaymentOrderId, Is.EqualTo(order.Id));
            Assert.That(byKey.PaymentAttemptId, Is.EqualTo(attempt.Id));
            Assert.That(byKey.AuthenticationResult, Is.EqualTo(PaymentWebhookAuthenticationResult.Accepted));
            Assert.That(byKey.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.Applied));
            Assert.That(byKey.PayloadSha256, Is.EqualTo(accepted.PayloadSha256));
            Assert.That(byKey.ProviderNotificationType, Is.EqualTo("payment.success"));
            Assert.That(byKey.ProviderOrderInvoiceNumber, Is.EqualTo("RTR-INV"));
            Assert.That(byKey.ProviderTransactionRef, Is.EqualTo("TX-1"));
            Assert.That(byKey.ProviderOrderStatus, Is.EqualTo("CAPTURED"));
            Assert.That(byKey.ProviderTransactionStatus, Is.EqualTo("SUCCESS"));
            Assert.That(byKey.ReportedAmountRaw, Is.EqualTo("2000000"));
            Assert.That(byKey.ReportedCurrency, Is.EqualTo("VND"));
            Assert.That(byKey.ReceivedAtUtc, Is.EqualTo(FixedNow.AddMinutes(1)));
            Assert.That(byKey.ProcessedAtUtc, Is.EqualTo(FixedNow.AddMinutes(2)));
        });
        Assert.That(await _webhooks.GetByProviderEventKeyAsync(PaymentProvider.Mock, "evt-accepted-1"), Is.Null);
        Assert.That(await _webhooks.GetByProviderEventKeyAsync(PaymentProvider.SepayGateway, "evt-missing"), Is.Null);

        var tieHigh = NewAcceptedWebhook(
            "cccccccccccc00000000000000000002", "evt-tie-high", order.Id, attempt.Id,
            FixedNow.AddMinutes(5), PaymentWebhookProcessingStatus.Received);
        var tieLow = NewAcceptedWebhook(
            "cccccccccccc00000000000000000001", "evt-tie-low", order.Id, attempt.Id,
            FixedNow.AddMinutes(5), PaymentWebhookProcessingStatus.Received);
        Assert.That(await _webhooks.TryAppendAsync(tieHigh), Is.True);
        Assert.That(await _webhooks.TryAppendAsync(tieLow), Is.True);

        var byOrder = await _webhooks.ListByOrderIdAsync(order.Id);
        Assert.That(
            byOrder.Select(webhookEvent => webhookEvent.Id),
            Is.EqualTo(new[] { accepted.Id, tieLow.Id, tieHigh.Id }));
    }


    [Test]
    public async Task PayerReads_GetOwnedIsScoped_AndListByPayerIsNewestFirstPagedWithTotal()
    {
        SeedRoom("room-1", "landlord-1");
        SeedRoom("room-2", "landlord-1");
        SeedRoom("room-3", "landlord-1");

        var oldest = NewOrder("payer-1", "room-1", "key-oldest", createdAtUtc: FixedNow);
        await _orders.AddAsync(oldest);
        oldest.Cancel(FixedNow.AddMinutes(1));
        await _orders.UpdateAsync(oldest);

        var middle = NewOrder("payer-1", "room-2", "key-middle", createdAtUtc: FixedNow.AddMinutes(2));
        await _orders.AddAsync(middle);
        middle.Cancel(FixedNow.AddMinutes(3));
        await _orders.UpdateAsync(middle);

        var newest = NewOrder("payer-1", "room-3", "key-newest", createdAtUtc: FixedNow.AddMinutes(4));
        await _orders.AddAsync(newest);

        Assert.That(await _orders.GetOwnedByIdAsync(newest.Id, "payer-2"), Is.Null,
            "Anti-IDOR: another payer's order behaves like a missing one.");
        var owned = await _orders.GetOwnedByIdAsync(newest.Id, "payer-1");
        Assert.That(owned, Is.Not.Null);
        Assert.That(owned!.Id, Is.EqualTo(newest.Id));

        var page1 = await _orders.ListByPayerAsync("payer-1", pageNumber: 1, pageSize: 2);
        Assert.Multiple(() =>
        {
            Assert.That(page1.TotalCount, Is.EqualTo(3));
            Assert.That(page1.PageNumber, Is.EqualTo(1));
            Assert.That(page1.PageSize, Is.EqualTo(2));
            Assert.That(page1.TotalPages, Is.EqualTo(2));
            Assert.That(page1.HasNextPage, Is.True);
            Assert.That(page1.HasPreviousPage, Is.False);
            Assert.That(page1.Items.Select(item => item.PaymentOrderId), Is.EqualTo(new[] { newest.Id, middle.Id }));
            Assert.That(page1.Items[0].RoomId, Is.EqualTo("room-3"));
            Assert.That(page1.Items[0].PurposeType, Is.EqualTo(PaymentPurposeType.RoomDeposit));
            Assert.That(page1.Items[0].AmountVnd, Is.EqualTo(newest.AmountVnd));
            Assert.That(page1.Items[0].Currency, Is.EqualTo(PaymentCurrency.VND));
            Assert.That(page1.Items[0].Provider, Is.EqualTo(PaymentProvider.SepayGateway));
            Assert.That(page1.Items[0].Status, Is.EqualTo(PaymentOrderStatus.Created));
            Assert.That(page1.Items[0].CreatedAtUtc, Is.EqualTo(newest.CreatedAtUtc));
            Assert.That(page1.Items[0].ExpiresAtUtc, Is.EqualTo(newest.ExpiresAtUtc));
            Assert.That(page1.Items[0].SucceededAtUtc, Is.Null);
        });

        var page2 = await _orders.ListByPayerAsync("payer-1", pageNumber: 2, pageSize: 2);
        Assert.Multiple(() =>
        {
            Assert.That(page2.TotalCount, Is.EqualTo(3));
            Assert.That(page2.HasNextPage, Is.False);
            Assert.That(page2.HasPreviousPage, Is.True);
            Assert.That(page2.Items.Select(item => item.PaymentOrderId), Is.EqualTo(new[] { oldest.Id }));
            Assert.That(page2.Items[0].Status, Is.EqualTo(PaymentOrderStatus.Cancelled));
            Assert.That(page2.Items[0].SucceededAtUtc, Is.Null);
        });

        var empty = await _orders.ListByPayerAsync("payer-3", pageNumber: 1, pageSize: 10);
        Assert.Multiple(() =>
        {
            Assert.That(empty.TotalCount, Is.Zero);
            Assert.That(empty.Items, Is.Empty);
        });
    }

    [Test]
    public async Task ListLandlordReceipts_ReturnsOnlySucceededOrdersForCallersRooms_WithRoomTitle()
    {
        SeedRoom("room-1", "landlord-1");
        SeedRoom("room-2", "landlord-2");
        SeedRoom("room-3", "landlord-1");

        var succeeded = NewOrder("payer-1", "room-1", "key-succeeded", createdAtUtc: FixedNow);
        await _orders.AddAsync(succeeded);
        var loadedSucceeded = await _orders.GetByIdAsync(succeeded.Id);
        loadedSucceeded!.ApplyVerifiedSuccess(
            loadedSucceeded.Attempts[0].Id, "TX-SUCCESS-1", "INTERNAL-1", FixedNow.AddMinutes(2));
        await _orders.UpdateAsync(loadedSucceeded);

        var otherLandlord = NewOrder("payer-2", "room-2", "key-other-landlord", createdAtUtc: FixedNow);
        await _orders.AddAsync(otherLandlord);
        var loadedOther = await _orders.GetByIdAsync(otherLandlord.Id);
        loadedOther!.ApplyVerifiedSuccess(
            loadedOther.Attempts[0].Id, "TX-SUCCESS-2", null, FixedNow.AddMinutes(3));
        await _orders.UpdateAsync(loadedOther);

        var activeOrder = NewOrder("payer-3", "room-3", "key-active", createdAtUtc: FixedNow);
        await _orders.AddAsync(activeOrder);

        var receipts = await _orders.ListLandlordReceiptsAsync("landlord-1", pageNumber: 1, pageSize: 10);
        Assert.Multiple(() =>
        {
            Assert.That(receipts.TotalCount, Is.EqualTo(1));
            Assert.That(receipts.Items, Has.Count.EqualTo(1));
            Assert.That(receipts.Items[0].PaymentOrderId, Is.EqualTo(succeeded.Id));
            Assert.That(receipts.Items[0].RoomId, Is.EqualTo("room-1"));
            Assert.That(receipts.Items[0].RoomTitle, Is.EqualTo("Phòng trọ gần ICTU room-1"));
            Assert.That(receipts.Items[0].AmountVnd, Is.EqualTo(succeeded.AmountVnd));
            Assert.That(receipts.Items[0].Currency, Is.EqualTo(PaymentCurrency.VND));
            Assert.That(receipts.Items[0].SucceededAtUtc, Is.EqualTo(FixedNow.AddMinutes(2)));
        });

        var otherReceipts = await _orders.ListLandlordReceiptsAsync("landlord-2", pageNumber: 1, pageSize: 10);
        Assert.Multiple(() =>
        {
            Assert.That(otherReceipts.TotalCount, Is.EqualTo(1));
            Assert.That(otherReceipts.Items[0].PaymentOrderId, Is.EqualTo(otherLandlord.Id));
            Assert.That(otherReceipts.Items[0].RoomTitle, Is.EqualTo("Phòng trọ gần ICTU room-2"));
        });

        var unknown = await _orders.ListLandlordReceiptsAsync("landlord-missing", pageNumber: 1, pageSize: 10);
        Assert.Multiple(() =>
        {
            Assert.That(unknown.TotalCount, Is.Zero);
            Assert.That(unknown.Items, Is.Empty);
        });
    }

    [Test]
    public async Task ListAdmin_AppliesOptionalStatusFilter_AndPagesNewestFirst()
    {
        SeedRoom("room-1", "landlord-1");
        SeedRoom("room-2", "landlord-1");
        SeedRoom("room-3", "landlord-1");

        var active = NewOrder("payer-1", "room-1", "key-admin-1", createdAtUtc: FixedNow.AddMinutes(3));
        await _orders.AddAsync(active);

        var cancelled = NewOrder("payer-2", "room-2", "key-admin-2", createdAtUtc: FixedNow.AddMinutes(2));
        await _orders.AddAsync(cancelled);
        cancelled.Cancel(FixedNow.AddMinutes(4));
        await _orders.UpdateAsync(cancelled);

        var succeeded = NewOrder("payer-3", "room-3", "key-admin-3", createdAtUtc: FixedNow.AddMinutes(1));
        await _orders.AddAsync(succeeded);
        var loadedSucceeded = await _orders.GetByIdAsync(succeeded.Id);
        loadedSucceeded!.ApplyVerifiedSuccess(
            loadedSucceeded.Attempts[0].Id, "TX-ADMIN-1", null, FixedNow.AddMinutes(5));
        await _orders.UpdateAsync(loadedSucceeded);

        var firstPage = await _orders.ListAdminAsync(status: null, pageNumber: 1, pageSize: 2);
        Assert.Multiple(() =>
        {
            Assert.That(firstPage.TotalCount, Is.EqualTo(3));
            Assert.That(firstPage.PageNumber, Is.EqualTo(1));
            Assert.That(firstPage.PageSize, Is.EqualTo(2));
            Assert.That(firstPage.TotalPages, Is.EqualTo(2));
            Assert.That(firstPage.HasNextPage, Is.True);
            Assert.That(firstPage.Items.Select(item => item.PaymentOrderId), Is.EqualTo(new[] { active.Id, cancelled.Id }));
            Assert.That(firstPage.Items[0].PayerUserId, Is.EqualTo("payer-1"));
            Assert.That(firstPage.Items[0].RoomId, Is.EqualTo("room-1"));
            Assert.That(firstPage.Items[0].PurposeType, Is.EqualTo(PaymentPurposeType.RoomDeposit));
            Assert.That(firstPage.Items[0].AmountVnd, Is.EqualTo(active.AmountVnd));
            Assert.That(firstPage.Items[0].Currency, Is.EqualTo(PaymentCurrency.VND));
            Assert.That(firstPage.Items[0].Provider, Is.EqualTo(PaymentProvider.SepayGateway));
            Assert.That(firstPage.Items[0].Status, Is.EqualTo(PaymentOrderStatus.Created));
            Assert.That(firstPage.Items[0].AttemptCount, Is.EqualTo(1));
            Assert.That(firstPage.Items[0].CreatedAtUtc, Is.EqualTo(active.CreatedAtUtc));
            Assert.That(firstPage.Items[0].ExpiresAtUtc, Is.EqualTo(active.ExpiresAtUtc));
            Assert.That(firstPage.Items[0].SucceededAtUtc, Is.Null);
            Assert.That(firstPage.Items[0].ReviewReasonCode, Is.Null);
            Assert.That(firstPage.Items[1].Status, Is.EqualTo(PaymentOrderStatus.Cancelled));
        });

        var secondPage = await _orders.ListAdminAsync(status: null, pageNumber: 2, pageSize: 2);
        Assert.Multiple(() =>
        {
            Assert.That(secondPage.TotalCount, Is.EqualTo(3));
            Assert.That(secondPage.HasNextPage, Is.False);
            Assert.That(secondPage.Items, Has.Count.EqualTo(1));
            Assert.That(secondPage.Items[0].PaymentOrderId, Is.EqualTo(succeeded.Id));
            Assert.That(secondPage.Items[0].Status, Is.EqualTo(PaymentOrderStatus.Succeeded));
            Assert.That(secondPage.Items[0].SucceededAtUtc, Is.EqualTo(FixedNow.AddMinutes(5)));
        });

        var cancelledOnly = await _orders.ListAdminAsync(PaymentOrderStatus.Cancelled, pageNumber: 1, pageSize: 10);
        Assert.Multiple(() =>
        {
            Assert.That(cancelledOnly.TotalCount, Is.EqualTo(1));
            Assert.That(cancelledOnly.Items, Has.Count.EqualTo(1));
            Assert.That(cancelledOnly.Items[0].PaymentOrderId, Is.EqualTo(cancelled.Id));
            Assert.That(cancelledOnly.Items[0].PayerUserId, Is.EqualTo("payer-2"));
            Assert.That(cancelledOnly.Items[0].Status, Is.EqualTo(PaymentOrderStatus.Cancelled));
        });

        var nonePending = await _orders.ListAdminAsync(PaymentOrderStatus.Pending, pageNumber: 1, pageSize: 10);
        Assert.Multiple(() =>
        {
            Assert.That(nonePending.TotalCount, Is.Zero);
            Assert.That(nonePending.Items, Is.Empty);
        });
    }

    [Test]
    public async Task ListActive_OrdersByExpiresAtAscending_ExcludesTerminalStatuses_AndRespectsCap()
    {
        SeedRoom("room-1", "landlord-1");
        SeedRoom("room-2", "landlord-1");
        SeedRoom("room-3", "landlord-1");
        SeedRoom("room-4", "landlord-1");

        var cancelled = NewOrder("payer-1", "room-4", "key-active-cancelled", createdAtUtc: FixedNow.AddMinutes(-20));
        await _orders.AddAsync(cancelled);
        cancelled.Cancel(FixedNow.AddMinutes(-19));
        await _orders.UpdateAsync(cancelled);

        var activeFirst = NewOrder("payer-2", "room-2", "key-active-1", createdAtUtc: FixedNow);
        await _orders.AddAsync(activeFirst);
        var activeSecond = NewOrder("payer-3", "room-3", "key-active-2", createdAtUtc: FixedNow.AddMinutes(2));
        await _orders.AddAsync(activeSecond);
        var activeThird = NewOrder("payer-1", "room-1", "key-active-3", createdAtUtc: FixedNow.AddMinutes(5));
        await _orders.AddAsync(activeThird);

        var capped = await _orders.ListActiveAsync(maxCount: 2);
        Assert.Multiple(() =>
        {
            Assert.That(capped.Select(order => order.Id), Is.EqualTo(new[] { activeFirst.Id, activeSecond.Id }));
            Assert.That(capped.All(order => order.Attempts.Count == 1), Is.True);
            Assert.That(capped[0].ExpiresAtUtc, Is.EqualTo(FixedNow.AddMinutes(15)));
            Assert.That(capped[1].ExpiresAtUtc, Is.EqualTo(FixedNow.AddMinutes(17)));
        });

        var allActive = await _orders.ListActiveAsync(maxCount: 10);
        Assert.Multiple(() =>
        {
            Assert.That(
                allActive.Select(order => order.Id),
                Is.EqualTo(new[] { activeFirst.Id, activeSecond.Id, activeThird.Id }));
            Assert.That(allActive.Select(order => order.Status), Is.All.EqualTo(PaymentOrderStatus.Created));
            Assert.That(allActive.Select(order => order.Id), Does.Not.Contain(cancelled.Id));
        });

        Assert.That(await _orders.ListActiveAsync(maxCount: 0), Is.Empty);

        var afterFirst = await _orders.ListActiveAsync(
            maxCount: 2,
            after: new PaymentReconciliationCursor(activeFirst.ExpiresAtUtc, activeFirst.Id));
        Assert.That(afterFirst.Select(order => order.Id), Is.EqualTo(new[] { activeSecond.Id, activeThird.Id }));

        var afterLast = await _orders.ListActiveAsync(
            maxCount: 2,
            after: new PaymentReconciliationCursor(activeThird.ExpiresAtUtc, activeThird.Id));
        Assert.That(afterLast, Is.Empty);
    }

    [Test]
    public async Task ListActive_CursorAtSharedExpiry_UsesOrderIdAsTieBreaker()
    {
        SeedUser("payer-4");
        SeedRoom("room-tie-1", "landlord-1");
        SeedRoom("room-tie-2", "landlord-1");
        var first = NewOrder(
            "payer-1",
            "room-tie-1",
            "key-tie-1",
            createdAtUtc: FixedNow,
            id: "aaaaaaaaaaaa00000000000000000001");
        var second = NewOrder(
            "payer-4",
            "room-tie-2",
            "key-tie-2",
            createdAtUtc: FixedNow,
            id: "bbbbbbbbbbbb00000000000000000002");
        await _orders.AddAsync(first);
        await _orders.AddAsync(second);

        var remaining = await _orders.ListActiveAsync(
            maxCount: 10,
            after: new PaymentReconciliationCursor(first.ExpiresAtUtc, first.Id));

        Assert.That(remaining.Select(order => order.Id), Is.EqualTo(new[] { second.Id }));
    }

    [Test]
    public async Task ListActive_WithProviderFilter_ReturnsOnlyOrdersOfThatProvider()
    {
        SeedRoom("room-provider-sepay", "landlord-1");
        SeedRoom("room-provider-mock", "landlord-1");
        SeedRoom("room-provider-succeeded", "landlord-2");
        var sepayActive = NewOrder(
            "payer-1",
            "room-provider-sepay",
            "key-provider-sepay",
            createdAtUtc: FixedNow,
            provider: PaymentProvider.SepayGateway);
        var mockActive = NewOrder(
            "payer-2",
            "room-provider-mock",
            "key-provider-mock",
            createdAtUtc: FixedNow.AddMinutes(1),
            provider: PaymentProvider.Mock);
        var sepaySucceeded = NewOrder(
            "payer-3",
            "room-provider-succeeded",
            "key-provider-succeeded",
            createdAtUtc: FixedNow.AddMinutes(2),
            provider: PaymentProvider.SepayGateway);
        await _orders.AddAsync(sepayActive);
        await _orders.AddAsync(mockActive);
        await _orders.AddAsync(sepaySucceeded);
        var loadedSucceeded = await _orders.GetByIdAsync(sepaySucceeded.Id);
        loadedSucceeded!.ApplyVerifiedSuccess(
            loadedSucceeded.Attempts[0].Id,
            "TX-PROVIDER-SUCCEEDED",
            providerInternalOrderId: null,
            FixedNow.AddMinutes(3));
        await _orders.UpdateAsync(loadedSucceeded);

        var sepayOnly = await _orders.ListActiveAsync(
            maxCount: 10,
            provider: PaymentProvider.SepayGateway);
        var mockOnly = await _orders.ListActiveAsync(
            maxCount: 10,
            provider: PaymentProvider.Mock);
        var allProviders = await _orders.ListActiveAsync(maxCount: 10);

        Assert.Multiple(() =>
        {
            Assert.That(sepayOnly.Select(order => order.Id), Is.EqualTo(new[] { sepayActive.Id }));
            Assert.That(mockOnly.Select(order => order.Id), Is.EqualTo(new[] { mockActive.Id }));
            Assert.That(
                allProviders.Select(order => order.Id),
                Is.EqualTo(new[] { sepayActive.Id, mockActive.Id }));
        });
    }

    [Test]
    public async Task ReferenceLookups_ResolveOrder_ByLaunchTokenProviderOrderRefAndTransactionRef()
    {
        SeedRoom("room-1", "landlord-1");
        var order = NewOrder("payer-1", "room-1", "key-lookup", createdAtUtc: FixedNow);
        await _orders.AddAsync(order);

        var byToken = await _orders.GetByLaunchTokenHashAsync(order.Attempts[0].LaunchTokenHash!);
        var byProviderOrderRef = await _orders.GetByProviderOrderRefAsync(order.Attempts[0].ProviderOrderRef);
        Assert.Multiple(() =>
        {
            Assert.That(byToken, Is.Not.Null);
            Assert.That(byToken!.Id, Is.EqualTo(order.Id));
            Assert.That(byProviderOrderRef, Is.Not.Null);
            Assert.That(byProviderOrderRef!.Id, Is.EqualTo(order.Id));
        });

        Assert.That(await _orders.GetByLaunchTokenHashAsync(NextHex(64)), Is.Null);
        Assert.That(await _orders.GetByProviderOrderRefAsync("RTR-ffffffffffff-A1"), Is.Null);
        Assert.That(await _orders.GetByProviderTransactionRefAsync("TX-unknown"), Is.Null);

        var loaded = await _orders.GetByIdAsync(order.Id);
        loaded!.ApplyVerifiedSuccess(
            loaded.Attempts[0].Id, "TX-LOOKUP-1", "INTERNAL-LOOKUP", FixedNow.AddMinutes(1));
        await _orders.UpdateAsync(loaded);

        var byTransaction = await _orders.GetByProviderTransactionRefAsync("TX-LOOKUP-1");
        Assert.That(byTransaction, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(byTransaction!.Id, Is.EqualTo(order.Id));
            Assert.That(byTransaction.Status, Is.EqualTo(PaymentOrderStatus.Succeeded));
            Assert.That(byTransaction.Attempts[0].ProviderTransactionRef, Is.EqualTo("TX-LOOKUP-1"));
            Assert.That(byTransaction.Attempts[0].ProviderInternalOrderId, Is.EqualTo("INTERNAL-LOOKUP"));
        });
    }

    [Test]
    public async Task HasActiveOrderQueries_RespectExcludeIdAndTerminalStatuses()
    {
        SeedRoom("room-1", "landlord-1");
        SeedRoom("room-2", "landlord-1");
        var active = NewOrder("payer-1", "room-1", "key-hold", createdAtUtc: FixedNow);
        await _orders.AddAsync(active);

        Assert.That(await _orders.HasActiveOrderForRoomAsync("room-1", excludePaymentOrderId: null), Is.True);
        Assert.That(await _orders.HasActiveOrderForRoomAsync("room-1", excludePaymentOrderId: active.Id), Is.False);
        Assert.That(await _orders.HasActiveOrderForRoomAsync("room-2", excludePaymentOrderId: null), Is.False);
        Assert.That(await _orders.HasActiveOrderForPayerAsync("payer-1"), Is.True);
        Assert.That(await _orders.HasActiveOrderForPayerAsync("payer-2"), Is.False);

        var loaded = await _orders.GetByIdAsync(active.Id);
        loaded!.Cancel(FixedNow.AddMinutes(1));
        await _orders.UpdateAsync(loaded);

        Assert.That(await _orders.HasActiveOrderForRoomAsync("room-1", excludePaymentOrderId: null), Is.False);
        Assert.That(await _orders.HasActiveOrderForPayerAsync("payer-1"), Is.False);
    }


    [Test]
    public async Task AdminRecipients_ListActiveAdminUserIds_ExcludesNonAdminsLockedAndFutureLockouts()
    {
        SeedUser("admin-active", role: "Admin");
        SeedUser("admin-other-active", role: "Admin");
        SeedUser("admin-locked", role: "Admin", isLockedByAdmin: true);
        SeedUser("admin-lockout-future", role: "Admin", lockoutEndUtc: FixedNow.AddMinutes(1));
        SeedUser("admin-lockout-past", role: "Admin", lockoutEndUtc: FixedNow.AddMinutes(-1));
        SeedUser("admin-lockout-now", role: "Admin", lockoutEndUtc: FixedNow);
        SeedUser("student-admin-like", role: "Student");
        SeedUser("landlord-admin-like", role: "Landlord");

        var clock = Substitute.For<IClock>();
        clock.UtcNow.Returns(FixedNow);
        var repository = new SqlitePaymentAdminRecipientRepository(_db.DbContext, clock);

        var recipients = await repository.ListActiveAdminUserIdsAsync();

        Assert.That(
            recipients,
            Is.EqualTo(new[]
            {
                "admin-active", "admin-lockout-now", "admin-lockout-past", "admin-other-active"
            }));
    }
}
