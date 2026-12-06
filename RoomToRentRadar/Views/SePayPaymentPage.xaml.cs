using System.ComponentModel;
using RoomToRentRadar.ViewModels;

namespace RoomToRentRadar.Views;

public partial class SePayPaymentPage : ContentPage
{
    private readonly SePayPaymentViewModel _model;
    private string? _appliedHtml;

    public SePayPaymentPage(SePayPaymentViewModel model)
    {
        InitializeComponent();
        BindingContext = _model = model;
        PaymentWebView.HandlerChanged += OnWebViewHandlerChanged;
        PaymentWebView.Navigating += OnWebViewNavigating;
        PaymentWebView.Navigated += OnWebViewNavigated;
        ApplyCheckoutHtml();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _model.PropertyChanged -= OnViewModelPropertyChanged;
        _model.PropertyChanged += OnViewModelPropertyChanged;
        ApplyCheckoutHtml();
        _model.ResumePolling();
    }

    protected override void OnNavigatedFrom(NavigatedFromEventArgs args)
    {
        base.OnNavigatedFrom(args);
        _model.PropertyChanged -= OnViewModelPropertyChanged;
        _model.Cleanup();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SePayPaymentViewModel.CheckoutHtml))
        {
            ApplyCheckoutHtml();
        }
    }

    private void ApplyCheckoutHtml()
    {
        if (string.Equals(_appliedHtml, _model.CheckoutHtml, StringComparison.Ordinal))
        {
            return;
        }

        _appliedHtml = _model.CheckoutHtml;

        if (string.IsNullOrEmpty(_appliedHtml))
        {
            PaymentWebView.Source = null;
            return;
        }

        PaymentWebView.Source = new HtmlWebViewSource
        {
            Html = _appliedHtml
        };
    }

    private void OnWebViewHandlerChanged(object? sender, EventArgs e)
    {
#if ANDROID
        if (PaymentWebView.Handler?.PlatformView is Android.Webkit.WebView platformView)
        {
            platformView.Settings.JavaScriptEnabled = true;
            platformView.Settings.DomStorageEnabled = true;
            platformView.Settings.JavaScriptCanOpenWindowsAutomatically = true;
            platformView.Settings.SetSupportMultipleWindows(false);
            platformView.Focusable = true;
            platformView.FocusableInTouchMode = true;
        }
#endif
    }

    private void OnWebViewNavigating(object? sender, WebNavigatingEventArgs e)
    {
        if (_model.TryHandleNavigatingUrl(e.Url))
        {
            e.Cancel = true;
        }
    }

    private void OnWebViewNavigated(object? sender, WebNavigatedEventArgs e)
    {
        _model.OnWebNavigated(e.Result == WebNavigationResult.Success);
    }
}
