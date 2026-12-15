using RoomToRentRadar.PageModels;

namespace RoomToRentRadar.Pages;

public partial class AdminReportDetailPage : ContentPage, IQueryAttributable
{
    private readonly AdminReportDetailPageModel _viewModel;
    private string? _pendingReportId;
    private bool _initialized;

    public AdminReportDetailPage(AdminReportDetailPageModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = _viewModel;
    }

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("roomId", out var rawRoomId) && rawRoomId is string roomId)
        {
            _viewModel.RoomId = Uri.UnescapeDataString(roomId);
        }

        if (query.TryGetValue("reportId", out var rawReportId) && rawReportId is string reportId)
        {
            var decoded = Uri.UnescapeDataString(reportId);
            if (!string.Equals(_pendingReportId, decoded, StringComparison.Ordinal))
            {
                _pendingReportId = decoded;
                _initialized = false;
            }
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

        if (_initialized)
        {
            try
            {
                await _viewModel.RefreshSilentlyAsync();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[AdminReportDetailPage] RefreshSilentlyAsync failed: {ex.Message}");
            }

            return;
        }

        _initialized = true;
        try
        {
            if (_pendingReportId is not null)
            {
                await _viewModel.InitializeAsync(_pendingReportId);
            }
            else
            {
                await _viewModel.InitializeAsync();
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[AdminReportDetailPage] InitializeAsync failed: {ex.Message}");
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
            if (HeaderGrid.Handler?.PlatformView is not Android.Views.View headerView || !headerView.IsAttachedToWindow)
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

    // Remove the default Android EditText underline inside the outlined Border (matches ReportListingPage).
    private void OnNoteEditorHandlerChanged(object? sender, EventArgs e)
    {
#if ANDROID
        if (NoteEditor.Handler?.PlatformView is Android.Widget.EditText editText)
        {
            editText.Background = null;
            editText.SetPadding(0, 0, 0, 0);
        }
#endif
    }
}
