using System.Globalization;
using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Services.Api;
using RoomToRentRadar.Services.Auth;
using RoomToRentRadar.Services.ErrorHandling;
using RoomToRentRadar.Services.Navigation;
using RoomToRentRadar.Services.Payments;
using RoomToRentRadar.Shared.Listings;

namespace RoomToRentRadar.ViewModels;

public enum CheckoutState
{
    Initial,
    Loading,
    Ready,
    Problem,
    Error
}

public partial class CheckoutViewModel : ObservableObject, IQueryAttributable
{
    public const string ListingIdQueryKey = "id";

    private readonly IListingsApiClient _listingsApiClient;
    private readonly IBookingPaymentsApiClient _paymentsApiClient;
    private readonly ISePayCheckoutStore _sePayCheckoutStore;
    private readonly INavigationService _navigationService;
    private readonly IErrorHandler _errorHandler;
    private readonly AuthService _authService;

    private Guid? _listingId;
    private bool _isOpeningBookings;

    [ObservableProperty]
    public partial bool IsBookingLinkVisible { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLoadingVisible))]
    [NotifyPropertyChangedFor(nameof(IsReadyVisible))]
    [NotifyPropertyChangedFor(nameof(IsProblemVisible))]
    [NotifyPropertyChangedFor(nameof(IsErrorVisible))]
    [NotifyPropertyChangedFor(nameof(IsPayEnabled))]
    public partial CheckoutState State { get; set; }

    [ObservableProperty]
    public partial ListingDetailDto? Listing { get; set; }

    [ObservableProperty]
    public partial string ListingTitleText { get; set; }

    [ObservableProperty]
    public partial string ListingAddressText { get; set; }

    [ObservableProperty]
    public partial string DepositDisplayText { get; set; }

    [ObservableProperty]
    public partial string ProblemMessage { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStatusVisible))]
    public partial string StatusMessage { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPayEnabled))]
    public partial bool IsPaying { get; set; }

    public CheckoutViewModel(
        IListingsApiClient listingsApiClient,
        IBookingPaymentsApiClient paymentsApiClient,
        ISePayCheckoutStore sePayCheckoutStore,
        INavigationService navigationService,
        IErrorHandler errorHandler,
        AuthService authService)
    {
        _listingsApiClient = listingsApiClient;
        _paymentsApiClient = paymentsApiClient;
        _sePayCheckoutStore = sePayCheckoutStore;
        _navigationService = navigationService;
        _errorHandler = errorHandler;
        _authService = authService;
        ListingTitleText = string.Empty;
        ListingAddressText = string.Empty;
        DepositDisplayText = string.Empty;
        ProblemMessage = string.Empty;
        StatusMessage = string.Empty;
    }

    public bool IsLoadingVisible => State is CheckoutState.Initial or CheckoutState.Loading;

    public bool IsReadyVisible => State == CheckoutState.Ready;

    public bool IsProblemVisible => State == CheckoutState.Problem;

    public bool IsErrorVisible => State == CheckoutState.Error;

    public bool IsStatusVisible => !string.IsNullOrEmpty(StatusMessage);

    public bool IsPayEnabled => IsReadyVisible && !IsPaying;

    public string HeaderTitleText => "Đặt cọc giữ chỗ";

    public string HeaderSubtitleText => "Thanh toán trực tuyến an toàn & bảo mật";

    public string PaymentMethodText => "Chuyển khoản QR / Thẻ ngân hàng";

    public string PaymentNoticeText =>
        "Thanh toán diễn ra ngay trong ứng dụng. Chỗ ở được giữ tạm thời và tự nhả nếu giao dịch không hoàn tất trong thời gian quy định.";

    public string PayButtonText => "Thanh toán đặt cọc";

    public string PayAccessibilityText => "Thanh toán tiền cọc trực tuyến";

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        IsBookingLinkVisible = false;
        StatusMessage = string.Empty;
        if (query.TryGetValue(ListingIdQueryKey, out var value)
            && Guid.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), out var listingId))
        {
            _listingId = listingId;

            if (State == CheckoutState.Initial)
                LoadCommand.Execute(null);

            return;
        }

        _listingId = null;
        ShowProblem("Không xác định được phòng cần đặt cọc.");
    }

    [RelayCommand]
    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        if (_listingId is not { } listingId || State == CheckoutState.Loading)
            return;

        State = CheckoutState.Loading;
        IsBookingLinkVisible = false;
        StatusMessage = string.Empty;

        try
        {
            var result = await _listingsApiClient.GetListingDetailAsync(listingId, cancellationToken);

            switch (result.Outcome)
            {
                case ListingDetailFetchOutcome.NotFound:
                    ShowProblem("Không tìm thấy phòng này.");
                    return;

                case ListingDetailFetchOutcome.Unavailable:
                    ShowProblem("Phòng hiện không còn khả dụng để đặt cọc.");
                    return;
            }

            var listing = result.Detail
                ?? throw new InvalidOperationException("The listing detail response was empty.");

            ShowListing(listing);

            if (listing.Deposit <= 0)
            {
                ShowProblem("Phòng này không yêu cầu đặt cọc.");
                return;
            }

            State = CheckoutState.Ready;
        }
        catch (Exception ex)
        {
            State = CheckoutState.Error;
            _errorHandler.HandleError(ex);
        }
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task PayAsync(CancellationToken cancellationToken)
    {
        if (State != CheckoutState.Ready || Listing is not { } listing || IsPaying)
            return;

        StatusMessage = string.Empty;
        IsBookingLinkVisible = false;
        IsPaying = true;

        try
        {
            if (!await _authService.IsSignedInAsync(cancellationToken))
            {
                await _navigationService.GoToLoginAsync();
                return;
            }

            var checkout = await _paymentsApiClient.CreateBookingAsync(listing.Id, cancellationToken);

            if (!Uri.TryCreate(checkout.PaymentUrl, UriKind.Absolute, out var checkoutUri)
                || !string.Equals(checkoutUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                || checkout.CheckoutFields is not { Count: > 0 })
            {
                StatusMessage = "Cổng thanh toán chưa sẵn sàng. Vui lòng thử lại sau.";
                return;
            }

            _sePayCheckoutStore.Set(
                checkout.BookingId,
                new SePayCheckoutSession(checkoutUri, checkout.CheckoutFields));

            try
            {
                // The in-app WebView submits the signed SePay POST form; when the payment
                // finishes (or fails) SePay redirects through the app deep link or polling
                // detects a terminal status and opens the booking detail.
                await _navigationService.GoToSePayPaymentAsync(checkout.BookingId);
            }
            catch
            {
                _sePayCheckoutStore.Remove(checkout.BookingId);
                throw;
            }
        }
        catch (ApiException ex) when (TryMapCheckoutError(ex, out var message))
        {
            StatusMessage = message;
            IsBookingLinkVisible = ex.Code == "active_booking_exists";
        }
        catch (ApiException ex) when (ex.StatusCode == HttpStatusCode.Unauthorized)
        {
            await _navigationService.GoToLoginAsync();
        }
        catch (Exception ex)
        {
            StatusMessage = "Chưa thể hoàn tất thanh toán. Vui lòng kiểm tra kết nối rồi thử lại.";
            _errorHandler.HandleError(ex);
        }
        finally
        {
            IsPaying = false;
        }
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task OpenBookingsAsync()
    {
        if (!IsBookingLinkVisible || _isOpeningBookings || IsPaying)
            return;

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
        }
    }

    [RelayCommand]
    private Task GoBackAsync() => _navigationService.GoBackAsync();

    private void ShowListing(ListingDetailDto listing)
    {
        Listing = listing;
        ListingTitleText = listing.Title;
        ListingAddressText = listing.Address;
        var vi = CultureInfo.GetCultureInfo("vi-VN");
        DepositDisplayText = $"{listing.Deposit.ToString("N0", vi)} đ";
    }

    private void ShowProblem(string message)
    {
        ProblemMessage = message;
        State = CheckoutState.Problem;
    }

    private static bool TryMapCheckoutError(ApiException exception, out string message)
    {
        message = exception.Code switch
        {
            "active_booking_exists" =>
                "Bạn đã có một lượt đặt cọc đang hoạt động cho phòng này.",
            "listing_already_reserved" =>
                "Phòng này vừa được người thuê khác giữ cọc. Vui lòng chọn phòng khác.",
            "listing_not_available" => "Phòng hiện không còn khả dụng để đặt cọc.",
            "deposit_not_available" => "Phòng này không yêu cầu đặt cọc.",
            "self_booking_not_allowed" => "Bạn không thể đặt cọc cho tin đăng của chính mình.",
            "payment_provider_unavailable" => "Cổng thanh toán chưa sẵn sàng. Vui lòng thử lại sau.",
            "payment_rate_limited" => "Bạn thao tác quá nhanh. Vui lòng đợi một lát rồi thử lại.",
            _ => string.Empty
        };
        return message.Length > 0;
    }
}
