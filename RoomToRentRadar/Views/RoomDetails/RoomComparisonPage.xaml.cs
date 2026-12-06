using System.ComponentModel;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Core.Localization;
using RoomToRentRadar.Core.Models.Authentication;
using RoomToRentRadar.ViewModels.RoomDetails;

namespace RoomToRentRadar.Views.RoomDetails;

public partial class RoomComparisonPage : ContentPage
{
    private readonly RoomComparisonViewModel _viewModel;
    private readonly IAuthenticationSessionService _session;
    private bool _isVisible;

    public RoomComparisonPage(RoomComparisonViewModel viewModel, IAuthenticationSessionService session)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _session = session;
        BindingContext = viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        _isVisible = true;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        _session.CurrentUserChanged += OnCurrentUserChanged;
        LocalizationResourceManager.Instance.PropertyChanged += OnCultureChanged;
        await _viewModel.RefreshAsync();
    }

    protected override void OnDisappearing()
    {
        _isVisible = false;
        _session.CurrentUserChanged -= OnCurrentUserChanged;
        LocalizationResourceManager.Instance.PropertyChanged -= OnCultureChanged;
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _viewModel.CancelLoad();
        base.OnDisappearing();
    }

    private void OnCurrentUserChanged(object? sender, AuthUser? user) => Dispatcher.Dispatch(async () =>
    {
        if (_isVisible)
        {
            await _viewModel.SynchronizeSessionAsync();
        }
    });

    private void OnCultureChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LocalizationResourceManager.CurrentCulture))
        {
            Dispatcher.Dispatch(() =>
            {
                if (_isVisible)
                {
                    RenderTable();
                }
            });
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(RoomComparisonViewModel.Columns))
        {
            RenderTable();
        }
    }

    private void RenderTable()
    {
        ComparisonTable.Children.Clear();
        ComparisonTable.ColumnDefinitions.Clear();
        if (!_viewModel.HasRooms)
        {
            return;
        }

        var strings = LocalizationResourceManager.Instance;
        ComparisonTable.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(112)));
        AddCell(0, 0, MakeLabel(strings["Comparison_Room"], isHeader: true), isHeader: true);
        AddCell(1, 0, MakeLabel(strings["Comparison_Rent"], isHeader: true), isHeader: true);
        AddCell(2, 0, MakeLabel(strings["Comparison_Deposit"], isHeader: true), isHeader: true);
        AddCell(3, 0, MakeLabel(strings["Comparison_Area"], isHeader: true), isHeader: true);
        AddCell(4, 0, MakeLabel(strings["Comparison_Route"], isHeader: true), isHeader: true);
        AddCell(5, 0, MakeLabel(strings["Filter_Amenities"], isHeader: true), isHeader: true);
        AddCell(6, 0, MakeLabel(strings["Comparison_Security"], isHeader: true), isHeader: true);
        AddCell(7, 0, MakeLabel(strings["Comparison_Status"], isHeader: true), isHeader: true);

        for (var index = 0; index < _viewModel.Columns.Count; index++)
        {
            var column = _viewModel.Columns[index];
            var gridColumn = index + 1;
            ComparisonTable.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(176)));

            var title = MakeBoundLabel(column, Binding.Create(static (RoomComparisonColumn item) => item.Title), isHeader: true);
            var removeButton = new Button
            {
                Text = strings["Comparison_Remove"],
                Command = _viewModel.RemoveRoomCommand,
                CommandParameter = column.Room.Id,
                BindingContext = column,
                HorizontalOptions = LayoutOptions.Start
            };
            removeButton.SetBinding(SemanticProperties.DescriptionProperty,
                Binding.Create(static (RoomComparisonColumn item) => item.RemoveDescription));
            AddCell(0, gridColumn, new VerticalStackLayout { Spacing = 8, Children = { title, removeButton } }, isHeader: true);
            AddCell(1, gridColumn, MakeBoundLabel(column, Binding.Create(static (RoomComparisonColumn item) => item.RentText)));
            AddCell(2, gridColumn, MakeBoundLabel(column, Binding.Create(static (RoomComparisonColumn item) => item.DepositText)));
            AddCell(3, gridColumn, MakeBoundLabel(column, Binding.Create(static (RoomComparisonColumn item) => item.AreaText)));
            AddCell(4, gridColumn, MakeBoundLabel(column, Binding.Create(static (RoomComparisonColumn item) => item.TravelText)));
            AddCell(5, gridColumn, MakeBoundLabel(column, Binding.Create(static (RoomComparisonColumn item) => item.AmenitiesText)));
            AddCell(6, gridColumn, MakeBoundLabel(column, Binding.Create(static (RoomComparisonColumn item) => item.SecurityText)));
            AddCell(7, gridColumn, MakeBoundLabel(column, Binding.Create(static (RoomComparisonColumn item) => item.StatusText)));
        }
    }

    private static Label MakeBoundLabel(RoomComparisonColumn column, BindingBase binding, bool isHeader = false)
    {
        var label = MakeLabel(string.Empty, isHeader);
        label.BindingContext = column;
        label.SetBinding(Label.TextProperty, binding);
        return label;
    }

    private void AddCell(int row, int column, View content, bool isHeader = false)
    {
        var style = isHeader ? "ComparisonHeaderStyle" : "ComparisonCellStyle";
        var cell = new Border { Content = content, Style = (Style)Resources[style] };
        ComparisonTable.Add(cell, column, row);
    }

    private static Label MakeLabel(string text, bool isHeader = false) => new()
    {
        Text = text,
        FontAttributes = isHeader ? FontAttributes.Bold : FontAttributes.None,
        LineBreakMode = LineBreakMode.WordWrap
    };
}
