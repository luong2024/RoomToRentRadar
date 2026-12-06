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
        await _viewModel.RefreshAsync();
    }

    protected override void OnDisappearing()
    {
        _isVisible = false;
        _session.CurrentUserChanged -= OnCurrentUserChanged;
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

        for (var index = 0; index < _viewModel.Columns.Count; index++)
        {
            var column = _viewModel.Columns[index];
            var room = column.Room;
            var gridColumn = index + 1;
            ComparisonTable.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(176)));

            var title = MakeLabel(room.Title, isHeader: true);
            var removeButton = new Button
            {
                Text = strings["Comparison_Remove"],
                Command = _viewModel.RemoveRoomCommand,
                CommandParameter = room.Id,
                HorizontalOptions = LayoutOptions.Start
            };
            SemanticProperties.SetDescription(removeButton, string.Format(strings.CurrentCulture,
                strings["Comparison_RemoveRoom"], room.Title));
            AddCell(0, gridColumn, new VerticalStackLayout { Spacing = 8, Children = { title, removeButton } }, isHeader: true);
            AddCell(1, gridColumn, MakeLabel(string.Format(strings.CurrentCulture, strings["Comparison_RentValue"], room.Rent)));
            AddCell(2, gridColumn, MakeLabel(room.Deposit is decimal deposit
                ? string.Format(strings.CurrentCulture, "{0:N0} ₫", deposit)
                : strings["Comparison_Unknown"]));
            AddCell(3, gridColumn, MakeLabel(string.Format(strings.CurrentCulture, "{0:0.#} m²", room.AreaSquareMeters)));

            var travelLabel = MakeLabel(string.Empty);
            travelLabel.BindingContext = column;
            travelLabel.SetBinding(Label.TextProperty, Binding.Create(static (RoomComparisonColumn item) => item.TravelText));
            AddCell(4, gridColumn, travelLabel);
            AddCell(5, gridColumn, MakeLabel(room.Amenities.Count > 0
                ? string.Join(Environment.NewLine, room.Amenities)
                : strings["Comparison_Unknown"]));

            var securityLabel = MakeLabel(string.Empty);
            securityLabel.BindingContext = column;
            securityLabel.SetBinding(Label.TextProperty, Binding.Create(static (RoomComparisonColumn item) => item.SecurityText));
            AddCell(6, gridColumn, securityLabel);
        }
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
