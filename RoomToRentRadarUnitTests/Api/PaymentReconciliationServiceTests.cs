using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NSubstitute;
using RoomToRentRadar.Api.BackgroundJobs;
using RoomToRentRadar.Application.Payments;
using RoomToRentRadar.Application.UseCases.Payments;
using RoomToRentRadar.Datastore.Sqlite.Repositories;
using RoomToRentRadar.Datastore.Sqlite.Transactions;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Infrastructure.Adapters.Mocks;
using RoomToRentRadar.Infrastructure.Adapters.Payments;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Payments;
using RoomToRentRadar.Ports.Contracts.Responses.Payments;
using RoomToRentRadar.Ports.Inbound.UseCases.Payments;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadarUnitTests.TestInfrastructure;

namespace RoomToRentRadarUnitTests.Api;

[TestFixture]
public sealed class PaymentReconciliationServiceTests
{
    private static readonly DateTime FixedNow = new(2026, 12, 15, 9, 0, 0, DateTimeKind.Utc);
    private const string PayerId = "student-payer";
    private const string LandlordId = "landlord-owner";
    private const string RoomTitle = "Phòng trọ gần ICTU";
    private const long AmountVnd = 2_000_000;
    private const int MaxOrdersPerSweep = 100;

    [Test]
    public async Task StartAsync_RunsInitialSweepImmediatelyThenSweepsEverySixtySecondsWithFreshScopes()
    {
        var emptyResult = new ReconcilePendingPaymentsResult(0, false, null);
        var timeProvider = new ManualTimerTimeProvider();
        var concurrencyGate = new object();
        var sweepCount = 0;
        var activeSweeps = 0;
        var maxConcurrentSweeps = 0;
        TimeSpan? timerPeriodDuringFirstSweep = null;
        var firstSweepStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondSweepStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var useCase = Substitute.For<IReconcilePendingPaymentsUseCase>();
        useCase.ExecuteAsync(Arg.Any<ReconcilePendingPaymentsCommand>(), Arg.Any<CancellationToken>())
            .Returns(async callInfo =>
            {
                var callNumber = Interlocked.Increment(ref sweepCount);
                lock (concurrencyGate)
                {
                    activeSweeps++;
                    maxConcurrentSweeps = Math.Max(maxConcurrentSweeps, activeSweeps);
                }

                if (callNumber == 1)
                {
                    timerPeriodDuringFirstSweep = timeProvider.RequestedPeriod;
                    firstSweepStarted.TrySetResult();
                }
                else if (callNumber == 2)
                {
                    secondSweepStarted.TrySetResult();
                }

                await Task.Yield();
                lock (concurrencyGate)
                {
                    activeSweeps--;
                }

                return emptyResult;
            });
        var createdScopes = 0;
        var scopeFactory = CreateScopeFactory(useCase, () => Interlocked.Increment(ref createdScopes));
        var logger = new StructuredRecordingLogger<PaymentReconciliationService>();
        var service = new PaymentReconciliationService(scopeFactory, logger, timeProvider);

        await service.StartAsync(CancellationToken.None);
        await firstSweepStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await timeProvider.WaitForTimerRegisteredAsync(TimeSpan.FromSeconds(2));

        Assert.Multiple(() =>
        {
            Assert.That(timerPeriodDuringFirstSweep, Is.Null);
            Assert.That(timeProvider.RequestedPeriod, Is.EqualTo(TimeSpan.FromMinutes(1)));
            Assert.That(timeProvider.RequestedDueTime, Is.EqualTo(TimeSpan.FromMinutes(1)));
            Assert.That(Volatile.Read(ref sweepCount), Is.EqualTo(1));
            Assert.That(createdScopes, Is.EqualTo(1));
            Assert.That(maxConcurrentSweeps, Is.EqualTo(1));
        });

        timeProvider.TriggerTick();
        await secondSweepStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await WaitUntilAsync(
            () => logger.Entries.Count(entry => entry.Level == LogLevel.Information) >= 2,
            TimeSpan.FromSeconds(2));
        await service.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(2));

        var sweepLogs = logger.Entries.Where(entry => entry.Level == LogLevel.Information).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(Volatile.Read(ref sweepCount), Is.EqualTo(2));
            Assert.That(createdScopes, Is.EqualTo(2));
            Assert.That(maxConcurrentSweeps, Is.EqualTo(1));
            Assert.That(sweepLogs, Has.Count.EqualTo(2));
            Assert.That(sweepLogs.Select(entry => entry.Message), Is.All.Contains("processed 0 active orders"));
            Assert.That(sweepLogs.All(entry => Equals(entry.Properties["OrderCount"], 0)), Is.True);
            Assert.That(sweepLogs.All(entry => Equals(entry.Properties["HasMore"], false)), Is.True);
            Assert.That(
                sweepLogs.Select(entry => (string?)entry.Properties["CorrelationId"]).Distinct().Count(),
                Is.EqualTo(2));
            Assert.That(logger.Entries.Any(entry => entry.Level == LogLevel.Error), Is.False);
        });
        await useCase.Received(2).ExecuteAsync(
            Arg.Is<ReconcilePendingPaymentsCommand>(command =>
                command.After == null && !string.IsNullOrWhiteSpace(command.CorrelationId)),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task StartAsync_ProviderUnavailablePastExpiryWithinGrace_DefersExpiryUntilGraceElapses()
    {
        await using var harness = new SqliteReconciliationHarness();
        var payer = await harness.SeedUserAsync(PayerId, UserRole.Student);
        var landlord = await harness.SeedUserAsync(LandlordId, UserRole.Landlord);
        var room = await harness.SeedRoomAsync(landlord.Id);
        var order = await harness.SeedOrderAsync(payer.Id, room.Id);
        var attempt = order.Attempts.Single();
        harness.ScenarioStore.SetUnavailable(attempt.ProviderOrderRef);
        harness.Clock.UtcNow = order.ExpiresAtUtc.AddMinutes(2);

        await harness.Service.StartAsync(CancellationToken.None);
        await harness.WaitForCompletedSweepsAsync(1, TimeSpan.FromSeconds(2));

        var orderWithinGrace = (await harness.Orders.GetByIdAsync(order.Id))!;
        var roomWithinGrace = (await harness.Rooms.GetByIdAsync(room.Id))!;
        var attemptWithinGrace = orderWithinGrace.Attempts.Single();
        Assert.Multiple(() =>
        {
            Assert.That(orderWithinGrace.Status, Is.EqualTo(PaymentOrderStatus.Created));
            Assert.That(orderWithinGrace.FailedAtUtc, Is.Null);
            Assert.That(orderWithinGrace.ExpiredAtUtc, Is.Null);
            Assert.That(attemptWithinGrace.Status, Is.EqualTo(PaymentAttemptStatus.Initiated));
            Assert.That(attemptWithinGrace.FailureCode, Is.Null);
            Assert.That(roomWithinGrace.Status, Is.EqualTo(ListingStatus.Available));
            Assert.That(harness.CountRows("PaymentWebhookEvents"), Is.Zero);
            Assert.That(harness.CountRows("Notifications"), Is.Zero);
            Assert.That(harness.PushPort.Sent, Is.Empty);
        });

        await harness.TimeProvider.WaitForTimerRegisteredAsync(TimeSpan.FromSeconds(2));
        harness.Clock.UtcNow = order.ExpiresAtUtc.AddMinutes(5);
        harness.TimeProvider.TriggerTick();
        await harness.WaitForCompletedSweepsAsync(2, TimeSpan.FromSeconds(2));

        var orderAfterGrace = (await harness.Orders.GetByIdAsync(order.Id))!;
        var roomAfterGrace = (await harness.Rooms.GetByIdAsync(room.Id))!;
        var attemptAfterGrace = orderAfterGrace.Attempts.Single();
        Assert.Multiple(() =>
        {
            Assert.That(orderAfterGrace.Status, Is.EqualTo(PaymentOrderStatus.Expired));
            Assert.That(orderAfterGrace.ExpiredAtUtc, Is.EqualTo(harness.Clock.UtcNow));
            Assert.That(orderAfterGrace.FailedAtUtc, Is.Null);
            Assert.That(attemptAfterGrace.Status, Is.EqualTo(PaymentAttemptStatus.Expired));
            Assert.That(attemptAfterGrace.FailureCode, Is.Null);
            Assert.That(roomAfterGrace.Status, Is.EqualTo(ListingStatus.Available));
            Assert.That(harness.CountRows("PaymentWebhookEvents"), Is.Zero);
            Assert.That(harness.CountRows("Notifications"), Is.Zero);
            Assert.That(harness.PushPort.Sent, Is.Empty);
        });

        await harness.Service.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(2));
    }

    [Test]
    public async Task StartAsync_HealthyProviderPastFifteenMinuteHold_ExpiresOrderAndAttempt()
    {
        await using var harness = new SqliteReconciliationHarness();
        var payer = await harness.SeedUserAsync(PayerId, UserRole.Student);
        var landlord = await harness.SeedUserAsync(LandlordId, UserRole.Landlord);
        var room = await harness.SeedRoomAsync(landlord.Id);
        var order = await harness.SeedOrderAsync(payer.Id, room.Id);
        harness.Clock.UtcNow = order.ExpiresAtUtc;

        await harness.Service.StartAsync(CancellationToken.None);
        await harness.WaitForCompletedSweepsAsync(1, TimeSpan.FromSeconds(2));
        await WaitUntilAsync(
            () => harness.Logger.Entries.Any(entry =>
                entry.Level == LogLevel.Information &&
                entry.Properties.TryGetValue("OrderCount", out var count) &&
                Equals(count, 1)),
            TimeSpan.FromSeconds(2));

        var orderAfter = (await harness.Orders.GetByIdAsync(order.Id))!;
        var roomAfter = (await harness.Rooms.GetByIdAsync(room.Id))!;
        var attemptAfter = orderAfter.Attempts.Single();
        var activeHold = await harness.Orders.HasActiveOrderForRoomAsync(room.Id, null);
        Assert.Multiple(() =>
        {
            Assert.That(orderAfter.Status, Is.EqualTo(PaymentOrderStatus.Expired));
            Assert.That(orderAfter.ExpiredAtUtc, Is.EqualTo(harness.Clock.UtcNow));
            Assert.That(orderAfter.FailedAtUtc, Is.Null);
            Assert.That(attemptAfter.Status, Is.EqualTo(PaymentAttemptStatus.Expired));
            Assert.That(attemptAfter.FailureCode, Is.Null);
            Assert.That(roomAfter.Status, Is.EqualTo(ListingStatus.Available));
            Assert.That(activeHold, Is.False);
            Assert.That(harness.CountRows("PaymentWebhookEvents"), Is.Zero);
            Assert.That(harness.CountRows("Notifications"), Is.Zero);
            Assert.That(harness.PushPort.Sent, Is.Empty);
        });

        await harness.Service.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(2));
    }

    [Test]
    public async Task StartAsync_CapturedLookupBeforeExpiry_RecoversSuccessOnceWithoutDuplicates()
    {
        await using var harness = new SqliteReconciliationHarness();
        harness.ConfigureDeviceRegistrations();
        var payer = await harness.SeedUserAsync(PayerId, UserRole.Student);
        var landlord = await harness.SeedUserAsync(LandlordId, UserRole.Landlord);
        var room = await harness.SeedRoomAsync(landlord.Id);
        var order = await harness.SeedOrderAsync(payer.Id, room.Id);
        var orderBefore = (await harness.Orders.GetByIdAsync(order.Id))!;
        var attempt = orderBefore.Attempts.Single();
        harness.ScenarioStore.SetCaptured(attempt.ProviderOrderRef, AmountVnd);
        harness.Clock.UtcNow = FixedNow.AddMinutes(10);

        await harness.Service.StartAsync(CancellationToken.None);
        await harness.WaitForCompletedSweepsAsync(1, TimeSpan.FromSeconds(2));

        var orderAfter = (await harness.Orders.GetByIdAsync(order.Id))!;
        var roomAfter = (await harness.Rooms.GetByIdAsync(room.Id))!;
        var persistedAttempt = orderAfter.Attempts.Single();
        var webhookEvents = await harness.Webhooks.ListByOrderIdAsync(order.Id);
        var payerNotification = (await harness.Notifications.ListByUserIdAsync(PayerId, 1, 50)).Items.Single();
        var landlordNotification = (await harness.Notifications.ListByUserIdAsync(LandlordId, 1, 50)).Items.Single();
        var pushesForPayer = harness.PushMessagesFor(PayerId);
        var pushesForLandlord = harness.PushMessagesFor(LandlordId);
        var versionAfterSuccess = orderAfter.Version;
        Assert.Multiple(() =>
        {
            Assert.That(orderAfter.Status, Is.EqualTo(PaymentOrderStatus.Succeeded));
            Assert.That(orderAfter.Version, Is.EqualTo(orderBefore.Version + 1));
            Assert.That(orderAfter.SucceededAtUtc, Is.EqualTo(harness.Clock.UtcNow));
            Assert.That(persistedAttempt.Status, Is.EqualTo(PaymentAttemptStatus.Succeeded));
            Assert.That(
                persistedAttempt.ProviderTransactionRef,
                Is.EqualTo($"MOCK-TX-{attempt.ProviderOrderRef}"));
            Assert.That(roomAfter.Status, Is.EqualTo(ListingStatus.Rented));
            Assert.That(webhookEvents, Has.Count.EqualTo(1));
            Assert.That(webhookEvents[0].AuthenticationResult, Is.EqualTo(PaymentWebhookAuthenticationResult.Accepted));
            Assert.That(webhookEvents[0].ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.Applied));
            Assert.That(webhookEvents[0].Provider, Is.EqualTo(PaymentProvider.Mock));
            Assert.That(payerNotification.Type, Is.EqualTo(NotificationType.DepositPaymentSucceeded));
            Assert.That(landlordNotification.Type, Is.EqualTo(NotificationType.RoomDepositReceived));
            Assert.That(harness.CountRows("Notifications"), Is.EqualTo(2));
            Assert.That(pushesForPayer, Has.Count.EqualTo(1));
            Assert.That(pushesForPayer[0].Type, Is.EqualTo(NotificationType.DepositPaymentSucceeded));
            Assert.That(pushesForLandlord, Has.Count.EqualTo(1));
            Assert.That(pushesForLandlord[0].Type, Is.EqualTo(NotificationType.RoomDepositReceived));
        });

        await harness.TimeProvider.WaitForTimerRegisteredAsync(TimeSpan.FromSeconds(2));
        harness.TimeProvider.TriggerTick();
        await harness.WaitForCompletedSweepsAsync(2, TimeSpan.FromSeconds(2));

        var orderAfterSecondSweep = (await harness.Orders.GetByIdAsync(order.Id))!;
        var webhookEventsAfterSecondSweep = await harness.Webhooks.ListByOrderIdAsync(order.Id);
        var payerNotificationsAfterSecondSweep = (await harness.Notifications.ListByUserIdAsync(PayerId, 1, 50)).Items;
        var landlordNotificationsAfterSecondSweep =
            (await harness.Notifications.ListByUserIdAsync(LandlordId, 1, 50)).Items;
        Assert.Multiple(() =>
        {
            Assert.That(orderAfterSecondSweep.Status, Is.EqualTo(PaymentOrderStatus.Succeeded));
            Assert.That(orderAfterSecondSweep.Version, Is.EqualTo(versionAfterSuccess));
            Assert.That(webhookEventsAfterSecondSweep, Has.Count.EqualTo(1));
            Assert.That(harness.CountRows("PaymentWebhookEvents"), Is.EqualTo(1));
            Assert.That(harness.CountRows("Notifications"), Is.EqualTo(2));
            Assert.That(payerNotificationsAfterSecondSweep, Has.Count.EqualTo(1));
            Assert.That(landlordNotificationsAfterSecondSweep, Has.Count.EqualTo(1));
            Assert.That(harness.PushPort.Sent, Has.Count.EqualTo(2));
        });

        await harness.Service.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(2));
    }

    [Test]
    public async Task StartAsync_CapturedLookup_EmitsStructuredLogsWithSharedCorrelationOrderAndEventKey()
    {
        await using var harness = new SqliteReconciliationHarness();
        harness.ConfigureDeviceRegistrations();
        var payer = await harness.SeedUserAsync(PayerId, UserRole.Student);
        var landlord = await harness.SeedUserAsync(LandlordId, UserRole.Landlord);
        var room = await harness.SeedRoomAsync(landlord.Id);
        var order = await harness.SeedOrderAsync(payer.Id, room.Id);
        var attempt = order.Attempts.Single();
        harness.ScenarioStore.SetCaptured(attempt.ProviderOrderRef, AmountVnd);
        harness.Clock.UtcNow = FixedNow.AddMinutes(10);

        await harness.Service.StartAsync(CancellationToken.None);
        await harness.WaitForCompletedSweepsAsync(1, TimeSpan.FromSeconds(2));
        await WaitUntilAsync(
            () => harness.Logger.Entries.Any(entry =>
                entry.Level == LogLevel.Information &&
                entry.Properties.TryGetValue("OrderCount", out var count) &&
                Equals(count, 1)),
            TimeSpan.FromSeconds(2));

        var orderLog = harness.UseCaseLogger.Entries.Single(entry =>
            Equals(entry.Properties["PaymentOrderId"], order.Id));
        var sweepLog = harness.Logger.Entries.Single(entry =>
            entry.Level == LogLevel.Information &&
            entry.Properties.TryGetValue("OrderCount", out var count) &&
            Equals(count, 1));
        var correlationId = orderLog.Properties["CorrelationId"];
        var expectedTransactionRef = $"MOCK-TX-{attempt.ProviderOrderRef}";
        Assert.Multiple(() =>
        {
            Assert.That(correlationId, Is.Not.Null.And.Not.Empty);
            Assert.That(sweepLog.Properties["CorrelationId"], Is.EqualTo(correlationId));
            Assert.That(orderLog.Properties["Outcome"], Is.EqualTo("Applied"));
            Assert.That(orderLog.Properties["ReviewReason"], Is.Null);
            Assert.That(
                orderLog.Properties["ProviderEventKey"],
                Is.EqualTo($"reconcile:{order.Id}:{attempt.Id}:{expectedTransactionRef}"));
            Assert.That(orderLog.Message, Does.Not.Contain("ipn-secret-test"));
            Assert.That(orderLog.Message, Does.Not.Contain("@ictu.edu.vn"));
            Assert.That(orderLog.Message, Does.Not.Contain("card_number"));
            Assert.That(orderLog.Message, Does.Not.Contain("Test student"));
        });

        await harness.Service.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(2));
    }

    [Test]
    public async Task ExecuteAsync_SweepThrows_LogsErrorTypeAndContinuesOnNextTick()
    {
        var emptyResult = new ReconcilePendingPaymentsResult(0, false, null);
        var calls = 0;
        var useCase = Substitute.For<IReconcilePendingPaymentsUseCase>();
        useCase.ExecuteAsync(Arg.Any<ReconcilePendingPaymentsCommand>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                if (Interlocked.Increment(ref calls) == 1)
                {
                    return Task.FromException<ReconcilePendingPaymentsResult>(
                        new InvalidOperationException("sensitive-order-reference"));
                }

                return Task.FromResult(emptyResult);
            });
        var createdScopes = 0;
        var scopeFactory = CreateScopeFactory(useCase, () => Interlocked.Increment(ref createdScopes));
        var timeProvider = new ManualTimerTimeProvider();
        var logger = new StructuredRecordingLogger<PaymentReconciliationService>();
        var service = new PaymentReconciliationService(scopeFactory, logger, timeProvider);

        await service.StartAsync(CancellationToken.None);
        await timeProvider.WaitForTimerRegisteredAsync(TimeSpan.FromSeconds(2));

        var errorEntries = logger.Entries.Where(entry => entry.Level == LogLevel.Error).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(errorEntries, Has.Count.EqualTo(1));
            Assert.That(
                errorEntries[0].Message,
                Does.StartWith("Payment reconciliation sweep failed: InvalidOperationException"));
            Assert.That(errorEntries[0].Properties["ExceptionType"], Is.EqualTo("InvalidOperationException"));
            Assert.That(errorEntries[0].Properties["CorrelationId"], Is.Not.Null.And.Not.Empty);
            Assert.That(errorEntries[0].Message, Does.Not.Contain("sensitive-order-reference"));
        });

        timeProvider.TriggerTick();
        await WaitUntilAsync(() => logger.Entries.Count(entry => entry.Level == LogLevel.Information) == 1,
            TimeSpan.FromSeconds(2));
        await service.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Multiple(() =>
        {
            Assert.That(Volatile.Read(ref calls), Is.EqualTo(2));
            Assert.That(createdScopes, Is.EqualTo(2));
            Assert.That(logger.Entries.Count(entry => entry.Level == LogLevel.Error), Is.EqualTo(1));
        });
    }

    [Test]
    public async Task StopAsync_WhileSweepIsRunning_ExitsCleanlyWithoutErrorLog()
    {
        var emptyResult = new ReconcilePendingPaymentsResult(0, false, null);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var useCase = Substitute.For<IReconcilePendingPaymentsUseCase>();
        useCase.ExecuteAsync(Arg.Any<ReconcilePendingPaymentsCommand>(), Arg.Any<CancellationToken>())
            .Returns(async callInfo =>
            {
                entered.TrySetResult();
                await Task.Delay(Timeout.Infinite, callInfo.Arg<CancellationToken>());
                return emptyResult;
            });
        var scopeFactory = CreateScopeFactory(useCase);
        var logger = new StructuredRecordingLogger<PaymentReconciliationService>();
        var service = new PaymentReconciliationService(scopeFactory, logger, new ManualTimerTimeProvider());

        await service.StartAsync(CancellationToken.None);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await service.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(2));

        Assert.That(logger.Entries.Any(entry => entry.Level == LogLevel.Error), Is.False);
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task StartAsync_SweepResult_LogsProcessedCountAndCapWarningOnlyWhenHasMore(bool hasMore)
    {
        var result = new ReconcilePendingPaymentsResult(
            MaxOrdersPerSweep,
            hasMore,
            new PaymentReconciliationCursor(FixedNow, "order-100"));
        var useCase = Substitute.For<IReconcilePendingPaymentsUseCase>();
        useCase.ExecuteAsync(Arg.Any<ReconcilePendingPaymentsCommand>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(result));
        var createdScopes = 0;
        var scopeFactory = CreateScopeFactory(useCase, () => Interlocked.Increment(ref createdScopes));
        var timeProvider = new ManualTimerTimeProvider();
        var logger = new StructuredRecordingLogger<PaymentReconciliationService>();
        var service = new PaymentReconciliationService(scopeFactory, logger, timeProvider);

        await service.StartAsync(CancellationToken.None);
        await WaitUntilAsync(
            () => logger.Entries.Any(entry => entry.Level == LogLevel.Information),
            TimeSpan.FromSeconds(2));
        await service.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(2));

        var informationEntries = logger.Entries.Where(entry => entry.Level == LogLevel.Information).ToList();
        var warningEntries = logger.Entries.Where(entry => entry.Level == LogLevel.Warning).ToList();
        await useCase.Received(1).ExecuteAsync(
            Arg.Is<ReconcilePendingPaymentsCommand>(command => command.After == null),
            Arg.Any<CancellationToken>());
        var correlationId = informationEntries.Count == 1
            ? informationEntries[0].Properties["CorrelationId"]
            : null;
        Assert.Multiple(() =>
        {
            Assert.That(createdScopes, Is.EqualTo(1));
            Assert.That(informationEntries, Has.Count.EqualTo(1));
            Assert.That(informationEntries[0].Message, Does.Contain("processed 100 active orders"));
            Assert.That(informationEntries[0].Properties["OrderCount"], Is.EqualTo(100));
            Assert.That(informationEntries[0].Properties["HasMore"], Is.EqualTo(hasMore));
            Assert.That(correlationId, Is.Not.Null.And.Not.Empty);
            if (hasMore)
            {
                Assert.That(warningEntries, Has.Count.EqualTo(1));
                Assert.That(warningEntries[0].Message, Does.Contain("100-order cap"));
                Assert.That(warningEntries[0].Properties["MaxOrdersPerSweep"], Is.EqualTo(100));
                Assert.That(warningEntries[0].Properties["CorrelationId"], Is.EqualTo(correlationId));
            }
            else
            {
                Assert.That(warningEntries, Is.Empty);
            }
        });
    }

    [Test]
    public async Task StartAsync_HasMoreBatch_PassesLastProcessedCursorToNextSweep()
    {
        var cursor = new PaymentReconciliationCursor(FixedNow, "order-100");
        var secondCommand = new TaskCompletionSource<ReconcilePendingPaymentsCommand>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        var useCase = Substitute.For<IReconcilePendingPaymentsUseCase>();
        useCase.ExecuteAsync(Arg.Any<ReconcilePendingPaymentsCommand>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                var command = callInfo.Arg<ReconcilePendingPaymentsCommand>();
                if (Interlocked.Increment(ref calls) == 1)
                {
                    return Task.FromResult(new ReconcilePendingPaymentsResult(
                        MaxOrdersPerSweep,
                        true,
                        cursor));
                }

                secondCommand.TrySetResult(command);
                return Task.FromResult(new ReconcilePendingPaymentsResult(
                    1,
                    false,
                    new PaymentReconciliationCursor(FixedNow, "order-101")));
            });
        var timeProvider = new ManualTimerTimeProvider();
        var logger = new StructuredRecordingLogger<PaymentReconciliationService>();
        var service = new PaymentReconciliationService(CreateScopeFactory(useCase), logger, timeProvider);

        await service.StartAsync(CancellationToken.None);
        await timeProvider.WaitForTimerRegisteredAsync(TimeSpan.FromSeconds(2));
        timeProvider.TriggerTick();
        var nextCommand = await secondCommand.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await service.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(2));

        Assert.That(nextCommand.After, Is.EqualTo(cursor));
    }

    [Test]
    public async Task StartAsync_OneHundredOneActiveOrders_PendingFirstHundredDoesNotStarveLastOrder()
    {
        await using var harness = new SqliteReconciliationHarness();
        harness.ConfigureDeviceRegistrations();
        var orders = await harness.SeedActiveOrdersAsync(MaxOrdersPerSweep + 1);
        var lastOrder = orders[^1];
        harness.ScenarioStore.SetCaptured(lastOrder.Attempts.Single().ProviderOrderRef, AmountVnd);

        await harness.Service.StartAsync(CancellationToken.None);
        await harness.WaitForCompletedSweepsAsync(1, TimeSpan.FromSeconds(10));
        var afterFirstSweep = (await harness.Orders.GetByIdAsync(lastOrder.Id))!;
        Assert.That(afterFirstSweep.Status, Is.EqualTo(PaymentOrderStatus.Created));

        await harness.TimeProvider.WaitForTimerRegisteredAsync(TimeSpan.FromSeconds(2));
        harness.TimeProvider.TriggerTick();
        await harness.WaitForCompletedSweepsAsync(2, TimeSpan.FromSeconds(10));

        var afterSecondSweep = (await harness.Orders.GetByIdAsync(lastOrder.Id))!;
        var remainingActive = await harness.Orders.ListActiveAsync(MaxOrdersPerSweep + 1);
        await WaitUntilAsync(
            () => harness.Logger.Entries.Any(entry =>
                entry.Level == LogLevel.Information &&
                entry.Properties.TryGetValue("OrderCount", out var count) &&
                Equals(count, 1)),
            TimeSpan.FromSeconds(2));
        await harness.Service.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Multiple(() =>
        {
            Assert.That(afterSecondSweep.Status, Is.EqualTo(PaymentOrderStatus.Succeeded));
            Assert.That(remainingActive, Has.Count.EqualTo(MaxOrdersPerSweep));
            Assert.That(remainingActive.All(order => order.Status == PaymentOrderStatus.Created), Is.True);
        });
    }

    private static IServiceScopeFactory CreateScopeFactory(
        IReconcilePendingPaymentsUseCase useCase,
        Action? onScopeCreated = null)
    {
        var scopeFactory = Substitute.For<IServiceScopeFactory>();
        scopeFactory.CreateScope().Returns(_ =>
        {
            onScopeCreated?.Invoke();
            var serviceProvider = Substitute.For<IServiceProvider>();
            serviceProvider.GetService(typeof(IReconcilePendingPaymentsUseCase)).Returns(useCase);
            var scope = Substitute.For<IServiceScope>();
            scope.ServiceProvider.Returns(serviceProvider);
            return scope;
        });
        return scopeFactory;
    }

    private static string UniqueSha256Hex() =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Guid.NewGuid().ToString("N")))).ToLowerInvariant();

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow.Add(timeout);
        while (!condition())
        {
            if (DateTime.UtcNow >= deadline)
            {
                throw new TimeoutException("Timed out waiting for the payment reconciliation sweep.");
            }

            await Task.Delay(10);
        }
    }

    private sealed class ManualTimerTimeProvider : TimeProvider
    {
        private readonly TaskCompletionSource<ManualTimer> _timerRegistered =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private ManualTimer? _timer;

        public TimeSpan? RequestedDueTime { get; private set; }

        public TimeSpan? RequestedPeriod { get; private set; }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            RequestedDueTime = dueTime;
            RequestedPeriod = period;
            _timer = new ManualTimer(callback, state);
            _timerRegistered.TrySetResult(_timer);
            return _timer;
        }

        public Task WaitForTimerRegisteredAsync(TimeSpan timeout) => _timerRegistered.Task.WaitAsync(timeout);

        public void TriggerTick() =>
            (_timer ?? throw new InvalidOperationException("Timer has not been created yet.")).Fire();

        private sealed class ManualTimer(TimerCallback callback, object? state) : ITimer
        {
            public void Fire() => callback(state);

            public bool Change(TimeSpan dueTime, TimeSpan period) => true;

            public void Dispose()
            {
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    private sealed class SignalingReconcileUseCase : IReconcilePendingPaymentsUseCase
    {
        private readonly IReconcilePendingPaymentsUseCase _inner;
        private int _completedSweeps;

        public SignalingReconcileUseCase(IReconcilePendingPaymentsUseCase inner)
        {
            _inner = inner;
        }

        public int CompletedSweeps => Volatile.Read(ref _completedSweeps);

        public async Task<ReconcilePendingPaymentsResult> ExecuteAsync(
            ReconcilePendingPaymentsCommand command,
            CancellationToken ct = default)
        {
            try
            {
                return await _inner.ExecuteAsync(command, ct);
            }
            finally
            {
                Interlocked.Increment(ref _completedSweeps);
            }
        }
    }

    private sealed class SqliteReconciliationHarness : IAsyncDisposable
    {
        private readonly ServiceProvider _serviceProvider;

        public SqliteReconciliationHarness()
        {
            Database = new InMemorySqliteTestDatabase();
            Clock = new FixedClock { UtcNow = FixedNow };
            Users = new SqliteUserRepository(Database.DbContext);
            Rooms = new SqliteRoomRepository(Database.DbContext);
            Orders = new SqlitePaymentOrderRepository(Database.DbContext);
            Webhooks = new SqlitePaymentWebhookEventRepository(Database.DbContext);
            Notifications = new SqliteNotificationRepository(Database.DbContext);
            DeviceRepository = Substitute.For<IDeviceRegistrationRepository>();
            DeviceRepository.ListByUserIdAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<IReadOnlyList<DeviceRegistration>>(
                    Array.Empty<DeviceRegistration>()));
            PushPort = new RecordingPushNotificationPort();
            ScenarioStore = new MockPaymentScenarioStore();
            Provider = new MockPaymentProviderAdapter(new PaymentSettings(), ScenarioStore);
            var adminRecipients = new SqlitePaymentAdminRecipientRepository(Database.DbContext, Clock);
            var notifier = new PaymentEvidenceNotifier(
                Notifications,
                Users,
                adminRecipients,
                DeviceRepository,
                PushPort);
            UseCaseLogger = new StructuredRecordingLogger<ReconcilePendingPaymentsUseCase>();
            var realUseCase = new ReconcilePendingPaymentsUseCase(
                Provider,
                Webhooks,
                Orders,
                Rooms,
                new SqliteUnitOfWork(Database.DbContext),
                Clock,
                notifier,
                UseCaseLogger);
            UseCase = new SignalingReconcileUseCase(realUseCase);
            Logger = new StructuredRecordingLogger<PaymentReconciliationService>();
            TimeProvider = new ManualTimerTimeProvider();

            var services = new ServiceCollection();
            services.AddScoped<IReconcilePendingPaymentsUseCase>(_ => UseCase);
            services.AddScoped<IPaymentOrderRepository>(_ => Orders);
            _serviceProvider = services.BuildServiceProvider();
            Service = new PaymentReconciliationService(
                _serviceProvider.GetRequiredService<IServiceScopeFactory>(),
                Logger,
                TimeProvider);
        }

        public InMemorySqliteTestDatabase Database { get; }

        public FixedClock Clock { get; }

        public SqliteUserRepository Users { get; }

        public SqliteRoomRepository Rooms { get; }

        public SqlitePaymentOrderRepository Orders { get; }

        public SqlitePaymentWebhookEventRepository Webhooks { get; }

        public SqliteNotificationRepository Notifications { get; }

        public IDeviceRegistrationRepository DeviceRepository { get; }

        public RecordingPushNotificationPort PushPort { get; }

        public MockPaymentScenarioStore ScenarioStore { get; }

        public MockPaymentProviderAdapter Provider { get; }

        public SignalingReconcileUseCase UseCase { get; }

        public StructuredRecordingLogger<ReconcilePendingPaymentsUseCase> UseCaseLogger { get; }

        public StructuredRecordingLogger<PaymentReconciliationService> Logger { get; }

        public ManualTimerTimeProvider TimeProvider { get; }

        public PaymentReconciliationService Service { get; }

        public async Task<User> SeedUserAsync(string id, UserRole role)
        {
            var isLandlord = role == UserRole.Landlord;
            var user = User.Reconstitute(
                id: id,
                email: $"{id}@ictu.edu.vn",
                fullName: $"Test {id}",
                passwordHash: "hash",
                role: role,
                authProvider: AuthProvider.Local,
                ssoSubjectId: null,
                phoneNumber: isLandlord ? "0912345678" : null,
                studentCode: null,
                isVerified: true,
                failedLoginCount: 0,
                lockoutEndUtc: null,
                createdAtUtc: FixedNow,
                updatedAtUtc: FixedNow,
                selectedCampusId: User.DefaultSelectedCampusId,
                preferredLanguage: "en",
                version: 1,
                termsAcceptedAtUtc: FixedNow,
                termsVersion: User.CurrentTermsVersion,
                landlordVerificationStatus: isLandlord ? LandlordVerificationStatus.Approved : null,
                isLockedByAdmin: false,
                adminLockReason: null,
                adminLockedAtUtc: null,
                emailVerifiedAtUtc: FixedNow);
            await Users.AddAsync(user);
            return user;
        }

        public async Task<Room> SeedRoomAsync(string landlordId)
        {
            var room = Room.Create(
                landlordId: landlordId,
                title: RoomTitle,
                roomType: RoomType.BoardingRoom,
                monthlyRentVnd: 2_000_000,
                depositVnd: AmountVnd,
                areaM2: 20,
                addressLine: "12 Z115",
                ward: "Quyết Thắng",
                district: "TP. Thái Nguyên",
                latitude: 21.5855,
                longitude: 105.8070,
                utcNow: FixedNow);
            await Rooms.AddAsync(room);
            return room;
        }

        public async Task<PaymentOrder> SeedOrderAsync(
            string payerUserId,
            string roomId,
            DateTime? createdAtUtc = null)
        {
            var utcNow = createdAtUtc ?? FixedNow;
            var order = PaymentOrder.CreateRoomDeposit(
                id: Guid.NewGuid().ToString("N"),
                payerUserId: payerUserId,
                roomId: roomId,
                amountVnd: AmountVnd,
                provider: PaymentProvider.Mock,
                idempotencyKey: Guid.NewGuid().ToString("N"),
                requestFingerprint: PaymentLaunchTokenService.ComputeRequestFingerprint(
                    PaymentPurposeType.RoomDeposit,
                    roomId),
                firstAttemptId: Guid.NewGuid().ToString("N"),
                launchTokenHash: UniqueSha256Hex(),
                launchTokenExpiresAtUtc: utcNow.AddMinutes(5),
                utcNow: utcNow);
            await Orders.AddAsync(order);
            return order;
        }

        public async Task<List<PaymentOrder>> SeedActiveOrdersAsync(int count)
        {
            await SeedUserAsync(LandlordId, UserRole.Landlord);
            var orders = new List<PaymentOrder>(count);
            for (var index = 0; index < count; index++)
            {
                var payer = await SeedUserAsync($"payer-{index}", UserRole.Student);
                var room = await SeedRoomAsync(LandlordId);
                orders.Add(await SeedOrderAsync(payer.Id, room.Id, FixedNow.AddSeconds(index)));
            }

            return orders;
        }

        public void ConfigureDeviceRegistrations()
        {
            DeviceRepository.ListByUserIdAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns(callInfo =>
                {
                    var userId = callInfo.Arg<string>();
                    IReadOnlyList<DeviceRegistration> registrations =
                    [
                        DeviceRegistration.Create(
                            Guid.NewGuid(),
                            userId,
                            $"token-{userId}",
                            DevicePlatform.Android,
                            FixedNow)
                    ];
                    return Task.FromResult(registrations);
                });
        }

        public List<PushMessage> PushMessagesFor(string userId) =>
            PushPort.Sent
                .Where(entry => entry.Tokens.Contains($"token-{userId}", StringComparer.Ordinal))
                .Select(entry => entry.Message)
                .ToList();

        public long CountRows(string tableName) =>
            Database.ExecuteScalar<long>($"SELECT COUNT(1) FROM {tableName};");

        public Task WaitForCompletedSweepsAsync(int expectedSweeps, TimeSpan timeout) =>
            WaitUntilAsync(() => UseCase.CompletedSweeps >= expectedSweeps, timeout);

        public async ValueTask DisposeAsync()
        {
            await Service.StopAsync(CancellationToken.None);
            await _serviceProvider.DisposeAsync();
            Database.Dispose();
        }
    }

    private sealed class FixedClock : IClock
    {
        public DateTime UtcNow { get; set; }
    }

    private sealed class RecordingPushNotificationPort : IPushNotificationPort
    {
        public List<(IReadOnlyList<string> Tokens, PushMessage Message)> Sent { get; } = [];

        public Task<PushSendResult> SendAsync(
            IReadOnlyList<string> pushTokens,
            PushMessage message,
            CancellationToken ct = default)
        {
            Sent.Add((pushTokens.ToArray(), message));
            return Task.FromResult(new PushSendResult(
                SuccessCount: pushTokens.Count,
                InvalidTokens: Array.Empty<string>(),
                HasTransientFailure: false));
        }
    }
}
