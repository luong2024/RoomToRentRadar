using System.Globalization;
using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Services.Api;
using RoomToRentRadar.Services.ErrorHandling;
using RoomToRentRadar.Services.Interactions;
using RoomToRentRadar.Services.Navigation;
using RoomToRentRadar.Services.Payments;
using RoomToRentRadar.Shared.Payments;

namespace RoomToRentRadar.ViewModels;

public enum BookingDetailState
{
    Initial,
    Loading,
    Content,
    NotFound,
    Error
}

public partial class BookingDetailViewModel : ObservableObject, IQueryAttributable
{
    public const string BookingIdQueryKey = "id";
    public const string PaymentResultQueryKey = "result";
    public const string ProcessingResult = "processing";
    public const string InvalidResult = "invalid";

    private readonly IBookingPaymentsApiClient _apiClient;
    private readonly ISePayCheckoutStore _sePayCheckoutStore;
    private readonly INavigationService _navigationService;
    private readonly IErrorHandler _errorHandler;
    private readonly IAlertPrompt _alertPrompt;

    private Guid? _bookingId;
    private string? _paymentResult;
    private long _requestVersion;
    private CancellationTokenSource? _loadCancellation;
    private CancellationTokenSource? _cancelCancellation;
    private CancellationTokenSource? _resumeCancellation;
    private bool _isOpeningBookings;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLoadingVisible))]
    [NotifyPropertyChangedFor(nameof(IsContentVisible))]
    [NotifyPropertyChangedFor(nameof(IsNotFoundVisible))]
    [NotifyPropertyChangedFor(nameof(IsErrorVisible))]
    [NotifyPropertyChangedFor(nameof(IsDeposited))]
    [NotifyPropertyChangedFor(nameof(IsRefunded))]
    [NotifyPropertyChangedFor(nameof(IsCancelSuccessVisible))]
    [NotifyPropertyChangedFor(nameof(IsRefreshButtonVisible))]
    [NotifyPropertyChangedFor(nameof(IsStatusPanelVisible))]
    [NotifyPropertyChangedFor(nameof(IsInvalidReturnVisible))]
    [NotifyPropertyChangedFor(nameof(IsCancelBookingVisible))]
    [NotifyPropertyChangedFor(nameof(IsCancelEnabled))]
    [NotifyPropertyChangedFor(nameof(IsPayNowVisible))]
    [NotifyPropertyChangedFor(nameof(IsPayNowEnabled))]
    [NotifyPropertyChangedFor(nameof(IsRefreshEnabled))]
    [NotifyCanExecuteChangedFor(nameof(LoadCommand))]
    [NotifyCanExecuteChangedFor(nameof(CancelBookingCommand))]
    [NotifyCanExecuteChangedFor(nameof(PayNowCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenBookingsCommand))]
    public partial BookingDetailState State { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDeposited))]
    [NotifyPropertyChangedFor(nameof(IsRefunded))]
    [NotifyPropertyChangedFor(nameof(IsCancelSuccessVisible))]
    [NotifyPropertyChangedFor(nameof(IsRefreshButtonVisible))]
    [NotifyPropertyChangedFor(nameof(IsStatusPanelVisible))]
    [NotifyPropertyChangedFor(nameof(IsInvalidReturnVisible))]
    [NotifyPropertyChangedFor(nameof(IsCancelBookingVisible))]
    [NotifyPropertyChangedFor(nameof(IsCancelEnabled))]
    [NotifyCanExecuteChangedFor(nameof(CancelBookingCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenBookingsCommand))]
    public partial BookingDetailDto? Booking { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCancelEnabled))]
    [NotifyPropertyChangedFor(nameof(IsPayNowEnabled))]
    [NotifyPropertyChangedFor(nameof(IsRefreshEnabled))]
    [NotifyPropertyChangedFor(nameof(IsNavigationEnabled))]
    [NotifyCanExecuteChangedFor(nameof(CancelBookingCommand))]
    [NotifyCanExecuteChangedFor(nameof(PayNowCommand))]
    [NotifyCanExecuteChangedFor(nameof(LoadCommand))]
    [NotifyCanExecuteChangedFor(nameof(GoBackCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenBookingsCommand))]
    [NotifyCanExecuteChangedFor(nameof(SignInCommand))]
    public partial bool IsCancelling { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPayNowEnabled))]
    [NotifyPropertyChangedFor(nameof(IsRefreshEnabled))]
    [NotifyPropertyChangedFor(nameof(IsNavigationEnabled))]
    [NotifyPropertyChangedFor(nameof(IsCancelEnabled))]
    [NotifyCanExecuteChangedFor(nameof(PayNowCommand))]
    [NotifyCanExecuteChangedFor(nameof(LoadCommand))]
    [NotifyCanExecuteChangedFor(nameof(GoBackCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenBookingsCommand))]
    [NotifyCanExecuteChangedFor(nameof(SignInCommand))]
    [NotifyCanExecuteChangedFor(nameof(CancelBookingCommand))]
    public partial bool IsResumingPayment { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPayNowErrorVisible))]
    public partial string PayNowErrorMessage { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCancelErrorVisible))]
    [NotifyPropertyChangedFor(nameof(IsCancelEnabled))]
    [NotifyCanExecuteChangedFor(nameof(CancelBookingCommand))]
    public partial string CancelErrorMessage { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCancelSuccessVisible))]
    [NotifyCanExecuteChangedFor(nameof(OpenBookingsCommand))]
    public partial string CancelSuccessMessage { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SignInCommand))]
    public partial bool IsSignInRequired { get; set; }

    [ObservableProperty]
    public partial string ListingTitleText { get; set; }

    [ObservableProperty]
    public partial string ListingAddressText { get; set; }

    [ObservableProperty]
    public partial string StatusDisplayText { get; set; }

    [ObservableProperty]
    public partial string StatusNoteText { get; set; }

    [ObservableProperty]
    public partial string PaymentStatusText { get; set; }

    [ObservableProperty]
    public partial string AmountDisplayText { get; set; }

    [ObservableProperty]
    public partial string TxnRefText { get; set; }

    [ObservableProperty]
    public partial string CreatedAtText { get; set; }

    [ObservableProperty]
    public partial string ExpiresAtText { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsProcessingReturnVisible))]
    [NotifyPropertyChangedFor(nameof(IsPayNowVisible))]
    [NotifyPropertyChangedFor(nameof(IsPayNowEnabled))]
    [NotifyPropertyChangedFor(nameof(IsCancelBookingVisible))]
    [NotifyPropertyChangedFor(nameof(IsCancelEnabled))]
    [NotifyCanExecuteChangedFor(nameof(PayNowCommand))]
    [NotifyCanExecuteChangedFor(nameof(CancelBookingCommand))]
    public partial bool IsPendingPayment { get; set; }

    public BookingDetailViewModel(
        IBookingPaymentsApiClient apiClient,
        ISePayCheckoutStore sePayCheckoutStore,
        INavigationService navigationService,
        IErrorHandler errorHandler,
        IAlertPrompt alertPrompt)
    {
        _apiClient = apiClient;
        _sePayCheckoutStore = sePayCheckoutStore;
        _navigationService = navigationService;
        _errorHandler = errorHandler;
        _alertPrompt = alertPrompt;
        ListingTitleText = string.Empty;
        ListingAddressText = string.Empty;
        StatusDisplayText = string.Empty;
        StatusNoteText = string.Empty;
        PaymentStatusText = string.Empty;
        AmountDisplayText = string.Empty;
        TxnRefText = string.Empty;
        CreatedAtText = string.Empty;
        ExpiresAtText = string.Empty;
    }

    public bool IsLoadingVisible => State is BookingDetailState.Initial or BookingDetailState.Loading;

    public bool IsContentVisible => State == BookingDetailState.Content;

    public bool IsNotFoundVisible => State == BookingDetailState.NotFound;

    public bool IsErrorVisible => State == BookingDetailState.Error;

    public bool IsProcessingReturnVisible =>
        IsPendingPayment
        && string.Equals(_paymentResult, ProcessingResult, StringComparison.OrdinalIgnoreCase);

    public bool IsInvalidReturnVisible =>
        !IsRefunded && !IsDeposited && string.Equals(_paymentResult, InvalidResult, StringComparison.OrdinalIgnoreCase);

    public bool IsDeposited => IsContentVisible
        && Booking is { Status: BookingStatus.Deposited };

    public bool IsRefunded => IsContentVisible
        && Booking is { Status: BookingStatus.Cancelled, PaymentStatus: PaymentStatus.Refunded };

    public bool IsRefreshButtonVisible => IsContentVisible && !IsDeposited && !IsRefunded;

    public bool IsStatusPanelVisible => IsContentVisible && !IsRefunded && !IsDeposited;

    public bool IsCancelBookingVisible =>
        IsContentVisible
        && Booking is { Status: BookingStatus.PendingPayment or BookingStatus.Deposited } booking
        && booking.BookingId == _bookingId;

    // After an uncertain or rejected request, read server state before allowing another attempt.
    public bool IsCancelEnabled => IsCancelBookingVisible && !IsCancelling && !IsResumingPayment && !IsCancelErrorVisible;
    public bool IsCancelErrorVisible => !string.IsNullOrEmpty(CancelErrorMessage);
    public bool IsCancelSuccessVisible => IsContentVisible && !IsRefunded && !string.IsNullOrEmpty(CancelSuccessMessage);
    public bool IsPayNowVisible => IsContentVisible && IsPendingPayment;
    public bool IsPayNowEnabled => IsPayNowVisible && !IsResumingPayment && !IsCancelling;
    public bool IsPayNowErrorVisible => !string.IsNullOrEmpty(PayNowErrorMessage);
    public bool IsRefreshEnabled => _bookingId.HasValue && State != BookingDetailState.Loading && !IsCancelling && !IsResumingPayment;
    public bool IsNavigationEnabled => !IsCancelling && !IsResumingPayment;

    private bool CanOpenBookings() => (IsRefunded || IsDeposited || IsCancelSuccessVisible) && IsNavigationEnabled && !_isOpeningBookings;
    private bool CanSignIn() => IsSignInRequired && IsNavigationEnabled;

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        Guid? nextId = query.TryGetValue(BookingIdQueryKey, out var value)
            && Guid.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), out var bookingId)
            ? bookingId
            : null;

        if (_bookingId != nextId)
        {
            // Invalidate before cancellation: even a client ignoring the token cannot publish stale results.
            Interlocked.Increment(ref _requestVersion);
            _loadCancellation?.Cancel();
            _cancelCancellation?.Cancel();
            _resumeCancellation?.Cancel();
            _bookingId = nextId;
            Booking = null;
            IsPendingPayment = false;
            CancelErrorMessage = string.Empty;
            CancelSuccessMessage = string.Empty;
            PayNowErrorMessage = string.Empty;
            IsSignInRequired = false;
            IsCancelling = false;
            IsResumingPayment = false;
            State = BookingDetailState.Initial;
        }

        _paymentResult = query.TryGetValue(PaymentResultQueryKey, out var result)
            ? Convert.ToString(result, CultureInfo.InvariantCulture)
            : null;
        OnPropertyChanged(nameof(IsProcessingReturnVisible));
        OnPropertyChanged(nameof(IsInvalidReturnVisible));
        OnPropertyChanged(nameof(IsRefreshEnabled));
        LoadCommand.NotifyCanExecuteChanged();

        if (!nextId.HasValue)
            State = BookingDetailState.NotFound;
        else if (State == BookingDetailState.Initial)
            LoadCommand.Execute(null);
    }

    [RelayCommand(AllowConcurrentExecutions = false, CanExecute = nameof(IsRefreshEnabled))]
    private async Task LoadAsync()
    {
        if (_bookingId is not { } bookingId || !IsRefreshEnabled)
            return;

        var version = Interlocked.Increment(ref _requestVersion);
        // A duplicate command must not cancel the load it coalesces with.
        using var cancellation = new CancellationTokenSource();
        _loadCancellation = cancellation;
        var token = cancellation.Token;
        CancelSuccessMessage = string.Empty;
        State = BookingDetailState.Loading;

        try
        {
            var booking = await _apiClient.GetBookingAsync(bookingId, token);
            if (!IsCurrentRequest(version, token)) return;
            if (booking is null)
            {
                Booking = null;
                State = BookingDetailState.NotFound;
                return;
            }

            if (booking.BookingId != bookingId)
                throw new InvalidOperationException("The booking response did not match the requested booking.");

            ShowBooking(booking);
            CancelErrorMessage = string.Empty;
            PayNowErrorMessage = string.Empty;
            IsSignInRequired = false;
            State = BookingDetailState.Content;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // The finally block restores the current view; a changed query owns its own state.
        }
        catch (Exception ex)
        {
            if (!IsCurrentRequest(version, token)) return;
            State = BookingDetailState.Error;
            _errorHandler.HandleError(ex);
        }
        finally
        {
            if (ReferenceEquals(_loadCancellation, cancellation))
                _loadCancellation = null;

            if (version == Volatile.Read(ref _requestVersion) && State == BookingDetailState.Loading)
                State = Booking is null ? BookingDetailState.Error : BookingDetailState.Content;
        }
    }

    [RelayCommand(AllowConcurrentExecutions = false, CanExecute = nameof(IsCancelEnabled))]
    private async Task CancelBookingAsync()
    {
        if (!IsCancelEnabled || Booking is not { } booking)
            return;

        var version = Interlocked.Increment(ref _requestVersion);
        // Own the token so even a duplicate ExecuteAsync cannot cancel the first confirmation/request.
        using var cancellation = new CancellationTokenSource();
        _cancelCancellation = cancellation;
        var token = cancellation.Token;
        CancelSuccessMessage = string.Empty;
        IsCancelling = true;
        IsSignInRequired = false;

#if DEBUG
        var isDemoRefund = booking is { Status: BookingStatus.Deposited, PaymentStatus: PaymentStatus.Succeeded }
            && booking.TxnRef?.StartsWith("demo-", StringComparison.OrdinalIgnoreCase) == true;
#else
        const bool isDemoRefund = false;
#endif

        try
        {
#if DEBUG
            if (isDemoRefund)
            {
                var amount = $"{booking.Amount.ToString("N0", CultureInfo.GetCultureInfo("vi-VN"))} đ";
                var confirmed = await _alertPrompt.ConfirmAsync(
                    "Hủy đặt cọc?",
                    $"Bạn sẽ được hoàn lại toàn bộ {amount} về phương thức thanh toán ban đầu. Phòng sẽ không còn được giữ cho bạn và có thể được người khác đặt cọc.",
                    "Hủy và hoàn tiền",
                    "Giữ đặt cọc",
                    token);

                if (!confirmed || !IsCurrentRequest(version, token)) return;

                var updated = await _apiClient.CancelDemoBookingAsync(booking.BookingId, token);
                if (!IsCurrentRequest(version, token)) return;
                if (updated.BookingId != booking.BookingId)
                    throw new InvalidOperationException("The cancellation response did not match the requested booking.");

                // Only the returned booking can prove a refund; never derive success from a button tap.
                ShowBooking(updated);
                if (!IsRefunded)
                    CancelErrorMessage = "Chưa xác nhận được hoàn tiền. Vui lòng làm mới trạng thái.";
                return;
            }
#endif

            var isPending = booking.Status == BookingStatus.PendingPayment;
            var cancelConfirmed = await _alertPrompt.ConfirmAsync(
                "Hủy đặt cọc?",
                isPending
                    ? "Bạn có chắc muốn hủy lượt đặt cọc đang chờ thanh toán này? Phòng sẽ không còn được giữ cho bạn."
                    : "Bạn có chắc muốn hủy lượt đặt cọc này? Phòng sẽ không còn được giữ cho bạn.",
                isPending ? "Hủy đặt cọc" : "Xác nhận hủy",
                isPending ? "Giữ lại" : "Giữ đặt cọc",
                token);

            if (!cancelConfirmed || !IsCurrentRequest(version, token)) return;

            var cancelled = await _apiClient.CancelBookingAsync(booking.BookingId, token);
            if (!IsCurrentRequest(version, token)) return;
            if (cancelled.BookingId != booking.BookingId)
                throw new InvalidOperationException("The cancellation response did not match the requested booking.");

            ShowBooking(cancelled);
            if (cancelled.Status == BookingStatus.Cancelled)
                CancelSuccessMessage = "Đã hủy đặt cọc thành công.";
            else
                CancelErrorMessage = "Chưa xác nhận được kết quả hủy đặt cọc. Vui lòng làm mới trạng thái.";
        }
        catch (OperationCanceledException)
        {
            if (!IsCurrentRequest(version, token)) return;
            // Cancellation does not prove whether the server processed the request.
            CancelErrorMessage = isDemoRefund
                ? "Đã dừng chờ kết quả hủy đặt cọc. Vui lòng làm mới để kiểm tra trạng thái hoàn tiền."
                : "Đã dừng chờ kết quả hủy đặt cọc. Vui lòng làm mới để kiểm tra trạng thái.";
        }
        catch (ApiException ex)
        {
            if (!IsCurrentRequest(version, token)) return;
            IsSignInRequired = ex.StatusCode == HttpStatusCode.Unauthorized;
            CancelErrorMessage = ex.StatusCode switch
            {
                HttpStatusCode.Unauthorized => "Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại rồi làm mới trạng thái đặt cọc.",
                HttpStatusCode.NotFound => "Không tìm thấy lượt đặt cọc hoặc chức năng hủy hiện không khả dụng. Vui lòng làm mới trạng thái.",
                HttpStatusCode.Conflict => isDemoRefund
                    ? "Lượt đặt cọc này không còn đủ điều kiện hủy và hoàn tiền. Vui lòng làm mới trạng thái."
                    : "Lượt đặt cọc này không còn đủ điều kiện hủy. Vui lòng làm mới trạng thái.",
                HttpStatusCode.TooManyRequests => "Bạn thao tác quá nhanh. Vui lòng đợi một lát rồi làm mới trạng thái.",
                _ => "Chưa xác nhận được kết quả hủy đặt cọc. Vui lòng kiểm tra kết nối và làm mới trạng thái."
            };
        }
        catch (Exception)
        {
            if (!IsCurrentRequest(version, token)) return;
            // Keep payment errors on the detail instead of showing a modal or claiming a refund.
            CancelErrorMessage = "Chưa xác nhận được kết quả hủy đặt cọc. Vui lòng kiểm tra kết nối và làm mới trạng thái.";
        }
        finally
        {
            if (ReferenceEquals(_cancelCancellation, cancellation))
                _cancelCancellation = null;

            if (version == Volatile.Read(ref _requestVersion))
                IsCancelling = false;
        }
    }

    [RelayCommand(AllowConcurrentExecutions = false, CanExecute = nameof(IsPayNowEnabled))]
    private async Task PayNowAsync()
    {
        if (!IsPayNowEnabled || Booking is not { } booking)
            return;

        var version = Interlocked.Increment(ref _requestVersion);
        using var cancellation = new CancellationTokenSource();
        _resumeCancellation = cancellation;
        var token = cancellation.Token;
        PayNowErrorMessage = string.Empty;
        IsResumingPayment = true;

        try
        {
            var checkout = await _apiClient.ResumeBookingCheckoutAsync(booking.BookingId, token);
            if (!IsCurrentRequest(version, token)) return;

            if (!Uri.TryCreate(checkout.PaymentUrl, UriKind.Absolute, out var checkoutUri)
                || !string.Equals(checkoutUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                || checkout.CheckoutFields is not { Count: > 0 })
            {
                PayNowErrorMessage = "Cổng thanh toán chưa sẵn sàng. Vui lòng thử lại sau.";
                return;
            }

            _sePayCheckoutStore.Set(
                checkout.BookingId,
                new SePayCheckoutSession(checkoutUri, checkout.CheckoutFields));

            try
            {
                await _navigationService.GoToSePayPaymentAsync(checkout.BookingId);
            }
            catch
            {
                _sePayCheckoutStore.Remove(checkout.BookingId);
                throw;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Ignored when switching to another booking.
        }
        catch (ApiException ex) when (ex.StatusCode == HttpStatusCode.Unauthorized)
        {
            if (!IsCurrentRequest(version, token)) return;
            await _navigationService.GoToLoginAsync();
        }
        catch (ApiException ex) when (TryMapPayNowError(ex, out var message))
        {
            if (!IsCurrentRequest(version, token)) return;
            PayNowErrorMessage = message;
        }
        catch (Exception ex)
        {
            if (!IsCurrentRequest(version, token)) return;
            PayNowErrorMessage = "Chưa thể mở lại cổng thanh toán. Vui lòng kiểm tra kết nối rồi thử lại.";
            _errorHandler.HandleError(ex);
        }
        finally
        {
            if (ReferenceEquals(_resumeCancellation, cancellation))
                _resumeCancellation = null;

            if (version == Volatile.Read(ref _requestVersion))
                IsResumingPayment = false;
        }
    }

    [RelayCommand(CanExecute = nameof(IsNavigationEnabled))]
    private async Task GoBackAsync()
    {
        if (IsNavigationEnabled)
            await _navigationService.GoBackAsync();
    }

    [RelayCommand(AllowConcurrentExecutions = false, CanExecute = nameof(CanOpenBookings))]
    private async Task OpenBookingsAsync()
    {
        if (!CanOpenBookings()) return;
        _isOpeningBookings = true;
        try
        {
            await _navigationService.GoToMyBookingsAsync();
        }
        catch (Exception ex)
        {
            _errorHandler.HandleError(ex);
        }
        finally
        {
            _isOpeningBookings = false;
            OpenBookingsCommand.NotifyCanExecuteChanged();
        }
    }

    [RelayCommand(AllowConcurrentExecutions = false, CanExecute = nameof(CanSignIn))]
    private async Task SignInAsync()
    {
        if (!CanSignIn()) return;
        try
        {
            await _navigationService.GoToLoginAsync();
        }
        catch (Exception ex)
        {
            _errorHandler.HandleError(ex);
        }
    }

    private bool IsCurrentRequest(long version, CancellationToken token)
        => version == Volatile.Read(ref _requestVersion) && !token.IsCancellationRequested;

    private static bool TryMapPayNowError(ApiException exception, out string message)
    {
        message = exception.Code switch
        {
            "booking_expired" =>
                "Lượt đặt cọc này đã hết hạn thanh toán. Vui lòng đặt cọc lại từ trang phòng.",
            "booking_not_payable" =>
                "Lượt đặt cọc này không còn ở trạng thái chờ thanh toán. Vui lòng làm mới trạng thái.",
            "payment_provider_unavailable" =>
                "Cổng thanh toán chưa sẵn sàng. Vui lòng thử lại sau.",
            "payment_rate_limited" =>
                "Bạn thao tác quá nhanh. Vui lòng đợi một lát rồi thử lại.",
            _ => string.Empty
        };
        return message.Length > 0;
    }

    private void ShowBooking(BookingDetailDto booking)
    {
        var vi = CultureInfo.GetCultureInfo("vi-VN");
        ListingTitleText = booking.ListingTitle;
        ListingAddressText = booking.ListingAddress;
        AmountDisplayText = $"{booking.Amount.ToString("N0", vi)} đ";
        TxnRefText = booking.TxnRef ?? "—";
        CreatedAtText = booking.CreatedAt.ToLocalTime().ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
        ExpiresAtText = booking.ExpiresAt.ToLocalTime().ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
        StatusDisplayText = booking.Status switch
        {
            BookingStatus.PendingPayment => "Đang chờ thanh toán",
            BookingStatus.Deposited => "Đã đặt cọc thành công",
            BookingStatus.Cancelled when booking.PaymentStatus == PaymentStatus.Refunded => "Đã hoàn tiền",
            BookingStatus.Cancelled => "Đã hủy",
            BookingStatus.Expired => "Đã hết hạn",
            _ => booking.Status.ToString()
        };
        StatusNoteText = booking.Status switch
        {
            BookingStatus.PendingPayment =>
                "Hoàn tất thanh toán trước hạn để giữ phòng.",
            BookingStatus.Deposited when booking.TxnRef?.StartsWith("demo-", StringComparison.OrdinalIgnoreCase) == true =>
                "Bạn có thể kiểm tra thông tin và trạng thái tại chi tiết đặt cọc.",
            BookingStatus.Deposited =>
                "Chủ phòng đã được thông báo và sẽ liên hệ với bạn để hoàn tất nhận phòng.",
            BookingStatus.Cancelled =>
                "Lượt giữ chỗ đã bị hủy. Bạn có thể đặt cọc lại với một giao dịch mới.",
            BookingStatus.Expired =>
                "Đã hết thời gian giữ chỗ. Bạn có thể đặt cọc lại từ trang phòng.",
            _ => string.Empty
        };
        PaymentStatusText = booking.PaymentStatus switch
        {
            null => "—",
            PaymentStatus.Pending => "Chờ thanh toán",
            PaymentStatus.Succeeded => "Thành công",
            PaymentStatus.Failed => "Thất bại",
            PaymentStatus.Expired => "Hết hạn",
            PaymentStatus.Refunded => "Đã hoàn tiền",
            _ => booking.PaymentStatus.ToString()!
        };
        IsPendingPayment = booking.Status == BookingStatus.PendingPayment;
        Booking = booking;
    }
}
