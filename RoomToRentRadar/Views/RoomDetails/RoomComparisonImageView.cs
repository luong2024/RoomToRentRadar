using Microsoft.Maui.Media;
using RoomToRentRadar.ViewModels.RoomDetails;

namespace RoomToRentRadar.Views.RoomDetails;

internal static class RoomComparisonImageView
{
    private const int LabelWidth = 140;
    private const int RoomWidth = 190;

    internal static async Task WritePngAsync(AbsoluteLayout host, RoomComparisonImage image,
        Stream destination, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var exportView = CreateView(image);
        var width = exportView.WidthRequest;
        AbsoluteLayout.SetLayoutBounds(exportView, new Rect(-width, 0, width, AbsoluteLayout.AutoSize));
        host.Add(exportView);

        try
        {
            IView view = exportView;
            var size = view.Measure(width, double.PositiveInfinity);
            if (size.Height <= 0 || !double.IsFinite(size.Height))
            {
                throw new InvalidOperationException("The comparison image has no measurable content.");
            }

            var bounds = new Rect(-width, 0, width, Math.Ceiling(size.Height));
            AbsoluteLayout.SetLayoutBounds(exportView, bounds);
            view.Arrange(bounds);
            cancellationToken.ThrowIfCancellationRequested();
            await CaptureAsync(view, bounds.Size, destination);
        }
        finally
        {
            host.Remove(exportView);
            exportView.DisconnectHandlers();
        }
    }

    internal static VerticalStackLayout CreateView(RoomComparisonImage image)
    {
        var table = new Grid { BackgroundColor = Color.FromArgb("#D6DCE6"), RowSpacing = 1, ColumnSpacing = 1 };
        table.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(LabelWidth - 1)));
        for (var column = 0; column < image.Columns.Count; column++)
        {
            table.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(RoomWidth - 1)));
        }

        for (var row = 0; row < image.Headings.Count; row++)
        {
            table.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            table.Add(CreateCell(new RoomComparisonImage.Cell(image.Headings[row]), isHeader: true), 0, row);
            for (var column = 0; column < image.Columns.Count; column++)
            {
                table.Add(CreateCell(image.Columns[column][row], isHeader: row == 0), column + 1, row);
            }
        }

        var title = new VerticalStackLayout
        {
            Padding = new Thickness(12),
            Spacing = 4,
            Children = { CreateLabel(image.Title, 21, isHeader: true), CreateLabel(image.RouteDescription, 13) }
        };
        return new VerticalStackLayout
        {
            WidthRequest = LabelWidth + RoomWidth * image.Columns.Count,
            BackgroundColor = Colors.White,
            Children = { title, table }
        };
    }

    private static VerticalStackLayout CreateCell(RoomComparisonImage.Cell cell, bool isHeader)
    {
        var content = new VerticalStackLayout
        {
            Padding = new Thickness(12),
            Spacing = 5,
            BackgroundColor = isHeader ? Color.FromArgb("#EDF2FA") : Colors.White,
            Children = { CreateLabel(cell.Text, 15, isHeader) }
        };
        if (cell.Badge is { } badge)
        {
            var label = CreateLabel(badge, 11, isHeader: true);
            label.TextColor = Color.FromArgb("#1D4ED8");
            label.BackgroundColor = Color.FromArgb("#EFF6FF");
            label.Padding = new Thickness(6, 3);
            label.HorizontalOptions = LayoutOptions.Start;
            content.Add(label);
        }
        return content;
    }

    private static Label CreateLabel(string text, double fontSize, bool isHeader = false) => new()
    {
        Text = text,
        TextColor = Color.FromArgb("#172338"),
        FontSize = fontSize,
        FontAttributes = isHeader ? FontAttributes.Bold : FontAttributes.None,
        LineBreakMode = LineBreakMode.CharacterWrap
    };

    private static async Task CaptureAsync(IView view, Size size, Stream destination)
    {
#if ANDROID
        // A window capture on Android can include only the on-screen portion of the table.
        if (view.Handler?.PlatformView is not Android.Views.View nativeView)
        {
            throw new InvalidOperationException("The comparison image view is not attached.");
        }

        var density = nativeView.Resources?.DisplayMetrics?.Density ?? 1f;
        var width = (int)Math.Ceiling(size.Width * density);
        var height = (int)Math.Ceiling(size.Height * density);
        var measure = Android.Views.MeasureSpecMode.Exactly;
        nativeView.Measure(Android.Views.View.MeasureSpec.MakeMeasureSpec(width, measure),
            Android.Views.View.MeasureSpec.MakeMeasureSpec(height, measure));
        nativeView.Layout(nativeView.Left, nativeView.Top, nativeView.Left + width, nativeView.Top + height);

        var scale = Math.Min(1f, 4096f / Math.Max(width, height));
        using var bitmap = Android.Graphics.Bitmap.CreateBitmap(Math.Max(1, (int)Math.Ceiling(width * scale)),
            Math.Max(1, (int)Math.Ceiling(height * scale)), Android.Graphics.Bitmap.Config.Argb8888!);
        using (var canvas = new Android.Graphics.Canvas(bitmap))
        {
            canvas.Scale(scale, scale);
            nativeView.Draw(canvas);
        }

        if (!await bitmap.CompressAsync(Android.Graphics.Bitmap.CompressFormat.Png!, 100, destination))
        {
            throw new InvalidDataException("The comparison image could not be encoded as PNG.");
        }
#elif IOS || MACCATALYST
        if (view.Handler?.PlatformView is not UIKit.UIView nativeView)
        {
            throw new InvalidOperationException("The comparison image view is not attached.");
        }

        nativeView.LayoutIfNeeded();
        using var format = new UIKit.UIGraphicsImageRendererFormat { Opaque = true, Scale = 2 };
        using var renderer = new UIKit.UIGraphicsImageRenderer(nativeView.Bounds.Size, format);
        using var bitmap = renderer.CreateImage(context => nativeView.Layer.RenderInContext(context.CGContext));
        using var data = bitmap.AsPNG() ?? throw new InvalidDataException("The comparison image could not be encoded as PNG.");
        using var png = data.AsStream();
        await png.CopyToAsync(destination);
#else
        var capture = await view.CaptureAsync();
        if (capture is null || capture.Width == 0 || capture.Height == 0)
        {
            throw new InvalidOperationException("The comparison image could not be captured.");
        }

        await capture.CopyToAsync(destination, ScreenshotFormat.Png);
#endif
    }
}
