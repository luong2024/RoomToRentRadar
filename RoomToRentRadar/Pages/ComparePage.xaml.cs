using System.ComponentModel;
using Fonts;
using Microsoft.Maui.Controls.Shapes;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.Services.Compare.Core;

namespace RoomToRentRadar.Pages;

public partial class ComparePage : ContentPage
{
    private const double HeaderRowHeight = 184;
    private const double StandardRowHeight = 62;
    private const double TallRowHeight = 76;
    private const double AmenityRowHeight = 52;
    private const double RoomColumnWidth = 176;

    private readonly ComparePageModel _viewModel;

    public ComparePage(ComparePageModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        Unloaded += OnPageUnloaded;
    }

    private void OnPageUnloaded(object? sender, EventArgs e)
    {
        Unloaded -= OnPageUnloaded;
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await _viewModel.InitializeAsync();
        RebuildMatrix(_viewModel.CurrentTable);
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ComparePageModel.CurrentTable))
        {
            MainThread.BeginInvokeOnMainThread(() => RebuildMatrix(_viewModel.CurrentTable));
        }
    }

    private void RebuildMatrix(ComparisonTableModel? table)
    {
        StickyLabelsGrid.Children.Clear();
        StickyLabelsGrid.RowDefinitions.Clear();
        ColumnsGrid.Children.Clear();
        ColumnsGrid.RowDefinitions.Clear();
        ColumnsGrid.ColumnDefinitions.Clear();

        if (table is null || table.Columns.Count == 0)
        {
            return;
        }

        // Row 0: Room headers
        StickyLabelsGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(HeaderRowHeight) });
        ColumnsGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(HeaderRowHeight) });

        for (var c = 0; c < table.Columns.Count; c++)
        {
            ColumnsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(RoomColumnWidth) });
        }

        // Top-left sticky corner cell
        var cornerCell = CreateBorderedCell(isAlternate: false, isBestValue: false, showRightBorder: true);
        StickyLabelsGrid.Add(cornerCell, 0, 0);

        for (var c = 0; c < table.Columns.Count; c++)
        {
            var headerCell = BuildColumnHeaderCell(table.Columns[c]);
            ColumnsGrid.Add(headerCell, c, 0);
        }

        // Data & Amenity rows (1..N) with strictly synchronized heights across both grids
        for (var r = 0; r < table.Rows.Count; r++)
        {
            var row = table.Rows[r];
            var rowHeight = GetRowHeight(row);
            var gridRow = r + 1;
            var isAlternate = r % 2 == 1;

            StickyLabelsGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(rowHeight) });
            ColumnsGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(rowHeight) });

            var labelCell = BuildStickyLabelCell(row.Label, isAlternate);
            StickyLabelsGrid.Add(labelCell, 0, gridRow);

            for (var c = 0; c < row.Cells.Count; c++)
            {
                var dataCell = BuildDataCell(row, row.Cells[c], isAlternate);
                ColumnsGrid.Add(dataCell, c, gridRow);
            }
        }
    }

    private View BuildColumnHeaderCell(ComparisonColumnModel column)
    {
        var cell = CreateBorderedCell(isAlternate: false, isBestValue: false, showRightBorder: true);
        var stack = new VerticalStackLayout
        {
            Padding = new Thickness(10, 10, 10, 8),
            Spacing = 6
        };

        // Cover image with placeholder + remove button overlay (>= 48x48 dp touch target)
        var coverHost = new Grid { HeightRequest = 92 };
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
        var openDetailTap = new TapGestureRecognizer
        {
            Command = _viewModel.OpenRoomDetailCommand,
            CommandParameter = column.RoomId
        };
        imageBorder.GestureRecognizers.Add(openDetailTap);
        coverHost.Add(imageBorder);

        var removeBtn = new Border
        {
            WidthRequest = 48,
            HeightRequest = 48,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 24 },
            HorizontalOptions = LayoutOptions.End,
            VerticalOptions = LayoutOptions.Start,
            Margin = new Thickness(0, -4, -4, 0),
            Opacity = 0.94
        };
        SetThemeBackground(removeBtn, "SurfaceElevatedLight", "SurfaceElevatedDark");
        SemanticProperties.SetDescription(removeBtn, column.RemoveDescription);
        removeBtn.GestureRecognizers.Add(new TapGestureRecognizer
        {
            Command = _viewModel.RemoveRoomCommand,
            CommandParameter = column.RoomId
        });
        var dismissGlyph = new Label
        {
            Text = FluentUI.dismiss_16_regular,
            FontFamily = FluentUI.FontFamily,
            FontSize = 16,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center
        };
        SetThemeTextColor(dismissGlyph, "TextPrimaryLight", "TextPrimaryDark");
        AutomationProperties.SetIsInAccessibleTree(dismissGlyph, false);
        removeBtn.Content = dismissGlyph;
        coverHost.Add(removeBtn);

        stack.Add(coverHost);

        // Room title (2 lines max, tappable -> detail)
        var titleLabel = new Label
        {
            Text = column.Title,
            FontFamily = "OpenSansSemibold",
            FontSize = 13,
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
                Padding = new Thickness(8, 2),
                HorizontalOptions = LayoutOptions.Start
            };
            SetThemeBackground(pill, "StatusWarningSubtleLight", "StatusWarningSubtleDark");

            var badgeLabel = new Label
            {
                Text = column.StatusBadgeText,
                FontFamily = "OpenSansSemibold",
                FontSize = 11,
                LineBreakMode = LineBreakMode.TailTruncation
            };
            SetThemeTextColor(badgeLabel, "StatusWarningTextLight", "StatusWarningDark");
            pill.Content = badgeLabel;
            stack.Add(pill);
        }

        cell.Content = stack;
        return cell;
    }

    private View BuildStickyLabelCell(string labelText, bool isAlternate)
    {
        var cell = CreateBorderedCell(isAlternate, isBestValue: false, showRightBorder: true);
        var label = new Label
        {
            Text = labelText,
            FontFamily = "OpenSansSemibold",
            FontSize = 13,
            VerticalOptions = LayoutOptions.Center,
            MaxLines = 2,
            LineBreakMode = LineBreakMode.TailTruncation,
            Margin = new Thickness(12, 6)
        };
        SetThemeTextColor(label, "TextSecondaryLight", "TextSecondaryDark");
        cell.Content = label;
        return cell;
    }

    private View BuildDataCell(ComparisonRowModel row, ComparisonCellModel cellModel, bool isAlternate)
    {
        var cell = CreateBorderedCell(isAlternate, cellModel.IsBestValue, showRightBorder: true);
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
            Padding = new Thickness(12, 6)
        };

        var valueLabel = new Label
        {
            Text = cellModel.DisplayText,
            FontFamily = row.Kind == ComparisonRowKind.AmenityEmpty ? "OpenSansRegular" : "OpenSansSemibold",
            FontSize = 14,
            FontAttributes = cellModel.IsBestValue ? FontAttributes.Bold : FontAttributes.None,
            MaxLines = 2,
            LineBreakMode = LineBreakMode.TailTruncation
        };
        if (cellModel.IsBestValue)
        {
            SetThemeTextColor(valueLabel, "StatusSuccessTextLight", "StatusSuccessDark");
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
        else if (!string.IsNullOrWhiteSpace(cellModel.SubText))
        {
            var subLabel = new Label
            {
                Text = cellModel.SubText,
                FontFamily = "OpenSansRegular",
                FontSize = 11,
                LineBreakMode = LineBreakMode.TailTruncation
            };
            SetThemeTextColor(subLabel, "TextSecondaryLight", "TextSecondaryDark");
            stack.Add(subLabel);
        }

        cell.Content = stack;
        return cell;
    }

    private static double GetRowHeight(ComparisonRowModel row)
    {
        if (row.Kind is ComparisonRowKind.Amenity or ComparisonRowKind.AmenityEmpty)
        {
            return AmenityRowHeight;
        }

        return row.Cells.Any(c => c.IsBestValue || !string.IsNullOrWhiteSpace(c.SubText))
            ? TallRowHeight
            : StandardRowHeight;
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
}
