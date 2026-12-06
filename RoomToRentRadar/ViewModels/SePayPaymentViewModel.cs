using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Constants;
using RoomToRentRadar.Services.Api;
using RoomToRentRadar.Services.ErrorHandling;
using RoomToRentRadar.Services.Navigation;
using RoomToRentRadar.Services.Payments;
using RoomToRentRadar.Shared.Payments;

namespace RoomToRentRadar.ViewModels;

public partial class SePayPaymentViewModel : ObservableObject, IQueryAttributable
{
    public const string BookingIdQueryKey = AppRoutes.SePayPaymentBookingIdParameter;
    public static readonly TimeSpan DefaultPollInterval = TimeSpan.FromSeconds(3);

    private readonly ISePayCheckoutStore _checkoutStore;
    private readonly IBookingPaymentsApiClient _paymentsApiClient;
    private readonly INavigationService _navigationService;
    private readonly PaymentReturnHandler _paymentReturnHandler;
    private readonly IErrorHandler _errorHandler;

    private CancellationTokenSource? _pollCancellation;
    private int _completed;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCheckoutHtml))]
    public partial string? CheckoutHtml { get; set; }

    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string ErrorMessage { get; set; }

    public SePayPaymentViewModel(
        ISePayCheckoutStore checkoutStore,
        IBookingPaymentsApiClient paymentsApiClient,
        INavigationService navigationService,
        PaymentReturnHandler paymentReturnHandler,
        IErrorHandler errorHandler)
    {
        _checkoutStore = checkoutStore;
        _paymentsApiClient = paymentsApiClient;
        _navigationService = navigationService;
        _paymentReturnHandler = paymentReturnHandler;
        _errorHandler = errorHandler;
        ErrorMessage = string.Empty;
    }

    public TimeSpan PollInterval { get; set; } = DefaultPollInterval;

    public Guid? BookingId { get; private set; }

    public bool HasCheckoutHtml => !string.IsNullOrEmpty(CheckoutHtml);

    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        StopPolling();
        Interlocked.Exchange(ref _completed, 0);

        if (!query.TryGetValue(BookingIdQueryKey, out var rawBookingId)
            || !Guid.TryParse(Convert.ToString(rawBookingId, CultureInfo.InvariantCulture), out var bookingId))
        {
            BookingId = null;
            CheckoutHtml = null;
            IsLoading = false;
            ErrorMessage = "Không xác định được phiên thanh toán.";
            return;
        }

        BookingId = bookingId;

        if (!_checkoutStore.TryGet(bookingId, out var session))
        {
            CheckoutHtml = null;
            IsLoading = false;
            ErrorMessage = "Phiên thanh toán đã hết hạn hoặc không còn hợp lệ. Vui lòng thử lại.";
            return;
        }

        try
        {
            CheckoutHtml = SePayCheckoutHtmlBuilder.BuildAutoSubmitPage(
                session.CheckoutUrl,
                session.CheckoutFields);
            ErrorMessage = string.Empty;
            IsLoading = true;
            StartPolling(bookingId);
        }
        catch (ArgumentException)
        {
            _checkoutStore.Remove(bookingId);
            CheckoutHtml = null;
            IsLoading = false;
            ErrorMessage = "Thông tin thanh toán không hợp lệ. Vui lòng thử lại.";
        }
    }

    public bool TryHandleNavigatingUrl(string? rawUrl)
    {
        if (string.IsNullOrWhiteSpace(rawUrl)
            || !Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri)
            || !PaymentReturnHandler.IsPaymentReturnLink(uri))
        {
            return false;
        }

        _ = HandleReturnUriSafeAsync(uri);
        return true;
    }

    public async Task<bool> HandleReturnUriAsync(Uri uri)
    {
        if (!PaymentReturnHandler.IsPaymentReturnLink(uri))
        {
            return false;
        }

        if (Interlocked.Exchange(ref _completed, 1) != 0)
        {
            return true;
        }

        StopPolling();
        RemoveStoredSession();

        await _paymentReturnHandler.HandleAsync(uri);
        return true;
    }

    private async Task HandleReturnUriSafeAsync(Uri uri)
    {
        try
        {
            await HandleReturnUriAsync(uri);
        }
        catch (Exception ex)
        {
            _errorHandler.HandleError(ex);
        }
    }

    public void OnWebNavigated(bool succeeded)
    {
        IsLoading = false;

        if (!succeeded && Volatile.Read(ref _completed) == 0)
        {
            ErrorMessage = "Không thể tải trang thanh toán. Vui lòng kiểm tra kết nối mạng rồi thử lại.";
        }
    }

    public void ResumePolling()
    {
        if (Volatile.Read(ref _completed) != 0
            || BookingId is not { } bookingId
            || !HasCheckoutHtml
            || HasError
            || _pollCancellation is not null)
        {
            return;
        }

        StartPolling(bookingId);
    }

    public void Cleanup()
    {
        StopPolling();
        RemoveStoredSession();
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task CloseAsync()
    {
        Interlocked.Exchange(ref _completed, 1);
        Cleanup();
        await _navigationService.GoBackAsync();
    }

    private void StartPolling(Guid bookingId)
    {
        StopPolling();
        var cts = new CancellationTokenSource();
        _pollCancellation = cts;
        _ = PollBookingStatusAsync(bookingId, cts.Token);
    }

    private void StopPolling()
    {
        var previous = Interlocked.Exchange(ref _pollCancellation, null);
        if (previous is null)
        {
            return;
        }

        try
        {
            previous.Cancel();
        }
        finally
        {
            previous.Dispose();
        }
    }

    private void RemoveStoredSession()
    {
        if (BookingId is { } bookingId)
        {
            _checkoutStore.Remove(bookingId);
        }
    }

    private async Task PollBookingStatusAsync(Guid bookingId, CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested && Volatile.Read(ref _completed) == 0)
            {
                await Task.Delay(PollInterval, cancellationToken);

                BookingDetailDto? booking;
                try
                {
                    booking = await _paymentsApiClient.GetBookingAsync(bookingId, cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception)
                {
                    // Transient network errors should not terminate status polling.
                    continue;
                }

                if (booking is { Status: BookingStatus.Deposited or BookingStatus.Cancelled or BookingStatus.Expired })
                {
                    await CompleteFromPollingAsync(bookingId);
                    break;
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Expected when leaving the page or when the return deep link completes first.
        }
    }

    private async Task CompleteFromPollingAsync(Guid bookingId)
    {
        if (Interlocked.Exchange(ref _completed, 1) != 0)
        {
            return;
        }

        StopPolling();
        _checkoutStore.Remove(bookingId);

        try
        {
            await _navigationService.GoToBookingDetailReplacingPaymentFlowAsync(bookingId);
        }
        catch (Exception ex)
        {
            _errorHandler.HandleError(ex);
        }
    }
}
