using System.ComponentModel;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.Services.Compare.Core;

namespace RoomToRentRadar.Pages;

public partial class ComparePage : ContentPage
{
    private const double MinFitRoomColumnWidth = 114;
    private const double HorizontalScrollRoomColumnWidth = 152;
    private const double MinLabelColumnWidth = 104;
    private const double MaxLabelColumnWidth = 128;
    private const double DefaultViewportWidth = 390;
    private const double LabelWidthRatio = 0.29;
    private const double ResizeRebuildThreshold = 8;

    private readonly ComparePageModel _viewModel;
    private readonly CompareMatrixViewBuilder _matrixBuilder;
    private bool _isSubscribed;
    private bool _isSyncingHorizontalScroll;
    private double _lastLayoutWidth;

    private ScrollView? _headerHorizontalScroll;
    private ScrollView? _matrixHorizontalScroll;

    public ComparePage(ComparePageModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
        _matrixBuilder = new CompareMatrixViewBuilder(_viewModel);
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (!_isSubscribed)
        {
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
            _isSubscribed = true;
        }

        await _viewModel.InitializeAsync();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        if (_isSubscribed)
        {
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            _isSubscribed = false;
        }
    }

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        if (width > 0 && Math.Abs(width - _lastLayoutWidth) >= ResizeRebuildThreshold)
        {
            _lastLayoutWidth = width;
            if (_viewModel.CurrentTable is not null)
            {
                RebuildMatrix(_viewModel.CurrentTable);
            }
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ComparePageModel.CurrentTable)
            or nameof(ComparePageModel.ShowDifferencesOnly)
            or nameof(ComparePageModel.IsCostBreakdownExpanded))
        {
            MainThread.BeginInvokeOnMainThread(() => RebuildMatrix(_viewModel.CurrentTable));
        }
    }

    private void DetachHorizontalScrollSync()
    {
        if (_headerHorizontalScroll is not null)
        {
            _headerHorizontalScroll.Scrolled -= OnHeaderHorizontalScrolled;
            _headerHorizontalScroll = null;
        }

        if (_matrixHorizontalScroll is not null)
        {
            _matrixHorizontalScroll.Scrolled -= OnMatrixHorizontalScrolled;
            _matrixHorizontalScroll = null;
        }
    }

    private void OnHeaderHorizontalScrolled(object? sender, ScrolledEventArgs e) =>
        _ = SyncHorizontalScrollAsync(_matrixHorizontalScroll, e.ScrollX);

    private void OnMatrixHorizontalScrolled(object? sender, ScrolledEventArgs e) =>
        _ = SyncHorizontalScrollAsync(_headerHorizontalScroll, e.ScrollX);

    private async Task SyncHorizontalScrollAsync(ScrollView? target, double scrollX)
    {
        if (_isSyncingHorizontalScroll || target is null)
        {
            return;
        }

        _isSyncingHorizontalScroll = true;
        try
        {
            await target.ScrollToAsync(scrollX, 0, animated: false);
        }
        finally
        {
            _isSyncingHorizontalScroll = false;
        }
    }

    private void RebuildMatrix(ComparisonTableModel? table)
    {
        DetachHorizontalScrollSync();
        StickyHeaderHost.Children.Clear();
        MatrixHost.Children.Clear();

        if (table is null || table.Columns.Count == 0)
        {
            return;
        }

        var viewportWidth = Width > 0 ? Width : (_lastLayoutWidth > 0 ? _lastLayoutWidth : DefaultViewportWidth);
        var labelWidth = Math.Clamp(Math.Round(viewportWidth * LabelWidthRatio), MinLabelColumnWidth, MaxLabelColumnWidth);
        var remainingWidth = Math.Max(220, viewportWidth - labelWidth);
        var fitToScreen = remainingWidth / table.Columns.Count >= MinFitRoomColumnWidth;

        if (fitToScreen)
        {
            StickyHeaderHost.Add(_matrixBuilder.BuildUnifiedStickyHeader(table, labelWidth));
        }
        else
        {
            var (headerHost, headerScroll) = _matrixBuilder.BuildScrollableStickyHeader(
                table, labelWidth, HorizontalScrollRoomColumnWidth);
            _headerHorizontalScroll = headerScroll;
            _headerHorizontalScroll.Scrolled += OnHeaderHorizontalScrolled;
            StickyHeaderHost.Add(headerHost);
        }

        if (_viewModel.HasFilteredRowsEmpty)
        {
            return;
        }

        var visibleRows = _viewModel.VisibleRows.ToList();
        if (fitToScreen)
        {
            MatrixHost.Add(_matrixBuilder.BuildUnifiedMatrix(table, visibleRows, labelWidth));
        }
        else
        {
            var (matrixHost, matrixScroll) = _matrixBuilder.BuildScrollableMatrix(
                table, visibleRows, labelWidth, HorizontalScrollRoomColumnWidth);
            _matrixHorizontalScroll = matrixScroll;
            _matrixHorizontalScroll.Scrolled += OnMatrixHorizontalScrolled;
            MatrixHost.Add(matrixHost);
        }
    }
}
