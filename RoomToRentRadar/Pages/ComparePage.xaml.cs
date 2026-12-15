using System.ComponentModel;
using Fonts;
using Microsoft.Maui.Controls.Shapes;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.Services.Compare.Core;

namespace RoomToRentRadar.Pages;

public partial class ComparePage : ContentPage
{
    private const double MinFitRoomColumnWidth = 114;
    private const double HorizontalScrollRoomColumnWidth = 152;
    private const double MinLabelColumnWidth = 104;
    private const double MaxLabelColumnWidth = 128;
    private const double SectionHeaderHeight = 36;
    private const double BreakdownToggleRowHeight = 48;
    private const double MinAmenityRowHeight = 48;
    private const double MinDataRowHeight = 56;

    private readonly ComparePageModel _viewModel;
    private bool _isSubscribed;
    private bool _isSyncingHorizontalScroll;
    private double _lastLayoutWidth;

    private ScrollView? _headerHorizontalScroll;
    private ScrollView? _matrixHorizontalScroll;

    public ComparePage(ComparePageModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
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
        if (width > 0 && Math.Abs(width - _lastLayoutWidth) >= 8)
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
            or nameof(ComparePageModel.IsCostBreakdownExpanded)
            or nameof(ComparePageModel.HasFilteredRowsEmpty))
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

    private async void OnHeaderHorizontalScrolled(object? sender, ScrolledEventArgs e)
    {
        if (_isSyncingHorizontalScroll || _matrixHorizontalScroll is null)
        {
            return;
        }

        _isSyncingHorizontalScroll = true;
        try
        {
            await _matrixHorizontalScroll.ScrollToAsync(e.ScrollX, 0, animated: false);
        }
        finally
        {
            _isSyncingHorizontalScroll = false;
        }
    }

    private async void OnMatrixHorizontalScrolled(object? sender, ScrolledEventArgs e)
    {
        if (_isSyncingHorizontalScroll || _headerHorizontalScroll is null)
        {
            return;
        }

        _isSyncingHorizontalScroll = true;
        try
        {
            await _headerHorizontalScroll.ScrollToAsync(e.ScrollX, 0, animated: false);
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

        var viewportWidth = Width > 0 ? Width : (_lastLayoutWidth > 0 ? _lastLayoutWidth : 390);
        var labelWidth = Math.Clamp(Math.Round(viewportWidth * 0.29), MinLabelColumnWidth, MaxLabelColumnWidth);
        var remainingWidth = Math.Max(220, viewportWidth - labelWidth);
        var fitToScreen = remainingWidth / table.Columns.Count >= MinFitRoomColumnWidth;

        // 1. Build Pinned Sticky Room Header (Defect D2 + D3 + D4 fixed)
        if (fitToScreen)
        {
            StickyHeaderHost.Add(BuildUnifiedStickyHeader(table, labelWidth));
        }
        else
        {
            StickyHeaderHost.Add(BuildScrollableStickyHeader(table, labelWidth, HorizontalScrollRoomColumnWidth));
        }

        if (_viewModel.HasFilteredRowsEmpty)
        {
            return;
        }

        var visibleRows = _viewModel.VisibleRows.ToList();

        // 2. Build Sectioned Comparison Matrix (Defect D1 + D3 + D5 fixed)
        if (fitToScreen)
        {
            MatrixHost.Add(BuildUnifiedMatrix(table, visibleRows, labelWidth));
        }
        else
        {
            MatrixHost.Add(BuildScrollableMatrix(table, visibleRows, labelWidth, HorizontalScrollRoomColumnWidth));
        }
    }

    private View BuildUnifiedStickyHeader(ComparisonTableModel table, double labelWidth)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(labelWidth) });
        for (var c = 0; c < table.Columns.Count; c++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Star });
        }

        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.Add(BuildHeaderCornerCell(), 0, 0);

        for (var c = 0; c < table.Columns.Count; c++)
        {
            grid.Add(BuildColumnHeaderCell(table.Columns[c]), c + 1, 0);
        }

        return grid;
    }

    private View BuildScrollableStickyHeader(ComparisonTableModel table, double labelWidth, double roomColumnWidth)
    {
        var container = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = new GridLength(labelWidth) },
                new ColumnDefinition { Width = GridLength.Star }
            }
        };

        var corner = BuildHeaderCornerCell();
        container.Add(corner, 0, 0);

        var columnsGrid = new Grid();
        columnsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (var c = 0; c < table.Columns.Count; c++)
        {
            columnsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(roomColumnWidth) });
            columnsGrid.Add(BuildColumnHeaderCell(table.Columns[c]), c, 0);
        }

        _headerHorizontalScroll = new ScrollView
        {
            Orientation = ScrollOrientation.Horizontal,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Never,
            Content = columnsGrid
        };
        _headerHorizontalScroll.Scrolled += OnHeaderHorizontalScrolled;

        container.Add(_headerHorizontalScroll, 1, 0);
        return container;
    }

    private View BuildUnifiedMatrix(
        ComparisonTableModel table,
        IReadOnlyList<ComparisonRowModel> visibleRows,
        double labelWidth)
    {
        var grid = new Grid();
        var totalCols = table.Columns.Count + 1;
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(labelWidth) });
        for (var c = 0; c < table.Columns.Count; c++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Star });
        }

        var items = BuildMatrixItems(table, visibleRows);
        var gridRow = 0;
        var dataStripeIndex = 0;

        foreach (var item in items)
        {
            switch (item)
            {
                case SectionHeaderItem section:
                    grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                    var header = BuildSectionHeaderView(section.Title);
                    grid.Add(header, 0, gridRow);
                    Grid.SetColumnSpan(header, totalCols);
                    gridRow++;
                    dataStripeIndex = 0;
                    break;

                case BreakdownToggleItem toggle:
                    grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                    var toggleBar = BuildBreakdownToggleRow(toggle.Label, toggle.IsExpanded, toggle.ShowIncompleteBadge);
                    grid.Add(toggleBar, 0, gridRow);
                    Grid.SetColumnSpan(toggleBar, totalCols);
                    gridRow++;
                    break;

                case DataRowItem dataItem:
                    grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                    var isAlternate = dataStripeIndex % 2 == 1;
                    var minHeight = dataItem.Row.Kind is ComparisonRowKind.Amenity or ComparisonRowKind.AmenityEmpty
                        ? MinAmenityRowHeight
                        : MinDataRowHeight;

                    var labelCell = BuildStickyLabelCell(dataItem.Row.Label, isAlternate, minHeight);
                    grid.Add(labelCell, 0, gridRow);

                    for (var c = 0; c < dataItem.Row.Cells.Count; c++)
                    {
                        var dataCell = BuildDataCell(dataItem.Row, dataItem.Row.Cells[c], isAlternate, minHeight);
                        grid.Add(dataCell, c + 1, gridRow);
                    }

                    gridRow++;
                    dataStripeIndex++;
                    break;
            }
        }

        return grid;
    }

    private View BuildScrollableMatrix(
        ComparisonTableModel table,
        IReadOnlyList<ComparisonRowModel> visibleRows,
        double labelWidth,
        double roomColumnWidth)
    {
        var outer = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = new GridLength(labelWidth) },
                new ColumnDefinition { Width = GridLength.Star }
            }
        };

        var stickyGrid = new Grid();
        stickyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(labelWidth) });

        var columnsGrid = new Grid();
        for (var c = 0; c < table.Columns.Count; c++)
        {
            columnsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(roomColumnWidth) });
        }

        var items = BuildMatrixItems(table, visibleRows);
        var gridRow = 0;
        var dataStripeIndex = 0;

        foreach (var item in items)
        {
            switch (item)
            {
                case SectionHeaderItem section:
                {
                    var leftRowDef = new RowDefinition { Height = new GridLength(SectionHeaderHeight) };
                    var rightRowDef = new RowDefinition { Height = new GridLength(SectionHeaderHeight) };
                    stickyGrid.RowDefinitions.Add(leftRowDef);
                    columnsGrid.RowDefinitions.Add(rightRowDef);

                    stickyGrid.Add(BuildSectionHeaderView(section.Title), 0, gridRow);
                    var rightStrip = BuildSectionHeaderFiller();
                    columnsGrid.Add(rightStrip, 0, gridRow);
                    Grid.SetColumnSpan(rightStrip, table.Columns.Count);

                    gridRow++;
                    dataStripeIndex = 0;
                    break;
                }

                case BreakdownToggleItem toggle:
                {
                    var leftRowDef = new RowDefinition { Height = new GridLength(BreakdownToggleRowHeight) };
                    var rightRowDef = new RowDefinition { Height = new GridLength(BreakdownToggleRowHeight) };
                    stickyGrid.RowDefinitions.Add(leftRowDef);
                    columnsGrid.RowDefinitions.Add(rightRowDef);

                    stickyGrid.Add(BuildBreakdownToggleLeftCell(toggle.IsExpanded, toggle.ShowIncompleteBadge), 0, gridRow);
                    var rightToggle = BuildBreakdownToggleRightCell(toggle.Label, toggle.ShowIncompleteBadge);
                    columnsGrid.Add(rightToggle, 0, gridRow);
                    Grid.SetColumnSpan(rightToggle, table.Columns.Count);

                    gridRow++;
                    break;
                }

                case DataRowItem dataItem:
                {
                    var estimatedHeight = EstimateRowHeight(dataItem.Row);
                    var leftRowDef = new RowDefinition { Height = new GridLength(estimatedHeight) };
                    var rightRowDef = new RowDefinition { Height = new GridLength(estimatedHeight) };
                    stickyGrid.RowDefinitions.Add(leftRowDef);
                    columnsGrid.RowDefinitions.Add(rightRowDef);

                    var isAlternate = dataStripeIndex % 2 == 1;
                    var minHeight = dataItem.Row.Kind is ComparisonRowKind.Amenity or ComparisonRowKind.AmenityEmpty
                        ? MinAmenityRowHeight
                        : MinDataRowHeight;

                    var labelCell = BuildStickyLabelCell(dataItem.Row.Label, isAlternate, minHeight);
                    stickyGrid.Add(labelCell, 0, gridRow);

                    var rowCells = new List<View>(dataItem.Row.Cells.Count + 1) { labelCell };
                    for (var c = 0; c < dataItem.Row.Cells.Count; c++)
                    {
                        var dataCell = BuildDataCell(dataItem.Row, dataItem.Row.Cells[c], isAlternate, minHeight);
                        columnsGrid.Add(dataCell, c, gridRow);
                        rowCells.Add(dataCell);
                    }

                    // Keep sticky row height synchronized with measured content height so text never clips.
                    AttachRowHeightSync(rowCells, leftRowDef, rightRowDef, estimatedHeight);

                    gridRow++;
                    dataStripeIndex++;
                    break;
                }
            }
        }

        _matrixHorizontalScroll = new ScrollView
        {
            Orientation = ScrollOrientation.Horizontal,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Default,
            Content = columnsGrid
        };
        _matrixHorizontalScroll.Scrolled += OnMatrixHorizontalScrolled;

        outer.Add(stickyGrid, 0, 0);
        outer.Add(_matrixHorizontalScroll, 1, 0);
        return outer;
    }

    private List<MatrixItem> BuildMatrixItems(ComparisonTableModel table, IReadOnlyList<ComparisonRowModel> visibleRows)
    {
        var items = new List<MatrixItem>(visibleRows.Count + 8);
        var titles = _viewModel.SectionTitles;
        var seenSections = new HashSet<ComparisonSectionKind>();
        var breakdownToggleInserted = false;

        foreach (var row in visibleRows)
        {
            // Insert collapsible Utility Breakdown toggle right after CostAndValue rows (before breakdown or next section).
            if (!breakdownToggleInserted
                && table.HasCostBreakdown
                && row.Section != ComparisonSectionKind.CostAndValue)
            {
                items.Add(new BreakdownToggleItem(
                    _viewModel.BreakdownToggleText,
                    _viewModel.IsCostBreakdownExpanded,
                    table.HasIncompleteUtilities || table.HasAnyOtherFeesNote));
                breakdownToggleInserted = true;
            }

            if (row.Section != ComparisonSectionKind.CostBreakdown && seenSections.Add(row.Section))
            {
                var sectionTitle = titles.TryGetValue(row.Section, out var text) ? text : row.Section.ToString();
                items.Add(new SectionHeaderItem(sectionTitle));
            }

            items.Add(new DataRowItem(row));
        }

        if (!breakdownToggleInserted && table.HasCostBreakdown)
        {
            items.Add(new BreakdownToggleItem(
                _viewModel.BreakdownToggleText,
                _viewModel.IsCostBreakdownExpanded,
                table.HasIncompleteUtilities || table.HasAnyOtherFeesNote));
        }

        return items;
    }

    private View BuildHeaderCornerCell()
    {
        var cell = CreateBorderedCell(isAlternate: false, isBestValue: false, showRightBorder: true);
        var label = new Label
        {
            Text = _viewModel.CriteriaHeaderText,
            FontFamily = "OpenSansSemibold",
            FontSize = 12,
            VerticalOptions = LayoutOptions.End,
            Margin = new Thickness(10, 8)
        };
        SetThemeTextColor(label, "TextSecondaryLight", "TextSecondaryDark");
        cell.Content = label;
        return cell;
    }

    private View BuildColumnHeaderCell(ComparisonColumnModel column)
    {
        var cell = CreateBorderedCell(isAlternate: false, isBestValue: false, showRightBorder: true);
        var stack = new VerticalStackLayout
        {
            Padding = new Thickness(8, 8, 8, 8),
            Spacing = 6
        };

        // Cover image + clean 28x28 visual remove pill inside an invisible >= 48x48 dp tap target (Defect D4 fixed)
        var coverHost = new Grid { HeightRequest = 74 };
        var imageBorder = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 10 },
            Padding = 0
        };
        var imageGrid = new Grid();
        imageGrid.Add(new Image
        {
            Source = "room_placeholder.png",
            Aspect = Aspect.AspectFill
        });
        if (Uri.TryCreate(column.CoverThumbUrl, UriKind.Absolute, out var coverUri)
            && (coverUri.Scheme == Uri.UriSchemeHttp || coverUri.Scheme == Uri.UriSchemeHttps))
        {
            imageGrid.Add(new Image
            {
                Source = new UriImageSource { Uri = coverUri, CacheValidity = TimeSpan.FromDays(7) },
                Aspect = Aspect.AspectFill
            });
        }
        imageBorder.Content = imageGrid;
        imageBorder.GestureRecognizers.Add(new TapGestureRecognizer
        {
            Command = _viewModel.OpenRoomDetailCommand,
            CommandParameter = column.RoomId
        });
        coverHost.Add(imageBorder);

        var removeHitTarget = new Grid
        {
            WidthRequest = 48,
            HeightRequest = 48,
            HorizontalOptions = LayoutOptions.End,
            VerticalOptions = LayoutOptions.Start,
            Margin = new Thickness(0, -6, -6, 0)
        };
        SemanticProperties.SetDescription(removeHitTarget, column.RemoveDescription);
        removeHitTarget.GestureRecognizers.Add(new TapGestureRecognizer
        {
            Command = _viewModel.RemoveRoomCommand,
            CommandParameter = column.RoomId
        });

        var removePill = new Border
        {
            WidthRequest = 28,
            HeightRequest = 28,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 14 },
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            Opacity = 0.95
        };
        SetThemeBackground(removePill, "SurfaceElevatedLight", "SurfaceElevatedDark");
        SetThemeStroke(removePill, "BorderSubtleLight", "BorderSubtleDark");

        var dismissGlyph = new Label
        {
            Text = FluentUI.dismiss_16_regular,
            FontFamily = FluentUI.FontFamily,
            FontSize = 14,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center
        };
        SetThemeTextColor(dismissGlyph, "TextPrimaryLight", "TextPrimaryDark");
        AutomationProperties.SetIsInAccessibleTree(dismissGlyph, false);
        removePill.Content = dismissGlyph;
        removeHitTarget.Add(removePill);
        coverHost.Add(removeHitTarget);

        stack.Add(coverHost);

        // Room title (2 lines max, tappable -> detail)
        var titleLabel = new Label
        {
            Text = column.Title,
            FontFamily = "OpenSansSemibold",
            FontSize = 12,
            FontAttributes = FontAttributes.Bold,
            MaxLines = 2,
            LineBreakMode = LineBreakMode.TailTruncation
        };
        SetThemeTextColor(titleLabel, "TextPrimaryLight", "TextPrimaryDark");
        titleLabel.GestureRecognizers.Add(new TapGestureRecognizer
        {
            Command = _viewModel.OpenRoomDetailCommand,
            CommandParameter = column.RoomId
        });
        stack.Add(titleLabel);

        // Unavailable badge (UC-13 A2)
        if (column.IsUnavailable && !string.IsNullOrWhiteSpace(column.StatusBadgeText))
        {
            var pill = new Border
            {
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = 999 },
                Padding = new Thickness(6, 2),
                HorizontalOptions = LayoutOptions.Start
            };
            SetThemeBackground(pill, "StatusWarningSubtleLight", "StatusWarningSubtleDark");

            var badgeLabel = new Label
            {
                Text = column.StatusBadgeText,
                FontFamily = "OpenSansSemibold",
                FontSize = 10,
                LineBreakMode = LineBreakMode.TailTruncation
            };
            SetThemeTextColor(badgeLabel, "StatusWarningTextLight", "StatusWarningDark");
            pill.Content = badgeLabel;
            stack.Add(pill);
        }

        cell.Content = stack;
        return cell;
    }

    private View BuildSectionHeaderView(string title)
    {
        var border = new Border
        {
            StrokeThickness = 0.5,
            StrokeShape = new Rectangle(),
            Padding = new Thickness(12, 8),
            MinimumHeightRequest = SectionHeaderHeight
        };
        SetThemeBackground(border, "SurfaceSubtleLight", "SurfaceSubtleDark");
        SetThemeStroke(border, "BorderSubtleLight", "BorderSubtleDark");

        var label = new Label
        {
            Text = title.ToUpperInvariant(),
            FontFamily = "OpenSansSemibold",
            FontSize = 11,
            FontAttributes = FontAttributes.Bold,
            VerticalOptions = LayoutOptions.Center,
            LineBreakMode = LineBreakMode.TailTruncation
        };
        SetThemeTextColor(label, "TextSecondaryLight", "TextSecondaryDark");
        border.Content = label;
        return border;
    }

    private static View BuildSectionHeaderFiller()
    {
        var border = new Border
        {
            StrokeThickness = 0.5,
            StrokeShape = new Rectangle(),
            MinimumHeightRequest = SectionHeaderHeight
        };
        SetThemeBackground(border, "SurfaceSubtleLight", "SurfaceSubtleDark");
        SetThemeStroke(border, "BorderSubtleLight", "BorderSubtleDark");
        return border;
    }

    private View BuildBreakdownToggleRow(string labelText, bool isExpanded, bool showIncompleteBadge)
    {
        var border = new Border
        {
            StrokeThickness = 0.5,
            StrokeShape = new Rectangle(),
            HeightRequest = BreakdownToggleRowHeight,
            Padding = new Thickness(12, 0)
        };
        SetThemeBackground(border, "SurfaceCardLight", "SurfaceCardDark");
        SetThemeStroke(border, "BorderSubtleLight", "BorderSubtleDark");
        SemanticProperties.SetDescription(border, labelText);
        border.GestureRecognizers.Add(new TapGestureRecognizer
        {
            Command = _viewModel.ToggleCostBreakdownCommand
        });

        var rowGrid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition { Width = GridLength.Star },
                new ColumnDefinition { Width = GridLength.Auto }
            },
            ColumnSpacing = 8,
            VerticalOptions = LayoutOptions.Center
        };

        var chevron = new Label
        {
            Text = isExpanded ? FluentUI.chevron_up_16_regular : FluentUI.chevron_down_16_regular,
            FontFamily = FluentUI.FontFamily,
            FontSize = 16,
            VerticalOptions = LayoutOptions.Center
        };
        SetThemeTextColor(chevron, "TextBrandLight", "TextBrandDark");
        AutomationProperties.SetIsInAccessibleTree(chevron, false);
        rowGrid.Add(chevron, 0, 0);

        var title = new Label
        {
            Text = labelText,
            FontFamily = "OpenSansSemibold",
            FontSize = 13,
            VerticalOptions = LayoutOptions.Center,
            LineBreakMode = LineBreakMode.TailTruncation
        };
        SetThemeTextColor(title, "TextBrandLight", "TextBrandDark");
        rowGrid.Add(title, 1, 0);

        if (showIncompleteBadge)
        {
            rowGrid.Add(BuildIncompletePill(), 2, 0);
        }

        border.Content = rowGrid;
        return border;
    }

    private View BuildBreakdownToggleLeftCell(bool isExpanded, bool showIncompleteBadge)
    {
        var border = new Border
        {
            StrokeThickness = 0.5,
            StrokeShape = new Rectangle(),
            HeightRequest = BreakdownToggleRowHeight,
            Padding = new Thickness(10, 0)
        };
        SetThemeBackground(border, "SurfaceCardLight", "SurfaceCardDark");
        SetThemeStroke(border, "BorderSubtleLight", "BorderSubtleDark");
        SemanticProperties.SetDescription(border, _viewModel.BreakdownToggleText);
        border.GestureRecognizers.Add(new TapGestureRecognizer
        {
            Command = _viewModel.ToggleCostBreakdownCommand
        });

        var row = new HorizontalStackLayout
        {
            Spacing = 6,
            VerticalOptions = LayoutOptions.Center
        };
        var chevron = new Label
        {
            Text = isExpanded ? FluentUI.chevron_up_16_regular : FluentUI.chevron_down_16_regular,
            FontFamily = FluentUI.FontFamily,
            FontSize = 16,
            VerticalOptions = LayoutOptions.Center
        };
        SetThemeTextColor(chevron, "TextBrandLight", "TextBrandDark");
        AutomationProperties.SetIsInAccessibleTree(chevron, false);
        row.Add(chevron);

        if (showIncompleteBadge)
        {
            row.Add(BuildIncompletePill());
        }

        border.Content = row;
        return border;
    }

    private View BuildBreakdownToggleRightCell(string labelText, bool showIncompleteBadge)
    {
        var border = new Border
        {
            StrokeThickness = 0.5,
            StrokeShape = new Rectangle(),
            HeightRequest = BreakdownToggleRowHeight,
            Padding = new Thickness(12, 0)
        };
        SetThemeBackground(border, "SurfaceCardLight", "SurfaceCardDark");
        SetThemeStroke(border, "BorderSubtleLight", "BorderSubtleDark");
        border.GestureRecognizers.Add(new TapGestureRecognizer
        {
            Command = _viewModel.ToggleCostBreakdownCommand
        });

        var title = new Label
        {
            Text = labelText,
            FontFamily = "OpenSansSemibold",
            FontSize = 13,
            VerticalOptions = LayoutOptions.Center,
            LineBreakMode = LineBreakMode.TailTruncation
        };
        SetThemeTextColor(title, "TextBrandLight", "TextBrandDark");
        border.Content = title;
        return border;
    }

    private View BuildIncompletePill()
    {
        var pill = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 999 },
            Padding = new Thickness(8, 3),
            VerticalOptions = LayoutOptions.Center
        };
        SetThemeBackground(pill, "StatusWarningSubtleLight", "StatusWarningSubtleDark");

        var row = new HorizontalStackLayout { Spacing = 4, VerticalOptions = LayoutOptions.Center };
        var warnIcon = new Label
        {
            Text = FluentUI.warning_16_regular,
            FontFamily = FluentUI.FontFamily,
            FontSize = 12,
            VerticalOptions = LayoutOptions.Center
        };
        SetThemeTextColor(warnIcon, "StatusWarningTextLight", "StatusWarningDark");
        AutomationProperties.SetIsInAccessibleTree(warnIcon, false);

        var badgeText = new Label
        {
            Text = _viewModel.IncompleteBadgeText,
            FontFamily = "OpenSansSemibold",
            FontSize = 11,
            VerticalOptions = LayoutOptions.Center
        };
        SetThemeTextColor(badgeText, "StatusWarningTextLight", "StatusWarningDark");

        row.Add(warnIcon);
        row.Add(badgeText);
        pill.Content = row;
        return pill;
    }

    private static View BuildStickyLabelCell(string labelText, bool isAlternate, double minHeight)
    {
        var cell = CreateBorderedCell(isAlternate, isBestValue: false, showRightBorder: true);
        cell.MinimumHeightRequest = minHeight;

        var label = new Label
        {
            Text = labelText,
            FontFamily = "OpenSansSemibold",
            FontSize = 12,
            VerticalOptions = LayoutOptions.Center,
            MaxLines = 3,
            LineBreakMode = LineBreakMode.WordWrap,
            Margin = new Thickness(10, 8)
        };
        SetThemeTextColor(label, "TextSecondaryLight", "TextSecondaryDark");
        cell.Content = label;
        return cell;
    }

    private static View BuildDataCell(ComparisonRowModel row, ComparisonCellModel cellModel, bool isAlternate, double minHeight)
    {
        var cell = CreateBorderedCell(isAlternate, cellModel.IsBestValue, showRightBorder: true);
        cell.MinimumHeightRequest = minHeight;
        SemanticProperties.SetDescription(cell, cellModel.AccessibilityText);

        if (row.Kind == ComparisonRowKind.Amenity && cellModel.HasAmenity.HasValue)
        {
            var glyph = new Label
            {
                Text = cellModel.HasAmenity.Value ? FluentUI.checkmark_20_regular : FluentUI.dismiss_16_regular,
                FontFamily = FluentUI.FontFamily,
                FontSize = cellModel.HasAmenity.Value ? 20 : 16,
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Center
            };
            SetThemeTextColor(
                glyph,
                cellModel.HasAmenity.Value ? "StatusSuccessTextLight" : "TextMutedLight",
                cellModel.HasAmenity.Value ? "StatusSuccessDark" : "TextMutedDark");
            AutomationProperties.SetIsInAccessibleTree(glyph, false);
            cell.Content = glyph;
            return cell;
        }

        var stack = new VerticalStackLayout
        {
            Spacing = 3,
            VerticalOptions = LayoutOptions.Center,
            Padding = new Thickness(10, 8)
        };

        // Slot 1: Primary value
        var valueLabel = new Label
        {
            Text = cellModel.DisplayText,
            FontFamily = row.Kind == ComparisonRowKind.AmenityEmpty ? "OpenSansRegular" : "OpenSansSemibold",
            FontSize = 13,
            FontAttributes = cellModel.IsBestValue ? FontAttributes.Bold : FontAttributes.None,
            MaxLines = 3,
            LineBreakMode = LineBreakMode.WordWrap
        };
        if (cellModel.IsBestValue)
        {
            SetThemeTextColor(valueLabel, "StatusSuccessTextLight", "StatusSuccessDark");
        }
        else if (cellModel.IsCaution)
        {
            SetThemeTextColor(valueLabel, "StatusWarningTextLight", "StatusWarningDark");
        }
        else if (cellModel.IsUnavailable)
        {
            SetThemeTextColor(valueLabel, "TextSecondaryLight", "TextSecondaryDark");
        }
        else
        {
            SetThemeTextColor(valueLabel, "TextPrimaryLight", "TextPrimaryDark");
        }
        stack.Add(valueLabel);

        // Slot 2: SubText (ALWAYS shown independently even when IsBestValue is true — fixes Sprint 2 D1!)
        if (!string.IsNullOrWhiteSpace(cellModel.SubText))
        {
            var subLabel = new Label
            {
                Text = cellModel.SubText,
                FontFamily = cellModel.IsCaution ? "OpenSansSemibold" : "OpenSansRegular",
                FontSize = 11,
                MaxLines = 2,
                LineBreakMode = LineBreakMode.WordWrap
            };
            if (cellModel.IsCaution)
            {
                SetThemeTextColor(subLabel, "StatusWarningTextLight", "StatusWarningDark");
            }
            else
            {
                SetThemeTextColor(subLabel, "TextSecondaryLight", "TextSecondaryDark");
            }

            stack.Add(subLabel);
        }

        // Slot 3: Best Value badge OR inline real-value delta pill
        if (cellModel.IsBestValue && !string.IsNullOrWhiteSpace(cellModel.BestValueBadgeText))
        {
            var badgeRow = new HorizontalStackLayout { Spacing = 4, VerticalOptions = LayoutOptions.Center };
            var check = new Label
            {
                Text = FluentUI.checkmark_circle_16_regular,
                FontFamily = FluentUI.FontFamily,
                FontSize = 13,
                VerticalOptions = LayoutOptions.Center
            };
            SetThemeTextColor(check, "StatusSuccessTextLight", "StatusSuccessDark");
            AutomationProperties.SetIsInAccessibleTree(check, false);

            var badgeText = new Label
            {
                Text = cellModel.BestValueBadgeText,
                FontFamily = "OpenSansSemibold",
                FontSize = 11,
                FontAttributes = FontAttributes.Bold,
                VerticalOptions = LayoutOptions.Center
            };
            SetThemeTextColor(badgeText, "StatusSuccessTextLight", "StatusSuccessDark");

            badgeRow.Add(check);
            badgeRow.Add(badgeText);
            stack.Add(badgeRow);
        }
        else if (!string.IsNullOrWhiteSpace(cellModel.DeltaText))
        {
            var deltaPill = new Border
            {
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = 6 },
                Padding = new Thickness(6, 2),
                HorizontalOptions = LayoutOptions.Start
            };
            SetThemeBackground(deltaPill, "SurfaceSubtleLight", "SurfaceSubtleDark");

            var deltaLabel = new Label
            {
                Text = cellModel.DeltaText,
                FontFamily = "OpenSansSemibold",
                FontSize = 11,
                LineBreakMode = LineBreakMode.TailTruncation
            };
            SetThemeTextColor(deltaLabel, "TextSecondaryLight", "TextSecondaryDark");
            deltaPill.Content = deltaLabel;
            stack.Add(deltaPill);
        }

        cell.Content = stack;
        return cell;
    }

    private static double EstimateRowHeight(ComparisonRowModel row)
    {
        if (row.Kind is ComparisonRowKind.Amenity or ComparisonRowKind.AmenityEmpty)
        {
            return MinAmenityRowHeight;
        }

        var maxSlots = 1;
        foreach (var cell in row.Cells)
        {
            var slots = 1;
            if (!string.IsNullOrWhiteSpace(cell.SubText))
            {
                slots++;
            }

            if (cell.IsBestValue || !string.IsNullOrWhiteSpace(cell.DeltaText))
            {
                slots++;
            }

            if (slots > maxSlots)
            {
                maxSlots = slots;
            }
        }

        return maxSlots switch
        {
            >= 3 => 92,
            2 => 74,
            _ => MinDataRowHeight
        };
    }

    private static void AttachRowHeightSync(
        IReadOnlyList<View> rowCells,
        RowDefinition leftRowDef,
        RowDefinition rightRowDef,
        double baselineHeight)
    {
        var currentMax = baselineHeight;
        foreach (var cell in rowCells)
        {
            cell.SizeChanged += (_, _) =>
            {
                var desired = cell.Measure(cell.Width > 0 ? cell.Width : HorizontalScrollRoomColumnWidth, double.PositiveInfinity).Height;
                if (double.IsFinite(desired) && desired > currentMax + 1)
                {
                    currentMax = Math.Ceiling(desired);
                    leftRowDef.Height = new GridLength(currentMax);
                    rightRowDef.Height = new GridLength(currentMax);
                }
            };
        }
    }

    private static Border CreateBorderedCell(bool isAlternate, bool isBestValue, bool showRightBorder)
    {
        var border = new Border
        {
            StrokeThickness = 0.5,
            StrokeShape = new Rectangle(),
            Padding = 0
        };

        if (isBestValue)
        {
            SetThemeBackground(border, "ActionAccentSubtleLight", "ActionAccentSubtleDark");
        }
        else if (isAlternate)
        {
            SetThemeBackground(border, "SurfaceCanvasLight", "SurfaceCanvasDark");
        }
        else
        {
            SetThemeBackground(border, "SurfaceCardLight", "SurfaceCardDark");
        }

        if (showRightBorder)
        {
            SetThemeStroke(border, "BorderSubtleLight", "BorderSubtleDark");
        }

        return border;
    }

    private static void SetThemeBackground(VisualElement element, string lightKey, string darkKey)
    {
        if (TryGetColors(lightKey, darkKey, out var light, out var dark))
        {
            element.SetAppThemeColor(VisualElement.BackgroundColorProperty, light, dark);
        }
    }

    private static void SetThemeTextColor(Label label, string lightKey, string darkKey)
    {
        if (TryGetColors(lightKey, darkKey, out var light, out var dark))
        {
            label.SetAppThemeColor(Label.TextColorProperty, light, dark);
        }
    }

    private static void SetThemeStroke(Border border, string lightKey, string darkKey)
    {
        if (TryGetColors(lightKey, darkKey, out var light, out var dark))
        {
            border.SetAppTheme(Border.StrokeProperty, new SolidColorBrush(light), new SolidColorBrush(dark));
        }
    }

    private static bool TryGetColors(string lightKey, string darkKey, out Color light, out Color dark)
    {
        var resources = Microsoft.Maui.Controls.Application.Current?.Resources;
        if (resources is not null
            && resources.TryGetValue(lightKey, out var lightObj) && lightObj is Color l
            && resources.TryGetValue(darkKey, out var darkObj) && darkObj is Color d)
        {
            light = l;
            dark = d;
            return true;
        }

        light = Colors.Transparent;
        dark = Colors.Transparent;
        return false;
    }

    private abstract record MatrixItem;
    private sealed record SectionHeaderItem(string Title) : MatrixItem;
    private sealed record BreakdownToggleItem(string Label, bool IsExpanded, bool ShowIncompleteBadge) : MatrixItem;
    private sealed record DataRowItem(ComparisonRowModel Row) : MatrixItem;
}
