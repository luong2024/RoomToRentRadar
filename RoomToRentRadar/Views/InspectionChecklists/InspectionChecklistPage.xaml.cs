using RoomToRentRadar.Core.Localization;
using RoomToRentRadar.ViewModels.InspectionChecklists;

namespace RoomToRentRadar.Views.InspectionChecklists;

public partial class InspectionChecklistPage : ContentPage
{
    private readonly InspectionChecklistViewModel _viewModel;
    private Shell? _shell;
    private bool _confirming;

    public InspectionChecklistPage(InspectionChecklistViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        _shell = Shell.Current;
        if (_shell is not null) _shell.Navigating += OnShellNavigating;
        await _viewModel.ActivateAsync();
    }

    protected override void OnDisappearing()
    {
        if (_shell is not null) _shell.Navigating -= OnShellNavigating;
        _shell = null;
        _viewModel.Deactivate();
        base.OnDisappearing();
    }

    protected override bool OnBackButtonPressed()
    {
        _ = _viewModel.GoBackCommand.ExecuteAsync(null);
        return true;
    }

    private async void OnShellNavigating(object? sender, ShellNavigatingEventArgs args)
    {
        if (!ReferenceEquals(_shell?.CurrentPage, this) || !_viewModel.IsCurrentOwner || !args.CanCancel) return;
        if (_viewModel.IsSaving || _confirming) { args.Cancel(); return; }
        if (!_viewModel.HasUnsavedChanges) return;

        var deferral = args.GetDeferral();
        _confirming = true;
        try
        {
            if (!await DisplayAlertAsync(Text("Inspection_DiscardTitle"), Text("Inspection_DiscardMessage"),
                Text("Inspection_Discard"), Text("Inspection_KeepEditing"))) args.Cancel();
        }
        finally { _confirming = false; deferral.Complete(); }
    }

    private async void OnReloadClicked(object? sender, EventArgs args)
    {
        if (_confirming || _viewModel.IsSaving || _viewModel.IsLoading) return;
        var items = _viewModel.Items;
        if (_viewModel.HasUnsavedChanges)
        {
            _confirming = true;
            try
            {
                if (!await DisplayAlertAsync(Text("Inspection_ReloadTitle"), Text("Inspection_ReloadMessage"),
                    Text("Inspection_Reload"), Text("Inspection_KeepEditing"))) return;
            }
            finally { _confirming = false; }
        }
        if (ReferenceEquals(items, _viewModel.Items)) await _viewModel.ReloadAsync();
    }

    private async void OnNoteFocused(object? sender, FocusEventArgs args)
    {
        if (sender is Editor editor) await ChecklistScroll.ScrollToAsync(editor, ScrollToPosition.Center, true);
    }

    private static string Text(string key) => LocalizationResourceManager.Instance[key];
}
