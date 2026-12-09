using System.ComponentModel;
using Microsoft.Extensions.Logging;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Core.Localization;
using RoomToRentRadar.Core.Models.Authentication;
using RoomToRentRadar.Services.RoomDetails;
using RoomToRentRadar.ViewModels.RoomDetails;

namespace RoomToRentRadar.Views.RoomDetails;

public partial class RoomComparisonPage : ContentPage
{
    private readonly RoomComparisonViewModel _viewModel;
    private readonly IAuthenticationSessionService _session;
    private readonly RoomComparisonImageShare _imageShare;
    private readonly ILogger<RoomComparisonPage>? _logger;
    private CancellationTokenSource? _shareLoad;
    private bool _isVisible;

    public RoomComparisonPage(RoomComparisonViewModel viewModel, IAuthenticationSessionService session,
        RoomComparisonImageShare imageShare, ILogger<RoomComparisonPage>? logger = null)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _session = session;
        _imageShare = imageShare;
        _logger = logger;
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
        _shareLoad?.Cancel();
        _viewModel.CancelLoad();
        base.OnDisappearing();
    }

    private void OnCurrentUserChanged(object? sender, AuthUser? user) => Dispatcher.Dispatch(async () =>
    {
        if (_isVisible)
        {
            _shareLoad?.Cancel();
            await _viewModel.SynchronizeSessionAsync();
        }
    });

    private async void OnShareImageClicked(object? sender, EventArgs e)
    {
        if (!_isVisible || _shareLoad is not null)
        {
            return;
        }

        using var load = new CancellationTokenSource();
        _shareLoad = load;
        var sessionEpoch = _session.SessionEpoch;
        try
        {
            await _viewModel.ShareImageAsync((image, token) => _imageShare.ShareAsync(
                async (stream, captureToken) =>
                {
                    await RoomComparisonImageView.WritePngAsync(ExportHost, image, stream, captureToken);
                    if (_session.SessionEpoch != sessionEpoch)
                    {
                        load.Cancel();
                    }
                },
                image.Title, GetShareButtonBounds(), token), load.Token);
        }
        catch (OperationCanceledException) when (load.IsCancellationRequested)
        {
            // A navigation or session change invalidated the current export.
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Could not share the room comparison image.");
            if (_isVisible && !load.IsCancellationRequested)
            {
                var strings = LocalizationResourceManager.Instance;
                await DisplayAlertAsync(strings["Comparison_ShareImage"], strings["Comparison_ShareImageError"], "OK");
            }
        }
        finally
        {
            _shareLoad = null;
        }
    }

    private Rect GetShareButtonBounds()
    {
        var x = ShareImageButton.X;
        var y = ShareImageButton.Y;
        for (var parent = ShareImageButton.Parent; parent is VisualElement element && element is not Page; parent = element.Parent)
        {
            x += element.X;
            y += element.Y;
        }

        return new Rect(x, y, ShareImageButton.Width, ShareImageButton.Height);
    }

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
        ComparisonTable.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(76)));
        for (var row = 0; row < RoomComparisonImage.HeadingKeys.Count; row++)
        {
            var heading = MakeLabel(strings[RoomComparisonImage.HeadingKeys[row]], isHeader: true);
            heading.FontSize = 11;
            AddCell(row, 0, heading, isHeader: true);
        }

        for (var index = 0; index < _viewModel.Columns.Count; index++)
        {
            var column = _viewModel.Columns[index];
            var gridColumn = index + 1;
            ComparisonTable.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(125)));

            var title = MakeBoundLabel(column, Binding.Create(static (RoomComparisonColumn item) => item.Title), isHeader: true);
            var removeButton = new Button
            {
                Style = (Style)Resources["ComparisonRemoveAction"],
                Text = strings["Comparison_Remove"],
                Command = _viewModel.RemoveRoomCommand,
                CommandParameter = column.Room.Id,
                BindingContext = column,
                HorizontalOptions = LayoutOptions.Start
            };
            removeButton.SetBinding(SemanticProperties.DescriptionProperty,
                Binding.Create(static (RoomComparisonColumn item) => item.RemoveDescription));
            AddCell(0, gridColumn, new VerticalStackLayout { Spacing = 3, Children = { title, removeButton } }, isHeader: true);
            AddCell(1, gridColumn, MakeMetric(column, Binding.Create(static (RoomComparisonColumn item) => item.RentText),
                Binding.Create(static (RoomComparisonColumn item) => item.HasLowestRent), RoomComparisonImage.AdvantageLabel(ComparisonAdvantage.Rent)));
            AddCell(2, gridColumn, MakeMetric(column, Binding.Create(static (RoomComparisonColumn item) => item.DepositText),
                Binding.Create(static (RoomComparisonColumn item) => item.HasLowestDeposit), RoomComparisonImage.AdvantageLabel(ComparisonAdvantage.Deposit)));
            AddCell(3, gridColumn, MakeMetric(column, Binding.Create(static (RoomComparisonColumn item) => item.AreaText),
                Binding.Create(static (RoomComparisonColumn item) => item.HasLargestArea), RoomComparisonImage.AdvantageLabel(ComparisonAdvantage.Area)));
            AddCell(4, gridColumn, MakeMetric(column, Binding.Create(static (RoomComparisonColumn item) => item.TravelText),
                Binding.Create(static (RoomComparisonColumn item) => item.HasFastestDrive), RoomComparisonImage.AdvantageLabel(ComparisonAdvantage.DrivingTime)));
            AddCell(5, gridColumn, MakeBoundLabel(column, Binding.Create(static (RoomComparisonColumn item) => item.AmenitiesText)));
            AddCell(6, gridColumn, MakeBoundLabel(column, Binding.Create(static (RoomComparisonColumn item) => item.SecurityText)));
            AddCell(7, gridColumn, MakeBoundLabel(column, Binding.Create(static (RoomComparisonColumn item) => item.StatusText)));
        }
    }

    private View MakeMetric(RoomComparisonColumn column, BindingBase value, BindingBase showBadge, string badgeText)
    {
        var badgeLabel = new Label
        {
            Style = (Style)Resources["ComparisonAdvantageText"],
            Text = badgeText,
            LineBreakMode = LineBreakMode.WordWrap
        };
        var badge = new Border
        {
            Style = (Style)Resources["ComparisonAdvantageBadge"],
            Content = badgeLabel,
            BindingContext = column,
            HorizontalOptions = LayoutOptions.Start
        };
        badge.SetBinding(IsVisibleProperty, showBadge);

        return new VerticalStackLayout
        {
            Spacing = 5,
            Children = { MakeBoundLabel(column, value, isHeader: true), badge }
        };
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
        FontFamily = isHeader ? "OpenSansSemibold" : "OpenSansRegular",
        FontSize = isHeader ? 14 : 12,
        LineBreakMode = LineBreakMode.WordWrap
    };
}
