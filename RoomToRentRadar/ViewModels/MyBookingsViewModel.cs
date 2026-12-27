using System.Collections.ObjectModel;
using System.Globalization;
using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Services.Api;
using RoomToRentRadar.Services.Auth;
using RoomToRentRadar.Services.ErrorHandling;
using RoomToRentRadar.Services.Navigation;
using RoomToRentRadar.Shared.Payments;

namespace RoomToRentRadar.ViewModels;

public enum MyBookingsState
{
    Initial,
    Loading,
    Content,
    Empty,
    SignedOut,
    Error
}

public enum BookingFilter
{
    All,
    Deposited,
    Pending,
    Closed
}

public partial class MyBookingsViewModel : ObservableObject
{
    private readonly IBookingPaymentsApiClient _apiClient;
    private readonly AuthService _auth;
    private readonly INavigationService _navigation;
    private readonly IErrorHandler _errorHandler;
    private readonly SynchronizationContext? _uiContext;
    private CancellationTokenSource? _loadCancellation;
    private long _requestVersion;
    private bool _isAuthSubscribed;
    private bool _isNavigating;

    public MyBookingsViewModel(
        IBookingPaymentsApiClient apiClient,
        AuthService auth,
        INavigationService navigation,
        IErrorHandler errorHandler)
    {
        _apiClient = apiClient;
        _auth = auth;
        _navigation = navigation;
        _errorHandler = errorHandler;
        _uiContext = SynchronizationContext.Current;
    }

    [RelayCommand]
    private Task GoBackAsync() => _navigation.GoBackAsync();

    public ObservableCollection<MyBookingItem> Bookings { get; } = [];

    public ObservableCollection<MyBookingItem> FilteredBookings { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLoadingVisible))]
    [NotifyPropertyChangedFor(nameof(IsListVisible))]
    [NotifyPropertyChangedFor(nameof(IsSignedOutVisible))]
    [NotifyPropertyChangedFor(nameof(IsErrorVisible))]
    public partial MyBookingsState State { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAllFilterSelected))]
    [NotifyPropertyChangedFor(nameof(IsDepositedFilterSelected))]
    [NotifyPropertyChangedFor(nameof(IsPendingFilterSelected))]
    [NotifyPropertyChangedFor(nameof(IsClosedFilterSelected))]
    public partial BookingFilter SelectedFilter { get; set; } = BookingFilter.All;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBookings))]
    [NotifyPropertyChangedFor(nameof(EmptyTitleText))]
    [NotifyPropertyChangedFor(nameof(EmptySubtitleText))]
    public partial int TotalCount { get; set; }

    [ObservableProperty]
    public partial int DepositedCount { get; set; }

    [ObservableProperty]
    public partial int PendingCount { get; set; }

    [ObservableProperty] public partial bool IsBusy { get; set; }
    [ObservableProperty] public partial bool IsRefreshing { get; set; }
    [ObservableProperty] public partial string Message { get; set; } = string.Empty;

    public bool IsLoadingVisible => State is MyBookingsState.Initial or MyBookingsState.Loading;
    public bool IsListVisible => State is MyBookingsState.Content or MyBookingsState.Empty;
    public bool IsSignedOutVisible => State == MyBookingsState.SignedOut;
    public bool IsErrorVisible => State == MyBookingsState.Error;
    public bool HasBookings => TotalCount > 0;
    public string EmptyTitleText => HasBookings
        ? "Không có phòng ở trạng thái này"
        : "Bạn chưa có lượt đặt cọc nào";
    public string EmptySubtitleText => HasBookings
        ? "Hãy chọn bộ lọc khác để xem các lượt đặt cọc của bạn."
        : "Các lượt giữ chỗ sẽ xuất hiện tại đây khi bạn đặt cọc một phòng.";
    public bool IsAllFilterSelected => SelectedFilter == BookingFilter.All;
    public bool IsDepositedFilterSelected => SelectedFilter == BookingFilter.Deposited;
    public bool IsPendingFilterSelected => SelectedFilter == BookingFilter.Pending;
    public bool IsClosedFilterSelected => SelectedFilter == BookingFilter.Closed;

    partial void OnSelectedFilterChanged(BookingFilter value) => RebuildFilteredBookings();

    public void AttachAuthSession()
    {
        if (_isAuthSubscribed) return;
        _auth.SessionChanged += OnSessionChanged;
        _isAuthSubscribed = true;
    }

    public void DetachAuthSession()
    {
        if (_isAuthSubscribed)
        {
            _auth.SessionChanged -= OnSessionChanged;
            _isAuthSubscribed = false;
        }

        // Shell caches root pages. Do not retain a previous account's cards while hidden.
        ResetSessionState();
    }

    [RelayCommand]
    private void SelectFilter(string? filter)
    {
        if (Enum.TryParse<BookingFilter>(filter, ignoreCase: true, out var parsed))
        {
            SelectedFilter = parsed;
        }
    }

    // Request versions reject stale session responses even when clients ignore cancellation.
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task LoadAsync()
    {
        if (IsBusy) return;

        var version = Interlocked.Increment(ref _requestVersion);
        // Own cancellation so a coalesced refresh does not cancel the active AsyncRelayCommand.
        using var cancellation = new CancellationTokenSource();
        _loadCancellation = cancellation;
        var token = cancellation.Token;
        IsBusy = true;
        IsRefreshing = IsListVisible;
        Message = string.Empty;
        if (!IsListVisible)
            State = MyBookingsState.Loading;

        try
        {
            var signedIn = await _auth.IsSignedInAsync(token);
            if (!IsCurrentRequest(version, token)) return;
            if (!signedIn)
            {
                ShowSignedOut("Đăng nhập để xem các lượt đặt cọc của bạn.");
                return;
            }

            var bookings = await _apiClient.GetBookingsAsync(token);
            if (!IsCurrentRequest(version, token)) return;

            Bookings.Clear();
            foreach (var booking in bookings.OrderByDescending(item => item.CreatedAt))
                Bookings.Add(new MyBookingItem(booking));

            SyncDerivedCollections();
            State = Bookings.Count == 0 ? MyBookingsState.Empty : MyBookingsState.Content;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            if (version == Volatile.Read(ref _requestVersion))
            {
                ClearBookings();
                Message = "Đã dừng tải danh sách. Vui lòng thử lại.";
                State = MyBookingsState.Error;
            }
        }
        catch (ApiException ex) when (ex.StatusCode == HttpStatusCode.Unauthorized)
        {
            if (IsCurrentRequest(version, token))
                ShowSignedOut("Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại.");
        }
        catch (Exception ex)
        {
            if (!IsCurrentRequest(version, token)) return;
            ClearBookings();
            Message = "Chưa tải được danh sách đặt cọc. Kiểm tra kết nối rồi thử lại.";
            State = MyBookingsState.Error;
            _errorHandler.HandleError(ex);
        }
        finally
        {
            if (ReferenceEquals(_loadCancellation, cancellation))
                _loadCancellation = null;

            if (version == Volatile.Read(ref _requestVersion))
            {
                IsBusy = false;
                IsRefreshing = false;
            }
        }
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task OpenBookingAsync(MyBookingItem? item)
    {
        if (item is null || !Bookings.Contains(item) || State != MyBookingsState.Content || _isNavigating)
            return;

        _isNavigating = true;
        try
        {
            await _navigation.GoToBookingDetailAsync(item.BookingId);
        }
        catch (Exception ex)
        {
            _errorHandler.HandleError(ex);
        }
        finally
        {
            _isNavigating = false;
        }
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task SignInAsync()
    {
        if (_isNavigating) return;
        _isNavigating = true;
        try
        {
            await _navigation.GoToLoginAsync();
        }
        catch (Exception ex)
        {
            _errorHandler.HandleError(ex);
        }
        finally
        {
            _isNavigating = false;
        }
    }

    private bool IsCurrentRequest(long version, CancellationToken token)
        => version == Volatile.Read(ref _requestVersion) && !token.IsCancellationRequested;

    private void OnSessionChanged(object? sender, EventArgs e)
    {
        // Invalidate before posting to the UI thread, so an old response cannot win the race.
        Interlocked.Increment(ref _requestVersion);
        if (_uiContext is not null && SynchronizationContext.Current != _uiContext)
            _uiContext.Post(_ => HandleSessionChanged(), null);
        else
            HandleSessionChanged();
    }

    private void HandleSessionChanged()
    {
        ResetSessionState();
        if (!_isAuthSubscribed) return;
        if (_auth.IsSignedIn)
            LoadCommand.Execute(null);
        else
            ShowSignedOut("Đăng nhập để xem các lượt đặt cọc của bạn.");
    }

    private void ResetSessionState()
    {
        // Also invalidate a refresh started while a session-change callback was queued.
        Interlocked.Increment(ref _requestVersion);
        _loadCancellation?.Cancel();
        _loadCancellation = null;
        ClearBookings();
        SelectedFilter = BookingFilter.All;
        Message = string.Empty;
        IsBusy = false;
        IsRefreshing = false;
        State = MyBookingsState.Initial;
    }

    private void ShowSignedOut(string message)
    {
        ClearBookings();
        Message = message;
        State = MyBookingsState.SignedOut;
    }

    private void ClearBookings()
    {
        Bookings.Clear();
        SyncDerivedCollections();
    }

    private void SyncDerivedCollections()
    {
        TotalCount = Bookings.Count;
        DepositedCount = Bookings.Count(item => item.IsDeposited);
        PendingCount = Bookings.Count(item => item.IsPending);
        RebuildFilteredBookings();
    }

    private void RebuildFilteredBookings()
    {
        FilteredBookings.Clear();
        foreach (var item in Bookings)
        {
            var matches = SelectedFilter switch
            {
                BookingFilter.Deposited => item.IsDeposited,
                BookingFilter.Pending => item.IsPending,
                BookingFilter.Closed => item.IsClosed,
                _ => true
            };

            if (matches)
                FilteredBookings.Add(item);
        }
    }
}

public sealed record MyBookingItem(BookingDetailDto Booking)
{
    public Guid BookingId => Booking.BookingId;
    public string ListingTitle => Booking.ListingTitle;
    public string ListingAddress => Booking.ListingAddress;
    public string AmountText => $"{Booking.Amount.ToString("N0", CultureInfo.GetCultureInfo("vi-VN"))} đ";
    public string CreatedAtText => Booking.CreatedAt.ToLocalTime().ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
    public string OpenAccessibilityText => $"Xem chi tiết đặt cọc: {ListingTitle}";
    public bool IsDeposited => Booking.Status == BookingStatus.Deposited;
    public bool IsPending => Booking.Status == BookingStatus.PendingPayment;
    public bool IsRefunded => Booking.Status == BookingStatus.Cancelled && Booking.PaymentStatus == PaymentStatus.Refunded;
    public bool IsClosed => Booking.Status is BookingStatus.Cancelled or BookingStatus.Expired;
    public bool IsSuccessTone => IsDeposited || IsRefunded;
    public bool IsNeutralClosedTone => IsClosed && !IsRefunded;
    public string ActionButtonText => IsPending ? "Thanh toán ngay ›" : "Xem chi tiết ›";
    public string ShortExpiresText => IsPending
        ? $"Hạn: {Booking.ExpiresAt.ToLocalTime().ToString("HH:mm dd/MM", CultureInfo.InvariantCulture)}"
        : string.Empty;
    public bool HasShortExpiresText => IsPending;
    public string StatusText => Booking.Status switch
    {
        BookingStatus.PendingPayment => "Đang chờ thanh toán",
        BookingStatus.Deposited => "Đã đặt cọc thành công",
        BookingStatus.Cancelled when Booking.PaymentStatus == PaymentStatus.Refunded => "Đã hủy · Đã hoàn tiền",
        BookingStatus.Cancelled => "Đã hủy",
        BookingStatus.Expired => "Đã hết hạn",
        _ => "Chưa xác định trạng thái"
    };
}
