using RoomToRentRadar.PageModels;

namespace RoomToRentRadar.Pages;

public partial class ReportListingPage : ContentPage
{
    private readonly ReportListingPageModel _viewModel;

    public ReportListingPage(ReportListingPageModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
        NoteEditor.HandlerChanged += OnNoteEditorHandlerChanged;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _viewModel.ResumeCultureUpdates();
    }

    protected override async void OnNavigatedTo(NavigatedToEventArgs args)
    {
        base.OnNavigatedTo(args);
        _viewModel.ResumeCultureUpdates();
        RequestAndroidWindowInsets();

        try
        {
            await _viewModel.InitializeAsync();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[ReportListingPage] InitializeAsync failed: {ex.Message}");
        }
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _viewModel.PauseCultureUpdates();
    }

    private void RequestAndroidWindowInsets()
    {
#if ANDROID
        if (Handler?.PlatformView is not Android.Views.View platformView)
        {
            return;
        }

        // Cross-ShellItem navigation (e.g. //login -> //explore/report) on Android API 35/36 can
        // attach the pushed Fragment before top status-bar/cutout insets settle. Re-request insets
        // and compensate only the missing top delta so normal navigation is never double-padded.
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

    // Remove the default Android EditText underline inside the outlined Border (matches CampusPickerPage).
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
