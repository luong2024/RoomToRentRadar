using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.UseCases.Payments;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Application.Tests.Payments;

[TestFixture]
public sealed class CreateDepositTransactionUseCaseTests
{
    private static Room CreateEligibleRoom(string id, Guid landlordId, decimal? deposit = 1_500_000m, int? availableRoomCount = 1) =>
        new()
        {
            Id = id,
            CampusId = "campus-ictu",
            Title = "Bright Studio Near ICTU",
            Price = 2_000_000m,
            Deposit = deposit,
            Area = 24,
            Address = "Thai Nguyen",
            LandlordId = landlordId,
            Status = Domain.Entities.RoomStatus.Available,
            ModerationStatus = ModerationStatus.Approved,
            IsPublished = true,
            IsVerified = true,
            RequiresAdminApproval = false,
            AvailableRoomCount = availableRoomCount
        };

    private static (CreateDepositTransactionUseCase CreateUseCase, GetDepositTransactionUseCase GetUseCase, FakeRoomReader Rooms, FakeDepositTransactionRepository Repo, StubDepositPaymentGateway Gateway, MutableTestTimeProvider Clock) BuildSut()
    {
        var clock = new MutableTestTimeProvider(new DateTimeOffset(2026, 12, 16, 10, 0, 0, TimeSpan.Zero));
        var rooms = new FakeRoomReader();
        var repo = new FakeDepositTransactionRepository(clock);
        var gateway = new StubDepositPaymentGateway();
        return (
            new CreateDepositTransactionUseCase(rooms, repo, gateway, clock),
            new GetDepositTransactionUseCase(repo),
            rooms,
            repo,
            gateway,
            clock);
    }

    [Test]
    public async Task ExecuteAsync_ValidStudentAndRoom_CreatesPendingTransactionWithBackendDepositSnapshot()
    {
        var (createUseCase, getUseCase, rooms, _, gateway, _) = BuildSut();
        var landlordId = Guid.NewGuid();
        var studentId = Guid.NewGuid();
        rooms.Rooms["room-1"] = CreateEligibleRoom("room-1", landlordId, deposit: 2_500_000m);

        var result = await createUseCase.ExecuteAsync(new CreateDepositTransactionCommand(studentId, "room-1", "key-001"));

        Assert.Multiple(() =>
        {
            Assert.That(result.IsIdempotentReplay, Is.False);
            Assert.That(result.Transaction.StudentId, Is.EqualTo(studentId));
            Assert.That(result.Transaction.LandlordId, Is.EqualTo(landlordId));
            Assert.That(result.Transaction.AmountVnd, Is.EqualTo(2_500_000m));
            Assert.That(result.Transaction.Currency, Is.EqualTo("VND"));
            Assert.That(result.Transaction.Environment, Is.EqualTo("Sandbox"));
            Assert.That(result.Transaction.Status, Is.EqualTo("Pending"));
            Assert.That(result.Transaction.PaymentUrl, Does.StartWith("https://test-payment.momo.vn/"));
            Assert.That(gateway.CreateCalls, Is.EqualTo(1));
        });

        // Landlord edits Room.Deposit afterward — existing deposit transaction snapshot must remain immutable.
        rooms.Rooms["room-1"].Deposit = 3_900_000m;
        var fetched = await getUseCase.ExecuteAsync(new GetDepositTransactionQuery(result.Transaction.TransactionId, studentId, UserRole.Student));
        Assert.That(fetched.AmountVnd, Is.EqualTo(2_500_000m));
    }

    [Test]
    public void ExecuteAsync_RoomNotFound_ThrowsNotFoundException()
    {
        var (createUseCase, _, _, _, _, _) = BuildSut();
        Assert.ThrowsAsync<NotFoundException>(() =>
            createUseCase.ExecuteAsync(new CreateDepositTransactionCommand(Guid.NewGuid(), "missing-room", "key-404")));
    }

    [Test]
    public void ExecuteAsync_HiddenOrUnpublishedOrRejectedRoom_ThrowsDepositValidationException()
    {
        var (createUseCase, _, rooms, _, _, _) = BuildSut();
        var landlordId = Guid.NewGuid();

        var unpublished = CreateEligibleRoom("room-unpub", landlordId);
        unpublished.MarkAsUnpublished(DateTimeOffset.UtcNow);
        rooms.Rooms["room-unpub"] = unpublished;

        var rented = CreateEligibleRoom("room-rented", landlordId);
        rented.Status = Domain.Entities.RoomStatus.Rented;
        rooms.Rooms["room-rented"] = rented;

        var ex1 = Assert.ThrowsAsync<DepositValidationException>(() =>
            createUseCase.ExecuteAsync(new CreateDepositTransactionCommand(Guid.NewGuid(), "room-unpub", "key-u1")));
        var ex2 = Assert.ThrowsAsync<DepositValidationException>(() =>
            createUseCase.ExecuteAsync(new CreateDepositTransactionCommand(Guid.NewGuid(), "room-rented", "key-u2")));

        Assert.That(ex1!.Code, Is.EqualTo("room_not_eligible"));
        Assert.That(ex2!.Code, Is.EqualTo("room_not_eligible"));
    }

    [TestCase(null)]
    [TestCase(0)]
    [TestCase(-100000)]
    public void ExecuteAsync_RoomWithoutPositiveDeposit_ThrowsDepositValidationException(double? rawDeposit)
    {
        var (createUseCase, _, rooms, _, _, _) = BuildSut();
        decimal? deposit = rawDeposit.HasValue ? (decimal)rawDeposit.Value : null;
        rooms.Rooms["room-nodep"] = CreateEligibleRoom("room-nodep", Guid.NewGuid(), deposit: deposit);

        var ex = Assert.ThrowsAsync<DepositValidationException>(() =>
            createUseCase.ExecuteAsync(new CreateDepositTransactionCommand(Guid.NewGuid(), "room-nodep", "key-nd")));

        Assert.That(ex!.Code, Is.EqualTo("deposit_not_required"));
    }

    [Test]
    public void ExecuteAsync_DepositExceedsSandboxGatewayLimit_ThrowsDepositValidationException()
    {
        var (createUseCase, _, rooms, _, _, _) = BuildSut();
        rooms.Rooms["room-big"] = CreateEligibleRoom("room-big", Guid.NewGuid(), deposit: 75_000_000m);

        var ex = Assert.ThrowsAsync<DepositValidationException>(() =>
            createUseCase.ExecuteAsync(new CreateDepositTransactionCommand(Guid.NewGuid(), "room-big", "key-big")));

        Assert.That(ex!.Code, Is.EqualTo("deposit_amount_out_of_range"));
    }

    [Test]
    public void ExecuteAsync_ZeroAvailableRooms_ThrowsDepositConflictException()
    {
        var (createUseCase, _, rooms, _, _, _) = BuildSut();
        rooms.Rooms["room-zero"] = CreateEligibleRoom("room-zero", Guid.NewGuid(), deposit: 1_000_000m, availableRoomCount: 0);

        var ex = Assert.ThrowsAsync<DepositConflictException>(() =>
            createUseCase.ExecuteAsync(new CreateDepositTransactionCommand(Guid.NewGuid(), "room-zero", "key-zero")));

        Assert.That(ex!.Code, Is.EqualTo("room_unavailable"));
    }

    [Test]
    public async Task ExecuteAsync_RetrySameIdempotencyKeyAndPayload_ReplaysWithoutCreatingSecondGatewayOrder()
    {
        var (createUseCase, _, rooms, _, gateway, _) = BuildSut();
        var studentId = Guid.NewGuid();
        rooms.Rooms["room-1"] = CreateEligibleRoom("room-1", Guid.NewGuid(), deposit: 1_500_000m);

        var first = await createUseCase.ExecuteAsync(new CreateDepositTransactionCommand(studentId, "room-1", "idem-same-1"));
        var second = await createUseCase.ExecuteAsync(new CreateDepositTransactionCommand(studentId, "room-1", "idem-same-1"));

        Assert.Multiple(() =>
        {
            Assert.That(first.IsIdempotentReplay, Is.False);
            Assert.That(second.IsIdempotentReplay, Is.True);
            Assert.That(second.Transaction.TransactionId, Is.EqualTo(first.Transaction.TransactionId));
            Assert.That(second.Transaction.TransactionCode, Is.EqualTo(first.Transaction.TransactionCode));
            Assert.That(gateway.CreateCalls, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task ExecuteAsync_SameIdempotencyKeyDifferentPayload_ThrowsDepositConflictException()
    {
        var (createUseCase, _, rooms, _, _, _) = BuildSut();
        var studentId = Guid.NewGuid();
        rooms.Rooms["room-1"] = CreateEligibleRoom("room-1", Guid.NewGuid(), deposit: 1_500_000m);
        rooms.Rooms["room-2"] = CreateEligibleRoom("room-2", Guid.NewGuid(), deposit: 1_800_000m);

        await createUseCase.ExecuteAsync(new CreateDepositTransactionCommand(studentId, "room-1", "idem-shared"));

        var ex = Assert.ThrowsAsync<DepositConflictException>(() =>
            createUseCase.ExecuteAsync(new CreateDepositTransactionCommand(studentId, "room-2", "idem-shared")));

        Assert.That(ex!.Code, Is.EqualTo("idempotency_key_conflict"));
    }

    [Test]
    public async Task ExecuteAsync_ExpiredIdempotencyLeaseConcurrentTakeover_CreatesSingleTransactionAndSingleGatewayCall()
    {
        var (createUseCase, _, rooms, repo, gateway, clock) = BuildSut();
        var studentId = Guid.NewGuid();
        rooms.Rooms["room-multi"] = CreateEligibleRoom("room-multi", Guid.NewGuid(), deposit: 1_500_000m, availableRoomCount: 3);

        var request1ReachedBeforeCreate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowRequest1Proceed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var createHookCalls = 0;

        // Request 1 passes IsIdempotencyLeaseActiveAsync, then stalls RIGHT BEFORE CreateInitiatingWithRoomCapacityAsync.
        repo.OnBeforeCreateInitiatingAsync = async _ =>
        {
            if (Interlocked.Increment(ref createHookCalls) == 1)
            {
                request1ReachedBeforeCreate.SetResult();
                await allowRequest1Proceed.Task;
            }
        };

        var request1Task = createUseCase.ExecuteAsync(new CreateDepositTransactionCommand(studentId, "room-multi", "idem-expired-race"));
        await request1ReachedBeforeCreate.Task;

        // Lease expires while Request 1 is stalled; Request 2 takes over the same Idempotency-Key.
        clock.CurrentUtc = clock.CurrentUtc.AddMinutes(3);
        var request2Task = createUseCase.ExecuteAsync(new CreateDepositTransactionCommand(studentId, "room-multi", "idem-expired-race"));

        // Release Request 1 concurrently so both compete to create/commit the same idempotency key.
        allowRequest1Proceed.SetResult();

        CreateDepositTransactionResult? res1 = null;
        DepositConflictException? conflict1 = null;
        try
        {
            res1 = await request1Task;
        }
        catch (DepositConflictException ex)
        {
            conflict1 = ex;
        }

        var res2 = await request2Task;

        Assert.Multiple(() =>
        {
            Assert.That(gateway.CreateCalls, Is.EqualTo(1), "Stale lease holder must never invoke the payment gateway.");
            Assert.That(repo.TransactionCount, Is.EqualTo(1), "Expired lease race must never create two transactions for the same Idempotency-Key.");
            Assert.That(res2.Transaction.Status, Is.EqualTo("Pending"));
            if (res1 is not null)
            {
                Assert.That(res1.Transaction.TransactionId, Is.EqualTo(res2.Transaction.TransactionId));
                Assert.That(res1.IsIdempotentReplay, Is.True);
            }
            else
            {
                Assert.That(conflict1, Is.Not.Null);
                Assert.That(conflict1!.Code, Is.EqualTo("request_in_progress"));
            }
        });
    }

    [Test]
    public async Task ExecuteAsync_StaleLeasePausedBeforeRoomLookup_BlockedBeforeTouchingRoomOrGateway()
    {
        var (createUseCase, _, rooms, repo, gateway, clock) = BuildSut();
        var studentId = Guid.NewGuid();
        rooms.Rooms["room-multi"] = CreateEligibleRoom("room-multi", Guid.NewGuid(), deposit: 1_500_000m, availableRoomCount: 3);

        var request1EnteredLookup = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseRequest1 = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var lookupCount = 0;

        rooms.OnBeforeGetAsync = async _ =>
        {
            if (Interlocked.Increment(ref lookupCount) == 1)
            {
                request1EnteredLookup.SetResult();
                await releaseRequest1.Task;
            }
        };

        var request1Task = createUseCase.ExecuteAsync(new CreateDepositTransactionCommand(studentId, "room-multi", "idem-stale-precheck"));
        await request1EnteredLookup.Task;

        // Lease expires -> Request 2 takes over, completes, and succeeds.
        clock.CurrentUtc = clock.CurrentUtc.AddMinutes(3);
        var res2 = await createUseCase.ExecuteAsync(new CreateDepositTransactionCommand(studentId, "room-multi", "idem-stale-precheck"));

        // Release stale Request 1 after Request 2 already committed.
        releaseRequest1.SetResult();
        var ex1 = Assert.ThrowsAsync<DepositConflictException>(() => request1Task);

        Assert.Multiple(() =>
        {
            Assert.That(ex1!.Code, Is.EqualTo("request_in_progress"));
            Assert.That(res2.Transaction.Status, Is.EqualTo("Pending"));
            Assert.That(gateway.CreateCalls, Is.EqualTo(1));
            Assert.That(repo.TransactionCount, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task ExecuteAsync_ConcurrentRetryAfterInitiatingPersistedBeforeCommit_OriginalRequestCallsGatewayExactlyOnce()
    {
        var (createUseCase, _, rooms, repo, gateway, _) = BuildSut();
        var studentId = Guid.NewGuid();
        rooms.Rooms["room-race-commit"] = CreateEligibleRoom("room-race-commit", Guid.NewGuid(), deposit: 1_500_000m, availableRoomCount: 1);

        var requestAReachedBeforeCommit = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowRequestACommit = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var commitHookCalls = 0;

        // Request A persists Initiating transaction, then pauses RIGHT BEFORE TryCommitIdempotencyAsync while its lease is still active.
        repo.OnBeforeTryCommitAsync = async _ =>
        {
            if (Interlocked.Increment(ref commitHookCalls) == 1)
            {
                requestAReachedBeforeCommit.SetResult();
                await allowRequestACommit.Task;
            }
        };

        var requestATask = createUseCase.ExecuteAsync(new CreateDepositTransactionCommand(studentId, "room-race-commit", "idem-active-commit-race"));
        await requestAReachedBeforeCommit.Task;

        // Concurrent Request B arrives with the same Idempotency-Key while A's lease is active.
        // Request B must receive InProgress (409) without auto-committing or mutating A's lease.
        var conflictB = Assert.ThrowsAsync<DepositConflictException>(() =>
            createUseCase.ExecuteAsync(new CreateDepositTransactionCommand(studentId, "room-race-commit", "idem-active-commit-race")));
        Assert.That(conflictB!.Code, Is.EqualTo("request_in_progress"));

        // Release Request A -> A wins TryCommitIdempotencyAsync and calls the payment gateway EXACTLY ONCE.
        allowRequestACommit.SetResult();
        var resultA = await requestATask;

        // Subsequent retry replays the Pending transaction with PaymentUrl and makes no additional gateway call.
        var replayC = await createUseCase.ExecuteAsync(new CreateDepositTransactionCommand(studentId, "room-race-commit", "idem-active-commit-race"));

        Assert.Multiple(() =>
        {
            Assert.That(gateway.CreateCalls, Is.EqualTo(1), "Payment gateway must be invoked exactly once.");
            Assert.That(repo.TransactionCount, Is.EqualTo(1));
            Assert.That(resultA.IsIdempotentReplay, Is.False);
            Assert.That(resultA.Transaction.Status, Is.EqualTo("Pending"));
            Assert.That(resultA.Transaction.PaymentUrl, Does.StartWith("https://test-payment.momo.vn/"));
            Assert.That(replayC.IsIdempotentReplay, Is.True);
            Assert.That(replayC.Transaction.TransactionId, Is.EqualTo(resultA.Transaction.TransactionId));
            Assert.That(replayC.Transaction.PaymentUrl, Is.EqualTo(resultA.Transaction.PaymentUrl));
        });
    }

    [Test]
    public async Task ExecuteAsync_CrashAfterInitiatingPersistedBeforeCommitAndLeaseExpires_RetryDispatchesGatewayExactlyOnce()
    {
        var (createUseCase, _, rooms, repo, gateway, clock) = BuildSut();
        var studentId = Guid.NewGuid();
        var landlordId = Guid.NewGuid();
        rooms.Rooms["room-crash-init"] = CreateEligibleRoom("room-crash-init", landlordId, deposit: 1_500_000m, availableRoomCount: 1);

        // Simulate Request A reserving idempotency and persisting Initiating, then crashing before TryCommitIdempotencyAsync.
        var keyHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("idem-crash-before-gw"))).ToLowerInvariant();
        var fp = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("create-deposit|room:room-crash-init"))).ToLowerInvariant();
        var originalId = Guid.NewGuid();
        var originalCode = DepositTransaction.GenerateTransactionCode(originalId, clock.CurrentUtc);

        await repo.ReserveIdempotencyAsync(studentId, keyHash, fp, originalId, originalCode, "room-crash-init", clock.CurrentUtc.AddMinutes(2));
        var orphanInitiating = DepositTransaction.CreateInitiating(
            originalId, originalCode, studentId, landlordId, "room-crash-init", "Bright Studio Near ICTU",
            1_500_000m, "VND", "MoMo", DepositTransaction.SandboxEnvironment, keyHash,
            clock.CurrentUtc, clock.CurrentUtc.AddMinutes(15));
        await repo.CreateInitiatingWithRoomCapacityAsync(orphanInitiating, 1, clock.CurrentUtc);

        // Lease expires -> Request B retries with same Idempotency-Key -> takes over and invokes gateway ONCE.
        clock.CurrentUtc = clock.CurrentUtc.AddMinutes(3);
        var recovered = await createUseCase.ExecuteAsync(new CreateDepositTransactionCommand(studentId, "room-crash-init", "idem-crash-before-gw"));

        Assert.Multiple(() =>
        {
            Assert.That(gateway.CreateCalls, Is.EqualTo(1));
            Assert.That(repo.TransactionCount, Is.EqualTo(1));
            Assert.That(recovered.Transaction.TransactionId, Is.EqualTo(originalId));
            Assert.That(recovered.Transaction.TransactionCode, Is.EqualTo(originalCode));
            Assert.That(recovered.Transaction.Status, Is.EqualTo("Pending"));
            Assert.That(recovered.Transaction.PaymentUrl, Does.StartWith("https://test-payment.momo.vn/"));
        });
    }

    [Test]
    public async Task ExecuteAsync_GatewayTimeout_MarksUnknownNotFailedAndPreservesOrderIdForReconciliation()
    {
        var (createUseCase, _, rooms, repo, gateway, _) = BuildSut();
        var studentId = Guid.NewGuid();
        rooms.Rooms["room-1"] = CreateEligibleRoom("room-1", Guid.NewGuid(), deposit: 1_500_000m);
        gateway.OnCreate = _ => throw new TimeoutException("Sandbox gateway timed out.");

        var result = await createUseCase.ExecuteAsync(new CreateDepositTransactionCommand(studentId, "room-1", "idem-timeout"));

        var persisted = await repo.GetByIdAsync(result.Transaction.TransactionId);
        Assert.Multiple(() =>
        {
            Assert.That(result.Transaction.Status, Is.EqualTo("Unknown"));
            Assert.That(persisted!.Status, Is.EqualTo(DepositTransactionStatus.Unknown));
            Assert.That(persisted.ProviderOrderId, Is.EqualTo(persisted.TransactionCode));
            Assert.That(persisted.IsHoldingRoomCapacity, Is.True);
        });
    }

    [Test]
    public async Task ExecuteAsync_MultipleStudentsOnMultiUnitRoom_RespectsAvailableRoomCount()
    {
        var (createUseCase, _, rooms, _, _, _) = BuildSut();
        var landlordId = Guid.NewGuid();
        rooms.Rooms["room-2units"] = CreateEligibleRoom("room-2units", landlordId, deposit: 1_500_000m, availableRoomCount: 2);

        var s1 = await createUseCase.ExecuteAsync(new CreateDepositTransactionCommand(Guid.NewGuid(), "room-2units", "key-s1"));
        var s2 = await createUseCase.ExecuteAsync(new CreateDepositTransactionCommand(Guid.NewGuid(), "room-2units", "key-s2"));
        var ex3 = Assert.ThrowsAsync<DepositConflictException>(() =>
            createUseCase.ExecuteAsync(new CreateDepositTransactionCommand(Guid.NewGuid(), "room-2units", "key-s3")));

        Assert.Multiple(() =>
        {
            Assert.That(s1.Transaction.Status, Is.EqualTo("Pending"));
            Assert.That(s2.Transaction.Status, Is.EqualTo("Pending"));
            Assert.That(ex3!.Code, Is.EqualTo("room_deposit_capacity_reached"));
        });
    }

    [Test]
    public async Task GetDepositTransactionUseCase_EnforcesObjectLevelAuthorizationByRole()
    {
        var (createUseCase, getUseCase, rooms, _, _, _) = BuildSut();
        var landlordA = Guid.NewGuid();
        var landlordB = Guid.NewGuid();
        var studentA = Guid.NewGuid();
        var studentB = Guid.NewGuid();
        var admin = Guid.NewGuid();
        rooms.Rooms["room-1"] = CreateEligibleRoom("room-1", landlordA, deposit: 1_500_000m);

        var created = await createUseCase.ExecuteAsync(new CreateDepositTransactionCommand(studentA, "room-1", "idem-auth"));
        var txId = created.Transaction.TransactionId;

        Assert.That((await getUseCase.ExecuteAsync(new GetDepositTransactionQuery(txId, studentA, UserRole.Student))).TransactionId, Is.EqualTo(txId));
        Assert.That((await getUseCase.ExecuteAsync(new GetDepositTransactionQuery(txId, landlordA, UserRole.Landlord))).TransactionId, Is.EqualTo(txId));
        Assert.That((await getUseCase.ExecuteAsync(new GetDepositTransactionQuery(txId, admin, UserRole.Admin))).TransactionId, Is.EqualTo(txId));

        Assert.ThrowsAsync<DepositAccessDeniedException>(() =>
            getUseCase.ExecuteAsync(new GetDepositTransactionQuery(txId, studentB, UserRole.Student)));
        Assert.ThrowsAsync<DepositAccessDeniedException>(() =>
            getUseCase.ExecuteAsync(new GetDepositTransactionQuery(txId, landlordB, UserRole.Landlord)));
    }

    [Test]
    public async Task ExecuteAsync_FeatureDisabled_FailsFastWithoutReservingSlotOrCallingGateway()
    {
        var (createUseCase, _, rooms, repo, gateway, _) = BuildSut();
        var studentId = Guid.NewGuid();
        rooms.Rooms["room-disabled"] = CreateEligibleRoom("room-disabled", Guid.NewGuid(), deposit: 1_500_000m, availableRoomCount: 1);
        gateway.IsEnabled = false;

        var ex = Assert.ThrowsAsync<DepositGatewayUnavailableException>(() =>
            createUseCase.ExecuteAsync(new CreateDepositTransactionCommand(studentId, "room-disabled", "idem-disabled")));

        Assert.Multiple(() =>
        {
            Assert.That(ex!.Code, Is.EqualTo("deposit_payment_disabled"));
            Assert.That(repo.TransactionCount, Is.EqualTo(0));
            Assert.That(gateway.CreateCalls, Is.EqualTo(0));
        });

        // Re-enabling immediately afterward proves no room slot or idempotency lock was leaked.
        gateway.IsEnabled = true;
        var created = await createUseCase.ExecuteAsync(new CreateDepositTransactionCommand(studentId, "room-disabled", "idem-disabled"));
        Assert.That(created.Transaction.Status, Is.EqualTo("Pending"));
        Assert.That(created.IsIdempotentReplay, Is.False);
    }

    [Test]
    public async Task ExecuteAsync_WebhookMarksPendingBeforeCreateReturns_BackfillsPaymentUrlViaETagWithoutRegressing()
    {
        var (createUseCase, _, rooms, repo, gateway, clock) = BuildSut();
        var studentId = Guid.NewGuid();
        rooms.Rooms["room-race-url"] = CreateEligibleRoom("room-race-url", Guid.NewGuid(), deposit: 1_500_000m);

        gateway.OnCreate = async req =>
        {
            // Simulate webhook/reconcile confirming Pending WITHOUT PaymentUrl before Create returns.
            var inFlight = (await repo.GetByIdAsync(req.TransactionId))!;
            inFlight.MarkPendingConfirmedByProvider("1000", "Pending confirmation.", clock.CurrentUtc.AddSeconds(1));
            var updated = await repo.TryUpdateTransactionAsync(inFlight);
            Assert.That(updated, Is.True);

            return new Ports.Outbound.GatewayCreatePaymentResult(
                Ports.Outbound.GatewayCreateOutcome.Created,
                req.TransactionCode,
                $"https://test-payment.momo.vn/v2/gateway/pay?t={req.TransactionCode}",
                "0",
                "Successful.");
        };

        var result = await createUseCase.ExecuteAsync(new CreateDepositTransactionCommand(studentId, "room-race-url", "idem-url-race"));
        var persisted = await repo.GetByIdAsync(result.Transaction.TransactionId);

        Assert.Multiple(() =>
        {
            Assert.That(result.Transaction.Status, Is.EqualTo("Pending"));
            Assert.That(result.Transaction.PaymentUrl, Is.EqualTo($"https://test-payment.momo.vn/v2/gateway/pay?t={result.Transaction.TransactionCode}"));
            Assert.That(persisted!.Status, Is.EqualTo(DepositTransactionStatus.Pending));
            Assert.That(persisted.ProviderPayUrl, Is.EqualTo(result.Transaction.PaymentUrl));
        });
    }

    [Test]
    public async Task ExecuteAsync_WebhookMarksSucceededBeforeCreateReturns_PreservesSucceededWithoutRegressing()
    {
        var (createUseCase, _, rooms, repo, gateway, clock) = BuildSut();
        var studentId = Guid.NewGuid();
        rooms.Rooms["room-race-ok"] = CreateEligibleRoom("room-race-ok", Guid.NewGuid(), deposit: 1_500_000m);

        gateway.OnCreate = async req =>
        {
            var inFlight = (await repo.GetByIdAsync(req.TransactionId))!;
            inFlight.ApplyVerifiedSuccess("momo-fast-1", 1_500_000m, "VND", clock.CurrentUtc.AddSeconds(1), "0", "Success", clock.CurrentUtc.AddSeconds(1));
            await repo.TryUpdateTransactionAsync(inFlight);

            return new Ports.Outbound.GatewayCreatePaymentResult(
                Ports.Outbound.GatewayCreateOutcome.Created,
                req.TransactionCode,
                $"https://test-payment.momo.vn/v2/gateway/pay?t={req.TransactionCode}",
                "0",
                "Successful.");
        };

        var result = await createUseCase.ExecuteAsync(new CreateDepositTransactionCommand(studentId, "room-race-ok", "idem-ok-race"));
        var persisted = await repo.GetByIdAsync(result.Transaction.TransactionId);

        Assert.Multiple(() =>
        {
            Assert.That(result.Transaction.Status, Is.EqualTo("Succeeded"));
            Assert.That(persisted!.Status, Is.EqualTo(DepositTransactionStatus.Succeeded));
            Assert.That(persisted.ProviderTransactionId, Is.EqualTo("momo-fast-1"));
        });
    }
}
