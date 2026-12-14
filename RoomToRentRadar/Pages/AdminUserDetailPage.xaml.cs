using RoomToRentRadar.PageModels;

namespace RoomToRentRadar.Pages;

public partial class AdminUserDetailPage : ContentPage, IQueryAttributable
{
    private readonly AdminUserDetailPageModel _viewModel;
    private string? _pendingUserId;
    private bool _loaded;

    public AdminUserDetailPage(AdminUserDetailPageModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = _viewModel;
    }

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("userId", out var raw) && raw is string userId)
        {
            _pendingUserId = Uri.UnescapeDataString(userId);
            _loaded = false;
        }
    }

    protected override void OnHandlerChanged()
    {
        base.OnHandlerChanged();
        RequestAndroidWindowInsets();
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        RequestAndroidWindowInsets();

        if (_loaded)
        {
            return;
        }

        _loaded = true;
        try
        {
            await _viewModel.InitializeAsync(_pendingUserId);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[AdminUserDetailPage] InitializeAsync failed: {ex.Message}");
        }
    }

    private void RequestAndroidWindowInsets()
    {
#if ANDROID
        if (Handler?.PlatformView is not Android.Views.View platformView)
        {
            return;
        }

        void ApplySafeTopInset()
        {
            if (HeaderBar.Handler?.PlatformView is not Android.Views.View headerView || !headerView.IsAttachedToWindow)
            {
                return;
            }

            var decorView = Microsoft.Maui.ApplicationModel.Platform.CurrentActivity?.Window?.DecorView;
            AndroidX.Core.View.ViewCompat.RequestApplyInsets(headerView);
            if (decorView is not null)
            {
                AndroidX.Core.View.ViewCompat.RequestApplyInsets(decorView);
            }

            var insets = AndroidX.Core.View.ViewCompat.GetRootWindowInsets(decorView ?? headerView);
            var topInsetPx = insets?.GetInsets(
                AndroidX.Core.View.WindowInsetsCompat.Type.StatusBars()
                | AndroidX.Core.View.WindowInsetsCompat.Type.DisplayCutout())?.Top ?? 0;

            var density = headerView.Resources?.DisplayMetrics?.Density ?? 1f;
            if (density <= 0)
            {
                return;
            }

            var loc = new int[2];
            headerView.GetLocationInWindow(loc);
            var appliedTopPx = (int)Math.Round(RootGrid.Padding.Top * density);
            var naturalHeaderTopPx = loc[1] - appliedTopPx;
            var missingPx = Math.Max(0, topInsetPx - naturalHeaderTopPx);
            var topDp = missingPx / density;

            if (Math.Abs(RootGrid.Padding.Top - topDp) > 0.5)
            {
                RootGrid.Padding = new Thickness(0, topDp, 0, 0);
            }
        }

        platformView.Post(ApplySafeTopInset);
        platformView.PostDelayed(ApplySafeTopInset, 120);
#endif
    }
}
