using System.Net;
using RoomToRentRadar.Models;
using RoomToRentRadar.Services.Api;
using RoomToRentRadar.Services.Auth;
using RoomToRentRadar.Services.ErrorHandling;
using RoomToRentRadar.Services.Navigation;
using RoomToRentRadar.Services.Storage;
using RoomToRentRadar.Shared.Auth;
using RoomToRentRadar.Shared.Payments;
using RoomToRentRadar.ViewModels;

namespace RoomToRentRadarUnitTests;

[TestFixture]
public class MyBookingsViewModelTests
{
    private FakePaymentsClient _client = null!;
    private FakeNavigationService _navigation = null!;
    private FakeErrorHandler _errors = null!;
    private FakeTokenStore _tokens = null!;
    private AuthService _auth = null!;
    private MyBookingsViewModel _model = null!;

    [SetUp]
    public async Task SetUp()
    {
        _client = new FakePaymentsClient();
        _navigation = new FakeNavigationService();
        _errors = new FakeErrorHandler();
        _tokens = new FakeTokenStore { AccessToken = "first-session" };
        _auth = new AuthService(new FakeAuthClient(), _tokens);
        await _auth.GetCurrentRoleAsync();
        _model = new MyBookingsViewModel(_client, _auth, _navigation, _errors);
        _model.AttachAuthSession();
    }

    [TearDown]
    public void TearDown() => _model.DetachAuthSession();

    [Test]
    public async Task LoadAsync_WhenLoading_ShowsProgressAndCoalescesRefreshes()
    {
        var response = new TaskCompletionSource<IReadOnlyList<BookingDetailDto>>(TaskCreationOptions.RunContinuationsAsynchronously);
        _client.Fetch = _ => response.Task;

        var load = _model.LoadCommand.ExecuteAsync(null);
        try
        {
            await _model.LoadCommand.ExecuteAsync(null);
            Assert.Multiple(() =>
            {
                Assert.That(_model.IsLoadingVisible, Is.True);
                Assert.That(_model.IsBusy, Is.True);
                Assert.That(_model.IsListVisible, Is.False);
                Assert.That(_client.CallCount, Is.EqualTo(1));
            });
        }
        finally
        {
            response.SetResult([Booking(BookingStatus.PendingPayment)]);
            await load;
        }

        Assert.Multiple(() =>
        {
            Assert.That(_model.State, Is.EqualTo(MyBookingsState.Content));
            Assert.That(_model.IsBusy, Is.False);
            Assert.That(_model.IsRefreshing, Is.False);
        });
    }

    [Test]
    public async Task LoadAsync_WhenBookingsExist_ShowsAllStatusesNewestFirst()
    {
        var oldest = Booking(BookingStatus.Deposited);
        var newest = Booking(BookingStatus.PendingPayment) with { CreatedAt = oldest.CreatedAt.AddHours(1) };
        var cancelled = Booking(BookingStatus.Cancelled) with { CreatedAt = oldest.CreatedAt.AddMinutes(1) };
        var expired = Booking(BookingStatus.Expired) with { CreatedAt = oldest.CreatedAt.AddMinutes(2) };
        _client.Results = [oldest, newest, cancelled, expired];

        await _model.LoadCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_model.Bookings.Select(item => item.BookingId),
                Is.EqualTo(new[] { newest.BookingId, expired.BookingId, cancelled.BookingId, oldest.BookingId }));
            Assert.That(_model.Bookings[0].ListingTitle, Is.EqualTo("Phòng gần trường"));
            Assert.That(_model.Bookings[0].ListingAddress, Is.EqualTo("12 Nguyễn Trãi"));
            Assert.That(_model.Bookings[0].AmountText, Is.EqualTo("5.000.000 đ"));
            Assert.That(_model.Bookings[0].CreatedAtText,
                Is.EqualTo(newest.CreatedAt.ToLocalTime().ToString("dd/MM/yyyy HH:mm", System.Globalization.CultureInfo.InvariantCulture)));
            Assert.That(_model.IsListVisible, Is.True);
            Assert.That(_model.IsLoadingVisible, Is.False);
        });
    }

    [TestCase(BookingStatus.PendingPayment, "Đang chờ thanh toán")]
    [TestCase(BookingStatus.Deposited, "Đã đặt cọc thành công")]
    [TestCase(BookingStatus.Cancelled, "Đã hủy")]
    [TestCase(BookingStatus.Expired, "Đã hết hạn")]
    [TestCase((BookingStatus)99, "Chưa xác định trạng thái")]
    public void StatusText_ForServerState_LabelsAccurately(BookingStatus status, string expected)
    {
        var item = new MyBookingItem(Booking(status));

        Assert.That(item.StatusText, Is.EqualTo(expected));
    }

    [TestCase(PaymentStatus.Refunded, "Đã hủy · Đã hoàn tiền")]
    [TestCase(PaymentStatus.Failed, "Đã hủy")]
    [TestCase(PaymentStatus.Pending, "Đã hủy")]
    [TestCase(PaymentStatus.Succeeded, "Đã hủy")]
    [TestCase(null, "Đã hủy")]
    public void StatusText_WhenCancelled_DistinguishesRefundFromOrdinaryCancellation(
        PaymentStatus? paymentStatus, string expected)
    {
        var item = new MyBookingItem(Booking(BookingStatus.Cancelled) with { PaymentStatus = paymentStatus });

        Assert.That(item.StatusText, Is.EqualTo(expected));
    }

    [TestCase(BookingStatus.PendingPayment)]
    [TestCase(BookingStatus.Deposited)]
    [TestCase(BookingStatus.Expired)]
    public void StatusText_WhenRefundedPaymentButBookingNotCancelled_DoesNotClaimRefund(BookingStatus status)
    {
        var item = new MyBookingItem(Booking(status) with { PaymentStatus = PaymentStatus.Refunded });

        Assert.That(item.StatusText, Does.Not.Contain("hoàn tiền"));
    }

    [Test]
    public async Task LoadAsync_WhenCancelledRefundedAfterRefresh_ReplacesDepositAndKeepsAmount()
    {
        var booking = Booking(BookingStatus.Deposited) with { PaymentStatus = PaymentStatus.Succeeded };
        _client.Results = [booking];
        await _model.LoadCommand.ExecuteAsync(null);
        _client.Results = [booking with { Status = BookingStatus.Cancelled, PaymentStatus = PaymentStatus.Refunded }];

        await _model.LoadCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_model.Bookings, Has.Count.EqualTo(1));
            Assert.That(_model.Bookings[0].BookingId, Is.EqualTo(booking.BookingId));
            Assert.That(_model.Bookings[0].StatusText, Is.EqualTo("Đã hủy · Đã hoàn tiền"));
            Assert.That(_model.Bookings[0].AmountText, Is.EqualTo("5.000.000 đ"));
        });
    }

    [Test]
    public async Task LoadAsync_WhenEmpty_ShowsEmptyState()
    {
        await _model.LoadCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_model.State, Is.EqualTo(MyBookingsState.Empty));
            Assert.That(_model.IsListVisible, Is.True);
            Assert.That(_model.Bookings, Is.Empty);
            Assert.That(_model.IsErrorVisible, Is.False);
        });
    }

    [Test]
    public async Task LoadAsync_WhenRefreshed_ReplacesPendingStatusAndEndsRefresh()
    {
        var pending = Booking(BookingStatus.PendingPayment);
        _client.Results = [pending];
        await _model.LoadCommand.ExecuteAsync(null);
        _client.Results = [pending with { Status = BookingStatus.Deposited, PaymentStatus = PaymentStatus.Succeeded }];
        _model.IsRefreshing = true;

        await _model.LoadCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_client.CallCount, Is.EqualTo(2));
            Assert.That(_model.Bookings, Has.Count.EqualTo(1));
            Assert.That(_model.Bookings[0].StatusText, Is.EqualTo("Đã đặt cọc thành công"));
            Assert.That(_model.IsRefreshing, Is.False);
        });
    }

    [Test]
    public async Task LoadAsync_WhenSignedOut_DoesNotCallApiAndOffersSignIn()
    {
        _tokens.AccessToken = null;

        await _model.LoadCommand.ExecuteAsync(null);
        await _model.SignInCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_model.IsSignedOutVisible, Is.True);
            Assert.That(_model.Message, Does.Contain("Đăng nhập"));
            Assert.That(_client.CallCount, Is.Zero);
            Assert.That(_navigation.SignInCount, Is.EqualTo(1));
            Assert.That(_model.Bookings, Is.Empty);
            Assert.That(_model.IsRefreshing, Is.False);
        });
    }

    [Test]
    public async Task LoadAsync_WhenUnauthorized_ClearsPreviousCardsAndShowsSessionExpired()
    {
        _client.Results = [Booking(BookingStatus.Deposited)];
        await _model.LoadCommand.ExecuteAsync(null);
        _client.Fetch = _ => throw new ApiException(HttpStatusCode.Unauthorized, "Unauthorized", "unauthorized");
        _model.IsRefreshing = true;

        await _model.LoadCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_model.IsSignedOutVisible, Is.True);
            Assert.That(_model.Message, Does.Contain("hết hạn"));
            Assert.That(_model.Bookings, Is.Empty);
            Assert.That(_model.IsRefreshing, Is.False);
            Assert.That(_errors.Exceptions, Is.Empty);
        });
    }

    [Test]
    public async Task LoadAsync_WhenOffline_ShowsErrorAndCanRetry()
    {
        var error = new HttpRequestException("Offline");
        _client.Fetch = _ => throw error;

        await _model.LoadCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_model.IsErrorVisible, Is.True);
            Assert.That(_model.Message, Does.Contain("Kiểm tra kết nối"));
            Assert.That(_model.IsRefreshing, Is.False);
            Assert.That(_model.IsBusy, Is.False);
            Assert.That(_errors.Exceptions, Is.EqualTo(new[] { error }));
        });

        _client.Fetch = null;
        _client.Results = [Booking(BookingStatus.Deposited)];
        await _model.LoadCommand.ExecuteAsync(null);
        Assert.Multiple(() =>
        {
            Assert.That(_model.State, Is.EqualTo(MyBookingsState.Content));
            Assert.That(_model.Message, Is.Empty);
        });
    }

    [Test]
    public async Task OpenBookingAsync_WhenTappedTwice_OpensBookingIdOnlyOnce()
    {
        var booking = Booking(BookingStatus.PendingPayment);
        _client.Results = [booking];
        await _model.LoadCommand.ExecuteAsync(null);
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _navigation.NavigateTask = completion.Task;
        var item = _model.Bookings[0];

        var first = _model.OpenBookingCommand.ExecuteAsync(item);
        try
        {
            await _model.OpenBookingCommand.ExecuteAsync(item);
            Assert.That(_navigation.BookingIds, Is.EqualTo(new[] { booking.BookingId }));
        }
        finally
        {
            completion.SetResult();
            await first;
        }
    }

    [Test]
    public async Task OpenBookingAsync_WhenItemWasCleared_DoesNotNavigate()
    {
        _client.Results = [Booking(BookingStatus.Deposited)];
        await _model.LoadCommand.ExecuteAsync(null);
        var item = _model.Bookings[0];
        await _auth.SignOutAsync();

        await _model.OpenBookingCommand.ExecuteAsync(item);
        await _model.OpenBookingCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_model.Bookings, Is.Empty);
            Assert.That(_model.IsSignedOutVisible, Is.True);
            Assert.That(_navigation.BookingIds, Is.Empty);
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task SessionChanged_WithLateOldResponse_DoesNotLeakPreviousAccount(bool oldRequestFails)
    {
        var oldResponse = new TaskCompletionSource<IReadOnlyList<BookingDetailDto>>(TaskCreationOptions.RunContinuationsAsynchronously);
        _client.Fetch = _ => oldResponse.Task; // Deliberately ignores cancellation.
        var oldLoad = _model.LoadCommand.ExecuteAsync(null);
        await _auth.SignOutAsync();
        Assert.Multiple(() =>
        {
            Assert.That(_model.IsSignedOutVisible, Is.True);
            Assert.That(_client.LastToken.IsCancellationRequested, Is.True);
        });
        var current = Booking(BookingStatus.PendingPayment);
        _client.Fetch = null;
        _client.Results = [current];

        await _auth.SignInAsync("second@example.test", "password");
        await _model.LoadCommand.ExecutionTask!;
        if (oldRequestFails)
            oldResponse.SetException(new ApiException(HttpStatusCode.Unauthorized, "Old session", "unauthorized"));
        else
            oldResponse.SetResult([Booking(BookingStatus.Deposited)]);
        await oldLoad;

        Assert.Multiple(() =>
        {
            Assert.That(_model.State, Is.EqualTo(MyBookingsState.Content));
            Assert.That(_model.Bookings.Select(item => item.BookingId), Is.EqualTo(new[] { current.BookingId }));
            Assert.That(_model.Message, Is.Empty);
            Assert.That(_model.IsBusy, Is.False);
            Assert.That(_errors.Exceptions, Is.Empty);
        });
    }

    [Test]
    public async Task SessionChanged_WhenSigningInWithoutSignOut_ClearsPreviousCardsBeforeResponse()
    {
        _client.Results = [Booking(BookingStatus.Deposited)];
        await _model.LoadCommand.ExecuteAsync(null);
        var nextResponse = new TaskCompletionSource<IReadOnlyList<BookingDetailDto>>(TaskCreationOptions.RunContinuationsAsynchronously);
        _client.Fetch = _ => nextResponse.Task;

        await _auth.SignInAsync("next@example.test", "password");
        var load = _model.LoadCommand.ExecutionTask!;
        try
        {
            Assert.Multiple(() =>
            {
                Assert.That(_model.Bookings, Is.Empty);
                Assert.That(_model.IsLoadingVisible, Is.True);
            });
        }
        finally
        {
            nextResponse.SetResult([]);
            await load;
        }
        Assert.That(_model.State, Is.EqualTo(MyBookingsState.Empty));
    }

    [Test]
    public async Task SessionChanged_WhenUiDispatchDelayed_DoesNotCancelDisposedRequest()
    {
        var uiContext = new QueuedSynchronizationContext();
        var originalContext = SynchronizationContext.Current;
        MyBookingsViewModel model;
        try
        {
            SynchronizationContext.SetSynchronizationContext(uiContext);
            model = new MyBookingsViewModel(_client, _auth, _navigation, _errors);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(originalContext);
        }
        model.AttachAuthSession();
        var response = new TaskCompletionSource<IReadOnlyList<BookingDetailDto>>(TaskCreationOptions.RunContinuationsAsynchronously);
        _client.Fetch = _ => response.Task;
        var load = model.LoadCommand.ExecuteAsync(null);

        try
        {
            await _auth.SignOutAsync(); // Invalidate immediately, but leave the UI callback queued.
            response.SetResult([Booking(BookingStatus.Deposited)]);
            await load;
            Assert.That(model.Bookings, Is.Empty);

            uiContext.Drain();

            Assert.Multiple(() =>
            {
                Assert.That(model.IsSignedOutVisible, Is.True);
                Assert.That(model.IsBusy, Is.False);
                Assert.That(model.Bookings, Is.Empty);
            });
        }
        finally
        {
            response.TrySetResult([]);
            await load;
            model.DetachAuthSession();
        }
    }

    [Test]
    public async Task DetachAuthSession_WithLateResponse_ClearsAndReloadsOnNextAppearance()
    {
        var oldResponse = new TaskCompletionSource<IReadOnlyList<BookingDetailDto>>(TaskCreationOptions.RunContinuationsAsynchronously);
        _client.Fetch = _ => oldResponse.Task;
        var oldLoad = _model.LoadCommand.ExecuteAsync(null);

        _model.DetachAuthSession();
        oldResponse.SetResult([Booking(BookingStatus.Deposited)]);
        await oldLoad;
        Assert.That(_model.Bookings, Is.Empty);

        _client.Fetch = null;
        _model.AttachAuthSession();
        await _model.LoadCommand.ExecuteAsync(null);
        Assert.Multiple(() =>
        {
            Assert.That(_model.State, Is.EqualTo(MyBookingsState.Empty));
            Assert.That(_client.CallCount, Is.EqualTo(2));
        });
    }

    [Test]
    public async Task LoadCommand_PopulatesSummaryCountsAndFiltersBookingsByStatus()
    {
        var deposited = Booking(BookingStatus.Deposited) with
        {
            PaymentStatus = PaymentStatus.Succeeded,
            CreatedAt = new DateTime(2026, 12, 4, 8, 0, 0, DateTimeKind.Utc)
        };
        var pending = Booking(BookingStatus.PendingPayment) with
        {
            PaymentStatus = PaymentStatus.Pending,
            CreatedAt = new DateTime(2026, 12, 3, 8, 0, 0, DateTimeKind.Utc)
        };
        var cancelled = Booking(BookingStatus.Cancelled) with
        {
            PaymentStatus = PaymentStatus.Failed,
            CreatedAt = new DateTime(2026, 12, 2, 8, 0, 0, DateTimeKind.Utc)
        };
        var expired = Booking(BookingStatus.Expired) with
        {
            PaymentStatus = PaymentStatus.Expired,
            CreatedAt = new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc)
        };
        _client.Results = [deposited, pending, cancelled, expired];

        await _model.LoadCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_model.HasBookings, Is.True);
            Assert.That(_model.TotalCount, Is.EqualTo(4));
            Assert.That(_model.DepositedCount, Is.EqualTo(1));
            Assert.That(_model.PendingCount, Is.EqualTo(1));
            Assert.That(_model.SelectedFilter, Is.EqualTo(BookingFilter.All));
            Assert.That(_model.IsAllFilterSelected, Is.True);
            Assert.That(_model.FilteredBookings.Select(b => b.BookingId),
                Is.EqualTo(new[] { deposited.BookingId, pending.BookingId, cancelled.BookingId, expired.BookingId }));
            Assert.That(_model.FilteredBookings[0].IsDeposited, Is.True);
            Assert.That(_model.FilteredBookings[0].ActionButtonText, Is.EqualTo("Xem chi tiết ›"));
            Assert.That(_model.FilteredBookings[1].IsPending, Is.True);
            Assert.That(_model.FilteredBookings[1].ActionButtonText, Is.EqualTo("Thanh toán ngay ›"));
        });

        _model.SelectFilterCommand.Execute("Deposited");
        Assert.Multiple(() =>
        {
            Assert.That(_model.SelectedFilter, Is.EqualTo(BookingFilter.Deposited));
            Assert.That(_model.IsDepositedFilterSelected, Is.True);
            Assert.That(_model.FilteredBookings.Select(b => b.BookingId), Is.EqualTo(new[] { deposited.BookingId }));
        });

        _model.SelectFilterCommand.Execute("Pending");
        Assert.Multiple(() =>
        {
            Assert.That(_model.SelectedFilter, Is.EqualTo(BookingFilter.Pending));
            Assert.That(_model.IsPendingFilterSelected, Is.True);
            Assert.That(_model.FilteredBookings.Select(b => b.BookingId), Is.EqualTo(new[] { pending.BookingId }));
        });

        _model.SelectFilterCommand.Execute("Closed");
        Assert.Multiple(() =>
        {
            Assert.That(_model.SelectedFilter, Is.EqualTo(BookingFilter.Closed));
            Assert.That(_model.IsClosedFilterSelected, Is.True);
            Assert.That(_model.FilteredBookings.Select(b => b.BookingId),
                Is.EqualTo(new[] { cancelled.BookingId, expired.BookingId }));
        });

        _model.SelectFilterCommand.Execute("All");
        Assert.Multiple(() =>
        {
            Assert.That(_model.SelectedFilter, Is.EqualTo(BookingFilter.All));
            Assert.That(_model.FilteredBookings, Has.Count.EqualTo(4));
        });
    }

    private static BookingDetailDto Booking(BookingStatus status)
    {
        var createdAt = new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);
        return new BookingDetailDto(Guid.NewGuid(), Guid.NewGuid(), "Phòng gần trường", "12 Nguyễn Trãi",
            5_000_000, "VND", status, PaymentStatus.Pending, "reference", createdAt, createdAt.AddMinutes(15), null);
    }

    private sealed class QueuedSynchronizationContext : SynchronizationContext
    {
        private readonly Queue<Action> _callbacks = new();
        public override void Post(SendOrPostCallback callback, object? state)
            => _callbacks.Enqueue(() => callback(state));
        public void Drain()
        {
            while (_callbacks.TryDequeue(out var callback))
                callback();
        }
    }

    private sealed class FakePaymentsClient : IBookingPaymentsApiClient
    {
        public IReadOnlyList<BookingDetailDto> Results { get; set; } = [];
        public Func<CancellationToken, Task<IReadOnlyList<BookingDetailDto>>>? Fetch { get; set; }
        public int CallCount { get; private set; }
        public CancellationToken LastToken { get; private set; }
        public Task<IReadOnlyList<BookingDetailDto>> GetBookingsAsync(CancellationToken cancellationToken = default)
        {
            CallCount++;
            LastToken = cancellationToken;
            return Fetch?.Invoke(cancellationToken) ?? Task.FromResult(Results);
        }
        public Task<DepositCheckoutDto> CreateBookingAsync(Guid listingId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<DepositCheckoutDto> CreateDemoBookingAsync(Guid listingId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<DepositCheckoutDto> ResumeBookingCheckoutAsync(Guid bookingId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<BookingDetailDto> CancelBookingAsync(Guid bookingId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<BookingDetailDto> CancelDemoBookingAsync(Guid bookingId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<BookingDetailDto?> GetBookingAsync(Guid bookingId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }

    private sealed class FakeNavigationService : INavigationService
    {
        public List<Guid> BookingIds { get; } = [];
        public int SignInCount { get; private set; }
        public Task NavigateTask { get; set; } = Task.CompletedTask;
        public Task GoToBookingDetailAsync(Guid bookingId, string? paymentResult = null)
        {
            BookingIds.Add(bookingId);
            return NavigateTask;
        }
        public Task GoToLoginAsync()
        {
            SignInCount++;
            return NavigateTask;
        }
        public Task GoToRoomDetailAsync(Guid listingId) => Task.CompletedTask;
        public Task GoToRegisterAsync() => Task.CompletedTask;
        public Task GoToRoleRootAsync(AppUserRole? role) => Task.CompletedTask;
        public Task GoToListingEditorAsync(Guid? listingId = null) => Task.CompletedTask;
        public Task GoToDirectionsAsync(double destinationLat, double destinationLng, double? originLat, double? originLng)
            => Task.CompletedTask;
        public Task GoToComparisonAsync() => Task.CompletedTask;
        public Task GoBackAsync() => Task.CompletedTask;
    }

    private sealed class FakeErrorHandler : IErrorHandler
    {
        public List<Exception> Exceptions { get; } = [];
        public void HandleError(Exception ex) => Exceptions.Add(ex);
    }

    private sealed class FakeTokenStore : ITokenStore
    {
        public string? AccessToken { get; set; }
        public Task<string?> GetAccessTokenAsync(CancellationToken cancellationToken = default) => Task.FromResult(AccessToken);
        public Task<AppUserRole?> GetRoleAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<AppUserRole?>(AppUserRole.Student);
        public Task SaveAsync(string accessToken, DateTime expiresAt, AppUserRole role, CancellationToken cancellationToken = default)
        {
            AccessToken = accessToken;
            return Task.CompletedTask;
        }
        public Task ClearAsync(CancellationToken cancellationToken = default)
        {
            AccessToken = null;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeAuthClient : IAuthApiClient
    {
        public Task<LoginResponse?> LoginAsync(LoginRequest request, CancellationToken cancellationToken = default)
            => Task.FromResult<LoginResponse?>(new LoginResponse("second-session", DateTime.UtcNow.AddDays(1), "Renter", "student"));
        public Task LogoutAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<LoginResponse?> DemoLoginAsync(CancellationToken cancellationToken = default) => Task.FromResult<LoginResponse?>(null);
        public Task<RegisterChallengeResponse> BeginRegistrationAsync(RegisterRequest request, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<LoginResponse> VerifyRegistrationAsync(VerifyRegistrationRequest request, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }
}
