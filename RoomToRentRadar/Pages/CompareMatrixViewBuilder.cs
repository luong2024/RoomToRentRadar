using Fonts;
using Microsoft.Maui.Controls.Shapes;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.Services.Compare.Core;

namespace RoomToRentRadar.Pages;

/// <summary>
/// Builds the pinned room header and responsive comparison matrix views for <see cref="ComparePage"/>,
/// keeping code-behind focused on page lifecycle and scroll synchronization (US10 / T10.4).
/// </summary>
internal sealed class CompareMatrixViewBuilder(ComparePageModel viewModel)
{
    private const double SectionHeaderHeight = 36;
    private const double BreakdownToggleRowHeight = 48;
    private const double MinAmenityRowHeight = 48;
    private const double MinDataRowHeight = 56;
    private const double CoverThumbnailHeight = 74;
    private const double RemovePillSize = 28;

    private readonly ComparePageModel _viewModel = viewModel;

    public View BuildUnifiedStickyHeader(ComparisonTableModel table, double labelWidth)
    {
        var grid = CreateUnifiedGrid(table.Columns.Count, labelWidth);
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.Add(BuildHeaderCornerCell(), 0, 0);

        for (var c = 0; c < table.Columns.Count; c++)
        {
            grid.Add(BuildColumnHeaderCell(table.Columns[c]), c + 1, 0);
        }

        return grid;
    }

    public (View Host, ScrollView HorizontalScroll) BuildScrollableStickyHeader(
        ComparisonTableModel table,
        double labelWidth,
        double roomColumnWidth)
    {
        var container = CreateSplitContainer(labelWidth);
        container.Add(BuildHeaderCornerCell(), 0, 0);

        var columnsGrid = new Grid();
        columnsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (var c = 0; c < table.Columns.Count; c++)
        {
            columnsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(roomColumnWidth) });
            columnsGrid.Add(BuildColumnHeaderCell(table.Columns[c]), c, 0);
        }

        var scroll = new ScrollView
        {
            Orientation = ScrollOrientation.Horizontal,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Never,
            Content = columnsGrid
        };
        container.Add(scroll, 1, 0);
        return (container, scroll);
    }

    public View BuildUnifiedMatrix(
        ComparisonTableModel table,
        IReadOnlyList<ComparisonRowModel> visibleRows,
        double labelWidth)
    {
        var grid = CreateUnifiedGrid(table.Columns.Count, labelWidth);
        var totalCols = table.Columns.Count + 1;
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
                    var minHeight = GetMinRowHeight(dataItem.Row.Kind);

                    grid.Add(BuildStickyLabelCell(dataItem.Row.Label, isAlternate, minHeight), 0, gridRow);
                    for (var c = 0; c < dataItem.Row.Cells.Count; c++)
                    {
                        grid.Add(BuildDataCell(dataItem.Row, dataItem.Row.Cells[c], isAlternate, minHeight), c + 1, gridRow);
                    }

                    gridRow++;
                    dataStripeIndex++;
                    break;
            }
        }

        return grid;
    }

    public (View Host, ScrollView HorizontalScroll) BuildScrollableMatrix(
        ComparisonTableModel table,
        IReadOnlyList<ComparisonRowModel> visibleRows,
        double labelWidth,
        double roomColumnWidth)
    {
        var outer = CreateSplitContainer(labelWidth);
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
                    AddScrollableSectionRow(stickyGrid, columnsGrid, table.Columns.Count, section.Title, gridRow);
                    gridRow++;
                    dataStripeIndex = 0;
                    break;

                case BreakdownToggleItem toggle:
                    AddScrollableBreakdownToggleRow(stickyGrid, columnsGrid, table.Columns.Count, toggle, gridRow);
                    gridRow++;
                    break;

                case DataRowItem dataItem:
                    AddScrollableDataRow(stickyGrid, columnsGrid, dataItem.Row, dataStripeIndex % 2 == 1, gridRow);
                    gridRow++;
                    dataStripeIndex++;
                    break;
            }
        }

        var scroll = new ScrollView
        {
            Orientation = ScrollOrientation.Horizontal,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Default,
            Content = columnsGrid
        };
        outer.Add(stickyGrid, 0, 0);
        outer.Add(scroll, 1, 0);
        return (outer, scroll);
    }

    private void AddScrollableSectionRow(Grid stickyGrid, Grid columnsGrid, int roomCount, string title, int gridRow)
    {
        stickyGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(SectionHeaderHeight) });
        columnsGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(SectionHeaderHeight) });

        stickyGrid.Add(BuildSectionHeaderView(title), 0, gridRow);
        var rightStrip = BuildSectionHeaderFiller();
        columnsGrid.Add(rightStrip, 0, gridRow);
        Grid.SetColumnSpan(rightStrip, roomCount);
    }

    private void AddScrollableBreakdownToggleRow(
        Grid stickyGrid,
        Grid columnsGrid,
        int roomCount,
        BreakdownToggleItem toggle,
        int gridRow)
    {
        stickyGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(BreakdownToggleRowHeight) });
        columnsGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(BreakdownToggleRowHeight) });

        stickyGrid.Add(BuildBreakdownToggleLeftCell(toggle.IsExpanded), 0, gridRow);
        var rightToggle = BuildBreakdownToggleRightCell(toggle.Label, toggle.ShowIncompleteBadge);
        columnsGrid.Add(rightToggle, 0, gridRow);
        Grid.SetColumnSpan(rightToggle, roomCount);
    }

    private static void AddScrollableDataRow(
        Grid stickyGrid,
        Grid columnsGrid,
        ComparisonRowModel row,
        bool isAlternate,
        int gridRow)
    {
        var leftRowDef = new RowDefinition { Height = GridLength.Auto };
        var rightRowDef = new RowDefinition { Height = GridLength.Auto };
        stickyGrid.RowDefinitions.Add(leftRowDef);
        columnsGrid.RowDefinitions.Add(rightRowDef);

        var minHeight = GetMinRowHeight(row.Kind);
        var labelCell = BuildStickyLabelCell(row.Label, isAlternate, minHeight);
        stickyGrid.Add(labelCell, 0, gridRow);

        var rowCells = new List<View>(row.Cells.Count + 1) { labelCell };
        for (var c = 0; c < row.Cells.Count; c++)
        {
            var dataCell = BuildDataCell(row, row.Cells[c], isAlternate, minHeight);
            columnsGrid.Add(dataCell, c, gridRow);
            rowCells.Add(dataCell);
        }

        // Sync row height from already-laid-out cell.Height (no Measure() re-entry during horizontal scroll).
        AttachRowHeightSync(rowCells, leftRowDef, rightRowDef, minHeight);
    }

    private List<MatrixItem> BuildMatrixItems(ComparisonTableModel table, IReadOnlyList<ComparisonRowModel> visibleRows)
    {
        var items = new List<MatrixItem>(visibleRows.Count + 8);
        var titles = _viewModel.SectionTitles;
        var seenSections = new HashSet<ComparisonSectionKind>();
        var breakdownToggleInserted = false;

        foreach (var row in visibleRows)
        {
            if (!breakdownToggleInserted && table.HasCostBreakdown && row.Section != ComparisonSectionKind.CostAndValue)
            {
                items.Add(CreateBreakdownToggleItem(table));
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
            items.Add(CreateBreakdownToggleItem(table));
        }

        return items;
    }

    private BreakdownToggleItem CreateBreakdownToggleItem(ComparisonTableModel table) =>
        new(_viewModel.BreakdownToggleText, _viewModel.IsCostBreakdownExpanded, table.HasIncompleteUtilities || table.HasAnyOtherFeesNote);

    private View BuildHeaderCornerCell()
    {
        var cell = CreateBorderedCell(isAlternate: false, isBestValue: false, showRightBorder: true);
        var label = new Label
        {
            Text = _viewModel.CriteriaHeaderText,
            FontFamily = ResolveFontFamily("FontFamilySemibold", "OpenSansSemibold"),
            FontSize = ResolveFontSize("FontSizeCaption", 12),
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
            Padding = new Thickness(8),
            Spacing = 6
        };

        stack.Add(BuildCoverThumbnailHost(column));
        stack.Add(BuildRoomTitleLabel(column));

        if (column.IsUnavailable && !string.IsNullOrWhiteSpace(column.StatusBadgeText))
        {
            stack.Add(BuildUnavailableBadge(column.StatusBadgeText));
        }

        cell.Content = stack;
        return cell;
    }

    private View BuildCoverThumbnailHost(ComparisonColumnModel column)
    {
        var coverHost = new Grid { HeightRequest = CoverThumbnailHeight };
        var imageBorder = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 10 },
            Padding = 0
        };

        var imageGrid = new Grid();
        imageGrid.Add(new Image { Source = "room_placeholder.png", Aspect = Aspect.AspectFill });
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
        coverHost.Add(BuildRemoveHitTarget(column));
        return coverHost;
    }

    private View BuildRemoveHitTarget(ComparisonColumnModel column)
    {
        // Invisible 48x48 dp touch target wrapping a 28x28 dp visual badge so cover photos remain clear (ui-ux-spec §7).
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
            WidthRequest = RemovePillSize,
            HeightRequest = RemovePillSize,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = RemovePillSize / 2 },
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
            FontSize = ResolveFontSize("FontSizeBodyMedium", 14),
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center
        };
        SetThemeTextColor(dismissGlyph, "TextPrimaryLight", "TextPrimaryDark");
        AutomationProperties.SetIsInAccessibleTree(dismissGlyph, false);

        removePill.Content = dismissGlyph;
        removeHitTarget.Add(removePill);
        return removeHitTarget;
    }

    private View BuildRoomTitleLabel(ComparisonColumnModel column)
    {
        var titleLabel = new Label
        {
            Text = column.Title,
            FontFamily = ResolveFontFamily("FontFamilySemibold", "OpenSansSemibold"),
            FontSize = ResolveFontSize("FontSizeCaption", 12),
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
        return titleLabel;
    }

    private static View BuildUnavailableBadge(string statusBadgeText)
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
            Text = statusBadgeText,
            FontFamily = ResolveFontFamily("FontFamilySemibold", "OpenSansSemibold"),
            FontSize = ResolveFontSize("FontSizeBadge", 11),
            LineBreakMode = LineBreakMode.TailTruncation
        };
        SetThemeTextColor(badgeLabel, "StatusWarningTextLight", "StatusWarningDark");
        pill.Content = badgeLabel;
        return pill;
    }

    private static View BuildSectionHeaderView(string title)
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
            FontFamily = ResolveFontFamily("FontFamilySemibold", "OpenSansSemibold"),
            FontSize = ResolveFontSize("FontSizeBadge", 11),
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
        var border = CreateBreakdownToggleBorder(labelText, new Thickness(12, 0));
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

        rowGrid.Add(BuildBreakdownChevron(isExpanded), 0, 0);
        rowGrid.Add(BuildBreakdownToggleTitle(labelText), 1, 0);

        if (showIncompleteBadge)
        {
            rowGrid.Add(BuildIncompletePill(), 2, 0);
        }

        border.Content = rowGrid;
        return border;
    }

    private View BuildBreakdownToggleLeftCell(bool isExpanded)
    {
        var border = CreateBreakdownToggleBorder(_viewModel.BreakdownToggleText, new Thickness(10, 0));
        var chevron = BuildBreakdownChevron(isExpanded);
        chevron.HorizontalOptions = LayoutOptions.Start;
        border.Content = chevron;
        return border;
    }

    private View BuildBreakdownToggleRightCell(string labelText, bool showIncompleteBadge)
    {
        var border = CreateBreakdownToggleBorder(labelText, new Thickness(12, 0));
        var rowGrid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Star },
                new ColumnDefinition { Width = GridLength.Auto }
            },
            ColumnSpacing = 8,
            VerticalOptions = LayoutOptions.Center
        };

        rowGrid.Add(BuildBreakdownToggleTitle(labelText), 0, 0);
        if (showIncompleteBadge)
        {
            rowGrid.Add(BuildIncompletePill(), 1, 0);
        }

        border.Content = rowGrid;
        return border;
    }

    private Border CreateBreakdownToggleBorder(string accessibleDescription, Thickness padding)
    {
        var border = new Border
        {
            StrokeThickness = 0.5,
            StrokeShape = new Rectangle(),
            HeightRequest = BreakdownToggleRowHeight,
            Padding = padding
        };
        SetThemeBackground(border, "SurfaceCardLight", "SurfaceCardDark");
        SetThemeStroke(border, "BorderSubtleLight", "BorderSubtleDark");
        SemanticProperties.SetDescription(border, accessibleDescription);
        border.GestureRecognizers.Add(new TapGestureRecognizer
        {
            Command = _viewModel.ToggleCostBreakdownCommand
        });
        return border;
    }

    private static Label BuildBreakdownChevron(bool isExpanded)
    {
        var chevron = new Label
        {
            Text = isExpanded ? FluentUI.chevron_up_16_regular : FluentUI.chevron_down_16_regular,
            FontFamily = FluentUI.FontFamily,
            FontSize = 16,
            VerticalOptions = LayoutOptions.Center
        };
        SetThemeTextColor(chevron, "TextBrandLight", "TextBrandDark");
        AutomationProperties.SetIsInAccessibleTree(chevron, false);
        return chevron;
    }

    private static Label BuildBreakdownToggleTitle(string labelText)
    {
        var title = new Label
        {
            Text = labelText,
            FontFamily = ResolveFontFamily("FontFamilySemibold", "OpenSansSemibold"),
            FontSize = ResolveFontSize("FontSizeBodyMedium", 14),
            VerticalOptions = LayoutOptions.Center,
            LineBreakMode = LineBreakMode.TailTruncation
        };
        SetThemeTextColor(title, "TextBrandLight", "TextBrandDark");
        return title;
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
            FontSize = ResolveFontSize("FontSizeCaption", 12),
            VerticalOptions = LayoutOptions.Center
        };
        SetThemeTextColor(warnIcon, "StatusWarningTextLight", "StatusWarningDark");
        AutomationProperties.SetIsInAccessibleTree(warnIcon, false);

        var badgeText = new Label
        {
            Text = _viewModel.IncompleteBadgeText,
            FontFamily = ResolveFontFamily("FontFamilySemibold", "OpenSansSemibold"),
            FontSize = ResolveFontSize("FontSizeBadge", 11),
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
            FontFamily = ResolveFontFamily("FontFamilySemibold", "OpenSansSemibold"),
            FontSize = ResolveFontSize("FontSizeCaption", 12),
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
            cell.Content = BuildAmenityGlyph(cellModel.HasAmenity.Value);
            return cell;
        }

        var stack = new VerticalStackLayout
        {
            Spacing = 3,
            VerticalOptions = LayoutOptions.Center,
            Padding = new Thickness(10, 8)
        };

        stack.Add(BuildCellValueLabel(row.Kind, cellModel));

        // SubText always renders independently even on Best Value cells (preserves "Verified" on SafetyScore).
        if (!string.IsNullOrWhiteSpace(cellModel.SubText))
        {
            stack.Add(BuildCellSubTextLabel(cellModel));
        }

        if (cellModel.IsBestValue && !string.IsNullOrWhiteSpace(cellModel.BestValueBadgeText))
        {
            stack.Add(BuildBestValueBadge(cellModel.BestValueBadgeText));
        }
        else if (!string.IsNullOrWhiteSpace(cellModel.DeltaText))
        {
            stack.Add(BuildDeltaPill(cellModel.DeltaText));
        }

        cell.Content = stack;
        return cell;
    }

    private static Label BuildAmenityGlyph(bool hasAmenity)
    {
        var glyph = new Label
        {
            Text = hasAmenity ? FluentUI.checkmark_20_regular : FluentUI.dismiss_16_regular,
            FontFamily = FluentUI.FontFamily,
            FontSize = hasAmenity ? 20 : 16,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center
        };
        SetThemeTextColor(
            glyph,
            hasAmenity ? "StatusSuccessTextLight" : "TextMutedLight",
            hasAmenity ? "StatusSuccessDark" : "TextMutedDark");
        AutomationProperties.SetIsInAccessibleTree(glyph, false);
        return glyph;
    }

    private static Label BuildCellValueLabel(ComparisonRowKind kind, ComparisonCellModel cellModel)
    {
        var valueLabel = new Label
        {
            Text = cellModel.DisplayText,
            FontFamily = kind == ComparisonRowKind.AmenityEmpty
                ? ResolveFontFamily("FontFamilyRegular", "OpenSansRegular")
                : ResolveFontFamily("FontFamilySemibold", "OpenSansSemibold"),
            FontSize = ResolveFontSize("FontSizeBodyMedium", 14),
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

        return valueLabel;
    }

    private static Label BuildCellSubTextLabel(ComparisonCellModel cellModel)
    {
        var subLabel = new Label
        {
            Text = cellModel.SubText,
            FontFamily = cellModel.IsCaution
                ? ResolveFontFamily("FontFamilySemibold", "OpenSansSemibold")
                : ResolveFontFamily("FontFamilyRegular", "OpenSansRegular"),
            FontSize = ResolveFontSize("FontSizeBadge", 11),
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

        return subLabel;
    }

    private static View BuildBestValueBadge(string badgeText)
    {
        var badgeRow = new HorizontalStackLayout { Spacing = 4, VerticalOptions = LayoutOptions.Center };
        var check = new Label
        {
            Text = FluentUI.checkmark_circle_16_regular,
            FontFamily = FluentUI.FontFamily,
            FontSize = ResolveFontSize("FontSizeCaption", 12),
            VerticalOptions = LayoutOptions.Center
        };
        SetThemeTextColor(check, "StatusSuccessTextLight", "StatusSuccessDark");
        AutomationProperties.SetIsInAccessibleTree(check, false);

        var label = new Label
        {
            Text = badgeText,
            FontFamily = ResolveFontFamily("FontFamilySemibold", "OpenSansSemibold"),
            FontSize = ResolveFontSize("FontSizeBadge", 11),
            FontAttributes = FontAttributes.Bold,
            VerticalOptions = LayoutOptions.Center
        };
        SetThemeTextColor(label, "StatusSuccessTextLight", "StatusSuccessDark");

        badgeRow.Add(check);
        badgeRow.Add(label);
        return badgeRow;
    }

    private static View BuildDeltaPill(string deltaText)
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
            Text = deltaText,
            FontFamily = ResolveFontFamily("FontFamilySemibold", "OpenSansSemibold"),
            FontSize = ResolveFontSize("FontSizeBadge", 11),
            LineBreakMode = LineBreakMode.TailTruncation
        };
        SetThemeTextColor(deltaLabel, "TextSecondaryLight", "TextSecondaryDark");
        deltaPill.Content = deltaLabel;
        return deltaPill;
    }

    private static void AttachRowHeightSync(
        IReadOnlyList<View> rowCells,
        RowDefinition leftRowDef,
        RowDefinition rightRowDef,
        double baselineHeight)
    {
        var syncedHeight = baselineHeight;
        foreach (var cell in rowCells)
        {
            cell.SizeChanged += (_, _) =>
            {
                var measuredHeight = cell.Height;
                if (double.IsFinite(measuredHeight) && measuredHeight > syncedHeight + 1)
                {
                    syncedHeight = Math.Ceiling(measuredHeight);
                    leftRowDef.Height = new GridLength(syncedHeight);
                    rightRowDef.Height = new GridLength(syncedHeight);
                }
            };
        }
    }

    private static double GetMinRowHeight(ComparisonRowKind kind) =>
        kind is ComparisonRowKind.Amenity or ComparisonRowKind.AmenityEmpty
            ? MinAmenityRowHeight
            : MinDataRowHeight;

    private static Grid CreateUnifiedGrid(int roomCount, double labelWidth)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(labelWidth) });
        for (var c = 0; c < roomCount; c++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Star });
        }

        return grid;
    }

    private static Grid CreateSplitContainer(double labelWidth) =>
        new()
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = new GridLength(labelWidth) },
                new ColumnDefinition { Width = GridLength.Star }
            }
        };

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

    private static string ResolveFontFamily(string resourceKey, string fallback) =>
        Microsoft.Maui.Controls.Application.Current?.Resources is { } resources
        && resources.TryGetValue(resourceKey, out var value)
        && value is string fontFamily
            ? fontFamily
            : fallback;

    private static double ResolveFontSize(string resourceKey, double fallback) =>
        Microsoft.Maui.Controls.Application.Current?.Resources is { } resources
        && resources.TryGetValue(resourceKey, out var value)
        && value is double fontSize
            ? fontSize
            : fallback;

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
