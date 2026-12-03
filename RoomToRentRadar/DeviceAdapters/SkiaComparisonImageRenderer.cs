using RoomToRentRadar.Services.Compare.Core;
using SkiaSharp;

namespace RoomToRentRadar.DeviceAdapters;

/// <summary>
/// Renders a complete, non-clipped light-theme PNG of the comparison table using SkiaSharp
/// with bundled OpenSans fonts for full Vietnamese diacritics (US10 AC3, UC-14, BR-CPR-03).
/// </summary>
public sealed class SkiaComparisonImageRenderer : IComparisonImageRenderer
{
    private const int CanvasWidth = 1080;
    private const float OuterMargin = 28f;
    private const float HeaderHeight = 132f;
    private const float ColumnHeaderHeight = 112f;
    private const float StandardRowHeight = 68f;
    private const float TallRowHeight = 84f;
    private const float AmenityRowHeight = 56f;
    private const float FooterHeight = 62f;
    private const float LabelColumnWidth = 260f;
    private const float CellPadding = 14f;

    private static readonly SKColor BrandNavy = SKColor.Parse("#163A5F");
    private static readonly SKColor BrandAccent = SKColor.Parse("#4CB5AE");
    private static readonly SKColor CanvasBg = SKColor.Parse("#F4F7FA");
    private static readonly SKColor CardBg = SKColor.Parse("#FFFFFF");
    private static readonly SKColor RowAltBg = SKColor.Parse("#F8FAFC");
    private static readonly SKColor BestValueBg = SKColor.Parse("#E6F6F5");
    private static readonly SKColor SuccessGreen = SKColor.Parse("#15803D");
    private static readonly SKColor WarningBg = SKColor.Parse("#FEF3C7");
    private static readonly SKColor WarningText = SKColor.Parse("#B45309");
    private static readonly SKColor TextPrimary = SKColor.Parse("#1E293B");
    private static readonly SKColor TextSecondary = SKColor.Parse("#475569");
    private static readonly SKColor TextMuted = SKColor.Parse("#94A3B8");
    private static readonly SKColor BorderSubtle = SKColor.Parse("#E2E8F0");

    private readonly SemaphoreSlim _fontGate = new(1, 1);
    private SKTypeface? _regularTypeface;
    private SKTypeface? _semiboldTypeface;
    private bool _fontsLoaded;

    public async Task<byte[]> RenderPngAsync(ComparisonExportDocument document, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        ct.ThrowIfCancellationRequested();

        await EnsureFontsLoadedAsync().ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();

        return await Task.Run(() => RenderInternal(document, ct), ct).ConfigureAwait(false);
    }

    private byte[] RenderInternal(ComparisonExportDocument document, CancellationToken ct)
    {
        var table = document.Table;
        var colCount = Math.Max(table.Columns.Count, 1);
        var tableWidth = CanvasWidth - OuterMargin * 2f;
        var roomColWidth = (tableWidth - LabelColumnWidth) / colCount;

        var totalRowsHeight = 0f;
        foreach (var row in table.Rows)
        {
            totalRowsHeight += GetRowHeight(row);
        }

        var canvasHeight = (int)Math.Ceiling(
            OuterMargin + HeaderHeight + ColumnHeaderHeight + totalRowsHeight + FooterHeight + OuterMargin);

        var info = new SKImageInfo(CanvasWidth, canvasHeight, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var bitmap = new SKBitmap(info);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(CanvasBg);

        var regular = _regularTypeface ?? SKTypeface.Default;
        var semibold = _semiboldTypeface ?? regular;

        using var cardPaint = new SKPaint { Color = CardBg, IsAntialias = true, Style = SKPaintStyle.Fill };
        using var borderPaint = new SKPaint { Color = BorderSubtle, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.5f };

        var containerRect = new SKRect(OuterMargin, OuterMargin, CanvasWidth - OuterMargin, canvasHeight - OuterMargin);
        canvas.DrawRoundRect(containerRect, 18f, 18f, cardPaint);

        // Clip inside rounded card
        canvas.Save();
        using var clipPath = new SKPath();
        clipPath.AddRoundRect(containerRect, 18f, 18f);
        canvas.ClipPath(clipPath, SKClipOperation.Intersect, true);

        var y = OuterMargin;
        DrawBrandHeader(canvas, document, OuterMargin, y, tableWidth, regular, semibold);
        y += HeaderHeight;

        DrawColumnHeaders(canvas, table, OuterMargin, y, tableWidth, roomColWidth, regular, semibold);
        y += ColumnHeaderHeight;

        for (var rowIndex = 0; rowIndex < table.Rows.Count; rowIndex++)
        {
            ct.ThrowIfCancellationRequested();
            var row = table.Rows[rowIndex];
            var rowHeight = GetRowHeight(row);
            DrawRow(canvas, row, rowIndex, OuterMargin, y, tableWidth, roomColWidth, rowHeight, regular, semibold);
            y += rowHeight;
        }

        DrawFooter(canvas, document.FooterText, OuterMargin, y, tableWidth, FooterHeight, regular);
        canvas.Restore();

        canvas.DrawRoundRect(containerRect, 18f, 18f, borderPaint);

        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        return encoded.ToArray();
    }

    private static float GetRowHeight(ComparisonRowModel row)
    {
        if (row.Kind is ComparisonRowKind.Amenity or ComparisonRowKind.AmenityEmpty)
        {
            return AmenityRowHeight;
        }

        var needsTwoLines = row.Cells.Any(c => c.IsBestValue || !string.IsNullOrWhiteSpace(c.SubText));
        return needsTwoLines ? TallRowHeight : StandardRowHeight;
    }

    private static void DrawBrandHeader(
        SKCanvas canvas,
        ComparisonExportDocument doc,
        float x,
        float y,
        float width,
        SKTypeface regular,
        SKTypeface semibold)
    {
        using var bgPaint = new SKPaint { Color = BrandNavy, IsAntialias = true };
        canvas.DrawRect(new SKRect(x, y, x + width, y + HeaderHeight), bgPaint);

        using var accentPaint = new SKPaint { Color = BrandAccent, IsAntialias = true };
        canvas.DrawRect(new SKRect(x, y + HeaderHeight - 5f, x + width, y + HeaderHeight), accentPaint);

        using var appFont = new SKFont(semibold, 20f);
        using var appPaint = new SKPaint { Color = BrandAccent, IsAntialias = true };
        canvas.DrawText(doc.AppName, x + 24f, y + 38f, appFont, appPaint);

        using var titleFont = new SKFont(semibold, 30f);
        using var titlePaint = new SKPaint { Color = SKColors.White, IsAntialias = true };
        canvas.DrawText(doc.Title, x + 24f, y + 78f, titleFont, titlePaint);

        using var subFont = new SKFont(regular, 19f);
        using var subPaint = new SKPaint { Color = SKColor.Parse("#CBD5E1"), IsAntialias = true };
        canvas.DrawText(doc.SubtitleCampusAndDate, x + 24f, y + 110f, subFont, subPaint);
    }

    private static void DrawColumnHeaders(
        SKCanvas canvas,
        ComparisonTableModel table,
        float x,
        float y,
        float width,
        float roomColWidth,
        SKTypeface regular,
        SKTypeface semibold)
    {
        using var bgPaint = new SKPaint { Color = RowAltBg, IsAntialias = true };
        canvas.DrawRect(new SKRect(x, y, x + width, y + ColumnHeaderHeight), bgPaint);

        using var dividerPaint = new SKPaint { Color = BorderSubtle, StrokeWidth = 1.5f };
        canvas.DrawLine(x, y + ColumnHeaderHeight, x + width, y + ColumnHeaderHeight, dividerPaint);

        using var titleFont = new SKFont(semibold, 20f);
        using var titlePaint = new SKPaint { Color = TextPrimary, IsAntialias = true };
        using var badgeFont = new SKFont(semibold, 14f);
        using var badgeBgPaint = new SKPaint { Color = WarningBg, IsAntialias = true };
        using var badgeTextPaint = new SKPaint { Color = WarningText, IsAntialias = true };

        for (var i = 0; i < table.Columns.Count; i++)
        {
            var col = table.Columns[i];
            var colX = x + LabelColumnWidth + i * roomColWidth;
            canvas.DrawLine(colX, y, colX, y + ColumnHeaderHeight, dividerPaint);

            var lines = WrapText(col.Title, titleFont, roomColWidth - CellPadding * 2f, maxLines: 2);
            var textY = y + (col.IsUnavailable ? 32f : 44f);
            foreach (var line in lines)
            {
                canvas.DrawText(line, colX + CellPadding, textY, titleFont, titlePaint);
                textY += 25f;
            }

            if (col.IsUnavailable && !string.IsNullOrWhiteSpace(col.StatusBadgeText))
            {
                var pillY = y + ColumnHeaderHeight - 32f;
                var textWidth = badgeFont.MeasureText(col.StatusBadgeText);
                var pillRect = new SKRect(
                    colX + CellPadding,
                    pillY,
                    Math.Min(colX + roomColWidth - CellPadding, colX + CellPadding + textWidth + 18f),
                    pillY + 24f);
                canvas.DrawRoundRect(pillRect, 12f, 12f, badgeBgPaint);
                canvas.DrawText(
                    Ellipsize(col.StatusBadgeText, badgeFont, pillRect.Width - 14f),
                    pillRect.Left + 9f,
                    pillRect.Top + 17f,
                    badgeFont,
                    badgeTextPaint);
            }
        }
    }

    private static void DrawRow(
        SKCanvas canvas,
        ComparisonRowModel row,
        int rowIndex,
        float x,
        float y,
        float width,
        float roomColWidth,
        float rowHeight,
        SKTypeface regular,
        SKTypeface semibold)
    {
        var rowBgColor = rowIndex % 2 == 0 ? CardBg : RowAltBg;
        using var rowBgPaint = new SKPaint { Color = rowBgColor, IsAntialias = true };
        canvas.DrawRect(new SKRect(x, y, x + width, y + rowHeight), rowBgPaint);

        using var dividerPaint = new SKPaint { Color = BorderSubtle, StrokeWidth = 1f };
        using var labelFont = new SKFont(semibold, 18f);
        using var labelPaint = new SKPaint { Color = TextSecondary, IsAntialias = true };
        using var valueFont = new SKFont(semibold, 20f);
        using var valueRegularFont = new SKFont(regular, 19f);
        using var subFont = new SKFont(regular, 15f);
        using var badgeFont = new SKFont(semibold, 14f);

        // Draw sticky-style row label on the left
        var labelLines = WrapText(row.Label, labelFont, LabelColumnWidth - CellPadding * 2f, maxLines: 2);
        var labelBaseY = y + (rowHeight - (labelLines.Count - 1) * 22f) / 2f + 6f;
        foreach (var line in labelLines)
        {
            canvas.DrawText(line, x + CellPadding, labelBaseY, labelFont, labelPaint);
            labelBaseY += 22f;
        }

        // Draw cells
        for (var i = 0; i < row.Cells.Count; i++)
        {
            var cell = row.Cells[i];
            var cellX = x + LabelColumnWidth + i * roomColWidth;

            if (cell.IsBestValue)
            {
                using var bestBgPaint = new SKPaint { Color = BestValueBg, IsAntialias = true };
                canvas.DrawRect(new SKRect(cellX, y, cellX + roomColWidth, y + rowHeight), bestBgPaint);
            }

            canvas.DrawLine(cellX, y, cellX, y + rowHeight, dividerPaint);

            if (row.Kind == ComparisonRowKind.Amenity && cell.HasAmenity.HasValue)
            {
                DrawAmenityMark(canvas, cell.HasAmenity.Value, cellX + roomColWidth / 2f, y + rowHeight / 2f);
                continue;
            }

            var valueColor = cell.IsBestValue
                ? SuccessGreen
                : cell.IsUnavailable
                    ? TextSecondary
                    : TextPrimary;

            using var valPaint = new SKPaint { Color = valueColor, IsAntialias = true };
            var activeFont = row.Kind == ComparisonRowKind.AmenityEmpty ? valueRegularFont : valueFont;
            var valueText = Ellipsize(cell.DisplayText, activeFont, roomColWidth - CellPadding * 2f);

            var hasSub = !string.IsNullOrWhiteSpace(cell.SubText);
            var hasBadge = cell.IsBestValue && !string.IsNullOrWhiteSpace(cell.BestValueBadgeText);

            if (!hasSub && !hasBadge)
            {
                canvas.DrawText(valueText, cellX + CellPadding, y + rowHeight / 2f + 7f, activeFont, valPaint);
            }
            else
            {
                canvas.DrawText(valueText, cellX + CellPadding, y + 34f, activeFont, valPaint);

                var secondLineY = y + 60f;
                if (hasBadge)
                {
                    DrawBestValueBadge(canvas, cell.BestValueBadgeText!, cellX + CellPadding, secondLineY - 14f, badgeFont);
                }
                else if (hasSub)
                {
                    using var subPaint = new SKPaint { Color = TextSecondary, IsAntialias = true };
                    canvas.DrawText(
                        Ellipsize(cell.SubText!, subFont, roomColWidth - CellPadding * 2f),
                        cellX + CellPadding,
                        secondLineY,
                        subFont,
                        subPaint);
                }
            }
        }

        canvas.DrawLine(x, y + rowHeight, x + width, y + rowHeight, dividerPaint);
    }

    private static void DrawBestValueBadge(SKCanvas canvas, string text, float x, float topY, SKFont font)
    {
        using var checkPaint = new SKPaint
        {
            Color = SuccessGreen,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 2.4f,
            StrokeCap = SKStrokeCap.Round,
            StrokeJoin = SKStrokeJoin.Round,
            IsAntialias = true
        };

        // Crisp vector checkmark
        using var path = new SKPath();
        path.MoveTo(x + 2f, topY + 9f);
        path.LineTo(x + 6.5f, topY + 13.5f);
        path.LineTo(x + 14.5f, topY + 4.5f);
        canvas.DrawPath(path, checkPaint);

        using var textPaint = new SKPaint { Color = SuccessGreen, IsAntialias = true };
        canvas.DrawText(text, x + 20f, topY + 14f, font, textPaint);
    }

    private static void DrawAmenityMark(SKCanvas canvas, bool included, float cx, float cy)
    {
        using var paint = new SKPaint
        {
            Color = included ? SuccessGreen : TextMuted,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 3f,
            StrokeCap = SKStrokeCap.Round,
            StrokeJoin = SKStrokeJoin.Round,
            IsAntialias = true
        };

        using var path = new SKPath();
        if (included)
        {
            path.MoveTo(cx - 9f, cy);
            path.LineTo(cx - 2.5f, cy + 6.5f);
            path.LineTo(cx + 9.5f, cy - 6.5f);
        }
        else
        {
            path.MoveTo(cx - 6.5f, cy - 6.5f);
            path.LineTo(cx + 6.5f, cy + 6.5f);
            path.MoveTo(cx + 6.5f, cy - 6.5f);
            path.LineTo(cx - 6.5f, cy + 6.5f);
        }

        canvas.DrawPath(path, paint);
    }

    private static void DrawFooter(
        SKCanvas canvas,
        string footerText,
        float x,
        float y,
        float width,
        float height,
        SKTypeface regular)
    {
        using var bgPaint = new SKPaint { Color = RowAltBg, IsAntialias = true };
        canvas.DrawRect(new SKRect(x, y, x + width, y + height), bgPaint);

        using var font = new SKFont(regular, 16f);
        using var textPaint = new SKPaint { Color = TextSecondary, IsAntialias = true };
        canvas.DrawText(footerText, x + 24f, y + height / 2f + 6f, font, textPaint);
    }

    private static List<string> WrapText(string text, SKFont font, float maxWidth, int maxLines)
    {
        var result = new List<string>(maxLines);
        if (string.IsNullOrWhiteSpace(text))
        {
            return result;
        }

        var words = text.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var current = string.Empty;

        foreach (var word in words)
        {
            var candidate = string.IsNullOrEmpty(current) ? word : $"{current} {word}";
            if (font.MeasureText(candidate) <= maxWidth)
            {
                current = candidate;
                continue;
            }

            if (result.Count + 1 == maxLines)
            {
                result.Add(Ellipsize(candidate, font, maxWidth));
                return result;
            }

            if (!string.IsNullOrEmpty(current))
            {
                result.Add(current);
                current = word;
            }
            else
            {
                result.Add(Ellipsize(word, font, maxWidth));
                current = string.Empty;
            }
        }

        if (!string.IsNullOrEmpty(current) && result.Count < maxLines)
        {
            result.Add(Ellipsize(current, font, maxWidth));
        }

        return result;
    }

    private static string Ellipsize(string text, SKFont font, float maxWidth)
    {
        if (font.MeasureText(text) <= maxWidth)
        {
            return text;
        }

        const string ellipsis = "…";
        var length = text.Length;
        while (length > 1 && font.MeasureText(text[..length] + ellipsis) > maxWidth)
        {
            length--;
        }

        return text[..Math.Max(1, length)] + ellipsis;
    }

    private async Task EnsureFontsLoadedAsync()
    {
        if (_fontsLoaded)
        {
            return;
        }

        await _fontGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_fontsLoaded)
            {
                return;
            }

            _regularTypeface = await TryLoadAppFontAsync("OpenSans-Regular.ttf").ConfigureAwait(false);
            _semiboldTypeface = await TryLoadAppFontAsync("OpenSans-Semibold.ttf").ConfigureAwait(false) ?? _regularTypeface;
            _fontsLoaded = true;
        }
        finally
        {
            _fontGate.Release();
        }
    }

    private static async Task<SKTypeface?> TryLoadAppFontAsync(string fileName)
    {
        try
        {
            await using var stream = await FileSystem.OpenAppPackageFileAsync(fileName).ConfigureAwait(false);
            using var memory = new MemoryStream();
            await stream.CopyToAsync(memory).ConfigureAwait(false);
            using var data = SKData.CreateCopy(memory.ToArray());
            return SKTypeface.FromData(data);
        }
        catch
        {
            return null;
        }
    }
}
