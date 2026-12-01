using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Models;
using RoomToRentRadar.ViewModels;

namespace RoomToRentRadar.Views;

public partial class MyListingsPage : ContentPage
{
    private readonly MyListingsViewModel _model;
    private OwnedListingItem? _actionItem;

    public MyListingsPage(MyListingsViewModel model)
    {
        InitializeComponent();
        BindingContext = _model = model;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _model.AttachAuthSession();
        if (_model.LoadCommand.CanExecute(null) && !_model.IsBusy)
        {
            _model.LoadCommand.Execute(null);
        }
    }

    protected override void OnDisappearing()
    {
        _model.DetachAuthSession();
        base.OnDisappearing();
    }

    private void OnListingActionsClicked(object? sender, EventArgs e)
    {
        if (ListingActionsSheet.IsOpen || sender is not Element { BindingContext: OwnedListingItem item })
            return;

        _actionItem = item;
        ActionsSheetTitle.Text = item.Title;
        EditActionRow.IsVisible = item.CanEdit;
        PublishActionRow.IsVisible = item.CanPublish;
        UnpublishActionRow.IsVisible = item.CanUnpublish;
        ListingActionsSheet.Show();
    }

    private void OnCloseActionsSheetClicked(object? sender, EventArgs e)
        => ListingActionsSheet.Close();

    private async void OnManagePhotosActionTapped(object? sender, TappedEventArgs e)
        => await RunListingActionAsync(_model.ManagePhotosCommand);

    private async void OnEditActionTapped(object? sender, TappedEventArgs e)
        => await RunListingActionAsync(_model.EditCommand);

    private async void OnPublishActionTapped(object? sender, TappedEventArgs e)
        => await RunListingActionAsync(_model.PublishCommand);

    private async void OnUnpublishActionTapped(object? sender, TappedEventArgs e)
        => await RunListingActionAsync(_model.UnpublishCommand);

    private async void OnDeleteActionTapped(object? sender, TappedEventArgs e)
        => await RunListingActionAsync(_model.DeleteCommand);

    private async Task RunListingActionAsync(IAsyncRelayCommand command)
    {
        var item = _actionItem;
        ListingActionsSheet.Close();
        if (item is null)
            return;

        await command.ExecuteAsync(item);
    }

    private async void OnRefreshing(object? sender, EventArgs e)
    {
        try
        {
            await _model.LoadCommand.ExecuteAsync(null);
        }
        finally
        {
            if (sender is RefreshView refreshView)
                refreshView.IsRefreshing = false;
        }
    }
}
