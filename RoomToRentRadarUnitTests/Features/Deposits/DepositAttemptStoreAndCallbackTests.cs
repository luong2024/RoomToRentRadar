using Moq;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Core.Models.Authentication;
using RoomToRentRadar.Models.Deposits;
using RoomToRentRadar.Services.Deposits;

namespace RoomToRentRadarUnitTests.Features.Deposits;

[TestFixture]
public sealed class DepositAttemptStoreAndCallbackTests
{
    private static readonly Guid StudentAId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid StudentBId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid TxIdA = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid TxIdOther = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");

    [Test]
    public async Task AttemptStore_PersistsAcrossAppRestartAndIsolatesBetweenAccounts()
    {
        var storage = new InMemorySecureStorage();
        var sessionA = new FakeSessionState(BuildStudent(StudentAId, "a@ictu.edu.vn"), epoch: 1);
        var now = DateTimeOffset.UtcNow;

        using (var storeBeforeRestart = new SecureDepositAttemptStore(storage, sessionA))
        {
            await storeBeforeRestart.SaveAttemptAsync(new DepositAttemptRecord(
                UserId: StudentAId,
                RoomId: "room-101",
                IdempotencyKey: "idem-a-1",
                TransactionId: TxIdA,
                TransactionCode: "DEP2026A",
                PaymentUrl: "https://test-payment.momo.vn/v2/gateway/pay?t=a",
                Status: "Pending",
                DisplayedDepositAmountVnd: 1_500_000m,
                CreatedAtUtc: now,
                ExpiresAtUtc: now.AddMinutes(15),
                UpdatedAtUtc: now,
                BrowserLaunched: true));
        }

        // Cold restart for Student A recovers the transaction reference.
        using (var storeAfterRestartA = new SecureDepositAttemptStore(storage, sessionA))
        {
            var recovered = await storeAfterRestartA.GetActiveAttemptForRoomAsync(StudentAId, "room-101");
            Assert.Multiple(() =>
            {
                Assert.That(recovered, Is.Not.Null);
                Assert.That(recovered!.TransactionId, Is.EqualTo(TxIdA));
                Assert.That(recovered.IdempotencyKey, Is.EqualTo("idem-a-1"));
            });
        }

        // Student B cannot read Student A's persisted attempt even if querying with StudentAId or StudentBId.
        var sessionB = new FakeSessionState(BuildStudent(StudentBId, "b@ictu.edu.vn"), epoch: 2);
        using var storeB = new SecureDepositAttemptStore(storage, sessionB);
        var leakedForB = await storeB.GetActiveAttemptForRoomAsync(StudentBId, "room-101");
        var crossUserRead = await storeB.GetActiveAttemptForRoomAsync(StudentAId, "room-101");

        Assert.Multiple(() =>
        {
            Assert.That(leakedForB, Is.Null);
            Assert.That(crossUserRead, Is.Null);
        });
    }

    [Test]
    public void CallbackCoordinator_ValidCallback_DispatchesSignalAndSuppressesDuplicates()
    {
        var clock = new AdjustableTimeProvider(DateTimeOffset.Parse("2026-12-16T10:00:00Z"));
        var session = new FakeSessionState(BuildStudent(StudentAId, "a@ictu.edu.vn"), epoch: 3);
        using var coordinator = new DepositPaymentCallbackCoordinator(session, clock);

        var received = new List<DepositReturnSignal>();
        coordinator.ReturnSignalReceived += (_, signal) => received.Add(signal);

        coordinator.MarkBrowserPaymentLaunched(TxIdA, "DEP2026A", "room-101");

        var uri = new Uri($"com.companyname.roomtorentradar://payments/momo/return?orderId=DEP2026A&resultCode=0&success=true");
        var first = coordinator.TryHandleCallbackUri(uri);
        var duplicateCallback = coordinator.TryHandleCallbackUri(uri);
        var immediateResume = coordinator.NotifyAppResumed();

        Assert.Multiple(() =>
        {
            Assert.That(first, Is.True);
            Assert.That(duplicateCallback, Is.False);
            Assert.That(immediateResume, Is.False);
            Assert.That(received, Has.Count.EqualTo(1));
            Assert.That(received[0].TransactionId, Is.EqualTo(TxIdA));
            Assert.That(received[0].SessionEpoch, Is.EqualTo(3));
            Assert.That(received[0].Source, Is.EqualTo(DepositReturnSignalSource.CallbackUri));
        });

        // After dedupe window elapses, a subsequent app resume dispatches cleanly.
        clock.Advance(TimeSpan.FromSeconds(5));
        var laterResume = coordinator.NotifyAppResumed();
        Assert.Multiple(() =>
        {
            Assert.That(laterResume, Is.True);
            Assert.That(received, Has.Count.EqualTo(2));
            Assert.That(received[1].Source, Is.EqualTo(DepositReturnSignalSource.AppResume));
        });
    }

    [Test]
    public void CallbackCoordinator_RejectsWrongTransactionInvalidRouteLogoutAndSameAccountRelogin()
    {
        var clock = new AdjustableTimeProvider(DateTimeOffset.Parse("2026-12-16T10:00:00Z"));
        var studentA = BuildStudent(StudentAId, "a@ictu.edu.vn");
        var session = new FakeSessionState(studentA, epoch: 5);
        using var coordinator = new DepositPaymentCallbackCoordinator(session, clock);

        var receivedCount = 0;
        coordinator.ReturnSignalReceived += (_, _) => receivedCount++;

        coordinator.MarkBrowserPaymentLaunched(TxIdA, "DEP2026A", "room-101");

        // Wrong transaction ID / wrong orderId / arbitrary invalid routes are rejected.
        Assert.Multiple(() =>
        {
            Assert.That(coordinator.TryHandleCallbackUri(new Uri($"com.companyname.roomtorentradar://payments/momo/return?transactionId={TxIdOther:D}")), Is.False);
            Assert.That(coordinator.TryHandleCallbackUri(new Uri("com.companyname.roomtorentradar://payments/momo/return?orderId=DEP_OTHER")), Is.False);
            Assert.That(coordinator.TryHandleCallbackUri(new Uri("com.companyname.roomtorentradar://admin/moderation")), Is.False);
            Assert.That(coordinator.TryHandleCallbackUri(new Uri("http://evil.example.com/payments/momo/return?orderId=DEP2026A")), Is.False);
            Assert.That(receivedCount, Is.EqualTo(0));
        });

        // Logout invalidates the handoff; callback arriving after logout is ignored.
        session.SignOut();
        Assert.That(coordinator.TryHandleCallbackUri(new Uri("com.companyname.roomtorentradar://payments/momo/return?orderId=DEP2026A")), Is.False);
        Assert.That(coordinator.NotifyAppResumed(), Is.False);

        // Same account logs back in with a NEW SessionEpoch: stale callback from old session is still ignored!
        session.SignIn(studentA);
        Assert.That(coordinator.TryHandleCallbackUri(new Uri("com.companyname.roomtorentradar://payments/momo/return?orderId=DEP2026A")), Is.False);
        Assert.That(coordinator.NotifyAppResumed(), Is.False);
        Assert.That(receivedCount, Is.EqualTo(0));
    }

    [Test]
    public void CallbackCoordinator_AccountSwitchWhileBrowserOpen_BlocksCrossAccountResume()
    {
        var session = new FakeSessionState(BuildStudent(StudentAId, "a@ictu.edu.vn"), epoch: 1);
        using var coordinator = new DepositPaymentCallbackCoordinator(session);
        var receivedCount = 0;
        coordinator.ReturnSignalReceived += (_, _) => receivedCount++;

        coordinator.MarkBrowserPaymentLaunched(TxIdA, "DEP2026A", "room-101");

        // Switch to Student B while Student A's browser was open.
        session.SignIn(BuildStudent(StudentBId, "b@ictu.edu.vn"));

        Assert.Multiple(() =>
        {
            Assert.That(coordinator.NotifyAppResumed(), Is.False);
            Assert.That(coordinator.TryHandleCallbackUri(new Uri("https://localhost/payments/momo/return?orderId=DEP2026A")), Is.False);
            Assert.That(receivedCount, Is.EqualTo(0));
        });
    }

    [Test]
    public async Task SaveAttempt_WhenSecureStorageWriteFails_ThrowsAndKeepsTheLastDurableRecord()
    {
        var storage = new InMemorySecureStorage();
        var session = new FakeSessionState(BuildStudent(StudentAId, "a@ictu.edu.vn"));
        using var store = new SecureDepositAttemptStore(storage, session);
        var now = DateTimeOffset.UtcNow;
        var original = new DepositAttemptRecord(
            StudentAId, "room-101", "original-key", null, null, null, null, 1_000_000m, now, null, now);
        await store.SaveAttemptAsync(original);

        storage.FailWrites = true;
        Assert.ThrowsAsync<DepositAttemptStorageException>(async () =>
            await store.SaveAttemptAsync(original with { IdempotencyKey = "replacement-key" }));

        Assert.That(await store.GetActiveAttemptForRoomAsync(StudentAId, "room-101"), Is.EqualTo(original));
        using var reopenedStore = new SecureDepositAttemptStore(storage, session);
        Assert.That(await reopenedStore.GetActiveAttemptForRoomAsync(StudentAId, "room-101"), Is.EqualTo(original));
    }

    private static AuthUser BuildStudent(Guid id, string email) =>
        new(id, email, UserRoleConstants.Student, "Local", true);

    internal sealed class InMemorySecureStorage : ISecureStorageService
    {
        private readonly Dictionary<string, string> _data = new(StringComparer.Ordinal);

        public bool FailWrites { get; set; }

        public Task<string?> GetAsync(string key) =>
            Task.FromResult(_data.TryGetValue(key, out var val) ? val : null);

        public Task SetAsync(string key, string value)
        {
            if (FailWrites)
            {
                return Task.FromException(new InvalidOperationException("Secure storage is unavailable."));
            }

            _data[key] = value;
            return Task.CompletedTask;
        }

        public bool Remove(string key)
        {
            if (FailWrites)
            {
                throw new InvalidOperationException("Secure storage is unavailable.");
            }

            return _data.Remove(key);
        }

        public void RemoveAll() => _data.Clear();
    }

    internal sealed class FakeSessionState : IAuthSessionState
    {
        private AuthUser? _currentUser;
        private long _epoch;

        public FakeSessionState(AuthUser? user, long epoch = 1)
        {
            _currentUser = user;
            _epoch = epoch;
        }

        public bool IsAuthenticated => _currentUser is not null;
        public bool IsInitialized => true;
        public AuthUser? CurrentUser => _currentUser;
        public long SessionEpoch => _epoch;

        public event EventHandler<AuthUser?>? CurrentUserChanged;

        public Task EnsureInitializedAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public void SignOut()
        {
            _currentUser = null;
            _epoch++;
            CurrentUserChanged?.Invoke(this, null);
        }

        public void SignIn(AuthUser user)
        {
            _currentUser = user;
            _epoch++;
            CurrentUserChanged?.Invoke(this, user);
        }
    }

    internal sealed class AdjustableTimeProvider(DateTimeOffset startUtc) : TimeProvider
    {
        private DateTimeOffset _now = startUtc;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan delta) => _now = _now.Add(delta);
    }
}
