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

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        _viewModel.ResumeCultureUpdates();
        await _viewModel.InitializeAsync();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _viewModel.PauseCultureUpdates();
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
