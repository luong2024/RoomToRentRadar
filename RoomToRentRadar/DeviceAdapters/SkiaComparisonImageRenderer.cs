using RoomToRentRadar.Services.Compare.Core;
using SkiaSharp;

namespace RoomToRentRadar.DeviceAdapters;

/// <summary>
/// Renders a complete, non-clipped light-theme PNG of the comparison table including the
/// real-value Key Differences summary, section headers, BR-CPR-04 value metrics, inline deltas,
/// and parallel SubText + Best Value rendering using SkiaSharp with bundled OpenSans fonts
/// for full Vietnamese diacritics (US10 AC3, UC-14, BR-CPR-03, BR-CPR-04).
/// </summary>
public sealed class SkiaComparisonImageRenderer : IComparisonImageRenderer
{
    private const int CanvasWidth = 1080;
    private const float OuterMargin = 28f;
    private const float HeaderHeight = 132f;
    private const float ColumnHeaderHeight = 112f;
    private const float SectionHeaderHeight = 44f;
    private const float AmenityRowHeight = 56f;
    private const float FooterHeight = 62f;
    private const float LabelColumnWidth = 260f;
    private const float CellPadding = 14f;

    private static readonly SKColor BrandNavy = SKColor.Parse("#163A5F");
    private static readonly SKColor BrandAccent = SKColor.Parse("#4CB5AE");
    private static readonly SKColor CanvasBg = SKColor.Parse("#F4F7FA");
    private static readonly SKColor CardBg = SKColor.Parse("#FFFFFF");
    private static readonly SKColor RowAltBg = SKColor.Parse("#F8FAFC");
    private static readonly SKColor SectionBg = SKColor.Parse("#EEF2F6");
    private static readonly SKColor DeltaPillBg = SKColor.Parse("#E8EEF5");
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

        var regular = _regularTypeface ?? SKTypeface.Default;
        var semibold = _semiboldTypeface ?? regular;

        using var labelFont = new SKFont(semibold, 17f);
        using var valueFont = new SKFont(semibold, 19f);
        using var valueRegularFont = new SKFont(regular, 18f);
        using var subFont = new SKFont(regular, 14f);
        using var badgeFont = new SKFont(semibold, 14f);
        using var insightRoomFont = new SKFont(semibold, 18f);
        using var insightBodyFont = new SKFont(regular, 16f);
        using var cautionFont = new SKFont(semibold, 15f);

        // Measure Insights block height
        var insights = table.EffectiveInsights;
        var insightsHeight = MeasureInsightsHeight(insights, tableWidth, insightBodyFont, cautionFont);

        // Build sequence of section headers + rows with dynamically measured heights
        var renderEntries = BuildRenderEntries(document, table, roomColWidth, labelFont, valueFont, valueRegularFont, subFont);
        var totalMatrixHeight = renderEntries.Sum(entry => entry.Height);

        var canvasHeight = (int)Math.Ceiling(
            OuterMargin + HeaderHeight + insightsHeight + ColumnHeaderHeight + totalMatrixHeight + FooterHeight + OuterMargin);

        var info = new SKImageInfo(CanvasWidth, canvasHeight, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var bitmap = new SKBitmap(info);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(CanvasBg);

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

        if (insightsHeight > 0f)
        {
            DrawInsightsSection(canvas, document, insights, OuterMargin, y, tableWidth, insightsHeight, semibold, insightRoomFont, insightBodyFont, cautionFont);
            y += insightsHeight;
        }

        DrawColumnHeaders(canvas, table, OuterMargin, y, tableWidth, roomColWidth, semibold);
        y += ColumnHeaderHeight;

        var stripeIndex = 0;
        foreach (var entry in renderEntries)
        {
            ct.ThrowIfCancellationRequested();
            if (entry.SectionTitle is not null)
            {
                DrawSectionHeader(canvas, entry.SectionTitle, OuterMargin, y, tableWidth, entry.Height, semibold);
                stripeIndex = 0;
            }
            else if (entry.Row is not null)
            {
                DrawRow(
                    canvas,
                    entry.Row,
                    stripeIndex,
                    OuterMargin,
                    y,
                    tableWidth,
                    roomColWidth,
                    entry.Height,
                    labelFont,
                    valueFont,
                    valueRegularFont,
                    subFont,
                    badgeFont);
                stripeIndex++;
            }

            y += entry.Height;
        }

        DrawFooter(canvas, document.FooterText, OuterMargin, y, tableWidth, FooterHeight, regular);
        canvas.Restore();

        canvas.DrawRoundRect(containerRect, 18f, 18f, borderPaint);

        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        return encoded.ToArray();
    }

    private static float MeasureInsightsHeight(
        ComparisonInsightsSummaryModel insights,
        float tableWidth,
        SKFont bodyFont,
        SKFont cautionFont)
    {
        if (!insights.HasAnyContent)
        {
            return 0f;
        }

        var height = 22f + 28f + 12f; // top pad + section title + gap
        var boxInnerWidth = tableWidth - 48f - 28f;

        foreach (var room in insights.RoomInsights)
        {
            var boxHeight = 14f + 22f + 6f; // pad + room title
            foreach (var highlight in room.Highlights)
            {
                var lines = WrapText(highlight, bodyFont, boxInnerWidth - 22f, maxLines: 2);
                boxHeight += Math.Max(1, lines.Count) * 21f + 4f;
            }

            boxHeight += 10f;
            height += boxHeight + 10f;
        }

        if (insights.HasCaution && !string.IsNullOrWhiteSpace(insights.CautionText))
        {
            var lines = WrapText(insights.CautionText, cautionFont, boxInnerWidth - 24f, maxLines: 3);
            height += 20f + Math.Max(1, lines.Count) * 20f + 10f;
        }

        height += 12f; // bottom pad
        return height;
    }

    private static void DrawInsightsSection(
        SKCanvas canvas,
        ComparisonExportDocument doc,
        ComparisonInsightsSummaryModel insights,
        float x,
        float y,
        float width,
        float height,
        SKTypeface semibold,
        SKFont roomFont,
        SKFont bodyFont,
        SKFont cautionFont)
    {
        using var bgPaint = new SKPaint { Color = CardBg, IsAntialias = true };
        canvas.DrawRect(new SKRect(x, y, x + width, y + height), bgPaint);

        using var dividerPaint = new SKPaint { Color = BorderSubtle, StrokeWidth = 1.5f };
        canvas.DrawLine(x, y + height, x + width, y + height, dividerPaint);

        using var titleFont = new SKFont(semibold, 20f);
        using var titlePaint = new SKPaint { Color = BrandNavy, IsAntialias = true };
        using var accentDotPaint = new SKPaint { Color = BrandAccent, IsAntialias = true };

        var cursorY = y + 22f;
        canvas.DrawCircle(x + 30f, cursorY + 11f, 6f, accentDotPaint);
        var sectionTitle = string.IsNullOrWhiteSpace(doc.InsightsTitle) ? "Key differences" : doc.InsightsTitle;
        canvas.DrawText(sectionTitle, x + 44f, cursorY + 18f, titleFont, titlePaint);
        cursorY += 40f;

        var boxX = x + 24f;
        var boxWidth = width - 48f;
        var boxInnerWidth = boxWidth - 28f;

        using var roomBoxPaint = new SKPaint { Color = RowAltBg, IsAntialias = true };
        using var roomBoxStroke = new SKPaint { Color = BorderSubtle, Style = SKPaintStyle.Stroke, StrokeWidth = 1f, IsAntialias = true };
        using var roomTitlePaint = new SKPaint { Color = BrandNavy, IsAntialias = true };
        using var bodyPaint = new SKPaint { Color = TextPrimary, IsAntialias = true };

        foreach (var room in insights.RoomInsights)
        {
            var measuredLines = new List<List<string>>(room.Highlights.Count);
            var boxHeight = 14f + 22f + 6f;
            foreach (var highlight in room.Highlights)
            {
                var lines = WrapText(highlight, bodyFont, boxInnerWidth - 22f, maxLines: 2);
                measuredLines.Add(lines);
                boxHeight += Math.Max(1, lines.Count) * 21f + 4f;
            }
            boxHeight += 10f;

            var rect = new SKRect(boxX, cursorY, boxX + boxWidth, cursorY + boxHeight);
            canvas.DrawRoundRect(rect, 12f, 12f, roomBoxPaint);
            canvas.DrawRoundRect(rect, 12f, 12f, roomBoxStroke);

            var innerY = cursorY + 30f;
            canvas.DrawText(Ellipsize(room.RoomTitle, roomFont, boxInnerWidth), boxX + 14f, innerY, roomFont, roomTitlePaint);
            innerY += 24f;

            foreach (var lines in measuredLines)
            {
                DrawSmallCheckmark(canvas, boxX + 16f, innerY - 11f);
                foreach (var line in lines)
                {
                    canvas.DrawText(line, boxX + 36f, innerY, bodyFont, bodyPaint);
                    innerY += 21f;
                }

                innerY += 4f;
            }

            cursorY += boxHeight + 10f;
        }

        if (insights.HasCaution && !string.IsNullOrWhiteSpace(insights.CautionText))
        {
            var lines = WrapText(insights.CautionText, cautionFont, boxInnerWidth - 24f, maxLines: 3);
            var warnHeight = 20f + Math.Max(1, lines.Count) * 20f;
            var warnRect = new SKRect(boxX, cursorY, boxX + boxWidth, cursorY + warnHeight);

            using var warnBgPaint = new SKPaint { Color = WarningBg, IsAntialias = true };
            using var warnTextPaint = new SKPaint { Color = WarningText, IsAntialias = true };
            canvas.DrawRoundRect(warnRect, 10f, 10f, warnBgPaint);
            DrawWarningTriangle(canvas, boxX + 20f, cursorY + 20f);

            var textY = cursorY + 25f;
            foreach (var line in lines)
            {
                canvas.DrawText(line, boxX + 38f, textY, cautionFont, warnTextPaint);
                textY += 20f;
            }
        }
    }

    private static List<RenderEntry> BuildRenderEntries(
        ComparisonExportDocument doc,
        ComparisonTableModel table,
        float roomColWidth,
        SKFont labelFont,
        SKFont valueFont,
        SKFont valueRegularFont,
        SKFont subFont)
    {
        var entries = new List<RenderEntry>(table.Rows.Count + 6);
        var seenSections = new HashSet<ComparisonSectionKind>();

        foreach (var row in table.Rows)
        {
            if (doc.SectionTitles is not null
                && seenSections.Add(row.Section)
                && doc.SectionTitles.TryGetValue(row.Section, out var text)
                && !string.IsNullOrWhiteSpace(text))
            {
                entries.Add(new RenderEntry(text, null, SectionHeaderHeight));
            }

            var height = MeasureRowHeight(row, roomColWidth, labelFont, valueFont, valueRegularFont, subFont);
            entries.Add(new RenderEntry(null, row, height));
        }

        return entries;
    }

    private static float MeasureRowHeight(
        ComparisonRowModel row,
        float roomColWidth,
        SKFont labelFont,
        SKFont valueFont,
        SKFont valueRegularFont,
        SKFont subFont)
    {
        if (row.Kind == ComparisonRowKind.Amenity)
        {
            return AmenityRowHeight;
        }

        var labelLines = WrapText(row.Label, labelFont, LabelColumnWidth - CellPadding * 2f, maxLines: 2);
        var maxHeight = Math.Max(68f, 24f + Math.Max(1, labelLines.Count) * 22f);
        var activeValueFont = row.Kind == ComparisonRowKind.AmenityEmpty ? valueRegularFont : valueFont;
        var cellTextWidth = roomColWidth - CellPadding * 2f;

        foreach (var cell in row.Cells)
        {
            var valueLines = WrapText(cell.DisplayText, activeValueFont, cellTextWidth, maxLines: 2);
            var hasSub = !string.IsNullOrWhiteSpace(cell.SubText);
            var hasBadgeOrDelta = (cell.IsBestValue && !string.IsNullOrWhiteSpace(cell.BestValueBadgeText))
                || !string.IsNullOrWhiteSpace(cell.DeltaText);

            var h = 16f + Math.Max(1, valueLines.Count) * 24f;
            if (hasSub)
            {
                var subLines = WrapText(cell.SubText!, subFont, cellTextWidth, maxLines: 2);
                h += 4f + Math.Max(1, subLines.Count) * 18f;
            }

            if (hasBadgeOrDelta)
            {
                h += 26f;
            }

            h += 12f;
            if (hasSub || hasBadgeOrDelta)
            {
                h = Math.Max(84f, h);
            }

            if (h > maxHeight)
            {
                maxHeight = h;
            }
        }

        return maxHeight;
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

    private static void DrawSectionHeader(
        SKCanvas canvas,
        string sectionTitle,
        float x,
        float y,
        float width,
        float height,
        SKTypeface semibold)
    {
        using var bgPaint = new SKPaint { Color = SectionBg, IsAntialias = true };
        canvas.DrawRect(new SKRect(x, y, x + width, y + height), bgPaint);

        using var dividerPaint = new SKPaint { Color = BorderSubtle, StrokeWidth = 1f };
        canvas.DrawLine(x, y + height, x + width, y + height, dividerPaint);

        using var font = new SKFont(semibold, 15f);
        using var textPaint = new SKPaint { Color = TextSecondary, IsAntialias = true };
        canvas.DrawText(sectionTitle.ToUpperInvariant(), x + CellPadding, y + height / 2f + 5f, font, textPaint);
    }

    private static void DrawRow(
        SKCanvas canvas,
        ComparisonRowModel row,
        int stripeIndex,
        float x,
        float y,
        float width,
        float roomColWidth,
        float rowHeight,
        SKFont labelFont,
        SKFont valueFont,
        SKFont valueRegularFont,
        SKFont subFont,
        SKFont badgeFont)
    {
        var rowBgColor = stripeIndex % 2 == 0 ? CardBg : RowAltBg;
        using var rowBgPaint = new SKPaint { Color = rowBgColor, IsAntialias = true };
        canvas.DrawRect(new SKRect(x, y, x + width, y + rowHeight), rowBgPaint);

        using var dividerPaint = new SKPaint { Color = BorderSubtle, StrokeWidth = 1f };
        using var labelPaint = new SKPaint { Color = TextSecondary, IsAntialias = true };

        // Sticky-style row label on the left
        var labelLines = WrapText(row.Label, labelFont, LabelColumnWidth - CellPadding * 2f, maxLines: 2);
        var labelBaseY = y + (rowHeight - (labelLines.Count - 1) * 22f) / 2f + 6f;
        foreach (var line in labelLines)
        {
            canvas.DrawText(line, x + CellPadding, labelBaseY, labelFont, labelPaint);
            labelBaseY += 22f;
        }

        // Data cells (renders DisplayText, SubText, and BestValue/Delta independently — fixes Sprint 2 D1!)
        var cellTextWidth = roomColWidth - CellPadding * 2f;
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
                : cell.IsCaution
                    ? WarningText
                    : cell.IsUnavailable
                        ? TextSecondary
                        : TextPrimary;

            using var valPaint = new SKPaint { Color = valueColor, IsAntialias = true };
            var activeFont = row.Kind == ComparisonRowKind.AmenityEmpty ? valueRegularFont : valueFont;
            var valueLines = WrapText(cell.DisplayText, activeFont, cellTextWidth, maxLines: 2);
            var hasSub = !string.IsNullOrWhiteSpace(cell.SubText);
            var hasBadge = cell.IsBestValue && !string.IsNullOrWhiteSpace(cell.BestValueBadgeText);
            var hasDelta = !hasBadge && !string.IsNullOrWhiteSpace(cell.DeltaText);

            var subLines = hasSub ? WrapText(cell.SubText!, subFont, cellTextWidth, maxLines: 2) : [];

            var contentHeight = Math.Max(1, valueLines.Count) * 24f
                + (hasSub ? 4f + Math.Max(1, subLines.Count) * 18f : 0f)
                + (hasBadge || hasDelta ? 24f : 0f);
            var cursorY = y + (rowHeight - contentHeight) / 2f + 18f;

            // Slot 1: DisplayText
            foreach (var line in valueLines)
            {
                canvas.DrawText(line, cellX + CellPadding, cursorY, activeFont, valPaint);
                cursorY += 24f;
            }

            // Slot 2: SubText (always rendered even when IsBestValue is true!)
            if (hasSub)
            {
                cursorY += 2f;
                using var subPaint = new SKPaint { Color = cell.IsCaution ? WarningText : TextSecondary, IsAntialias = true };
                foreach (var line in subLines)
                {
                    canvas.DrawText(line, cellX + CellPadding, cursorY - 4f, subFont, subPaint);
                    cursorY += 18f;
                }
            }

            // Slot 3: Best Value badge OR inline delta pill
            if (hasBadge)
            {
                DrawBestValueBadge(canvas, cell.BestValueBadgeText!, cellX + CellPadding, cursorY - 14f, badgeFont);
            }
            else if (hasDelta)
            {
                DrawDeltaPill(canvas, cell.DeltaText!, cellX + CellPadding, cursorY - 15f, cellTextWidth, badgeFont);
            }
        }

        canvas.DrawLine(x, y + rowHeight, x + width, y + rowHeight, dividerPaint);
    }

    private static void DrawBestValueBadge(SKCanvas canvas, string text, float x, float topY, SKFont font)
    {
        DrawSmallCheckmark(canvas, x, topY);
        using var textPaint = new SKPaint { Color = SuccessGreen, IsAntialias = true };
        canvas.DrawText(text, x + 20f, topY + 14f, font, textPaint);
    }

    private static void DrawDeltaPill(SKCanvas canvas, string text, float x, float topY, float maxWidth, SKFont font)
    {
        var label = Ellipsize(text, font, maxWidth - 16f);
        var textWidth = font.MeasureText(label);
        var rect = new SKRect(x, topY, Math.Min(x + maxWidth, x + textWidth + 14f), topY + 21f);
        using var bgPaint = new SKPaint { Color = DeltaPillBg, IsAntialias = true };
        using var textPaint = new SKPaint { Color = TextSecondary, IsAntialias = true };
        canvas.DrawRoundRect(rect, 6f, 6f, bgPaint);
        canvas.DrawText(label, rect.Left + 7f, rect.Top + 15f, font, textPaint);
    }

    private static void DrawSmallCheckmark(SKCanvas canvas, float x, float topY)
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

        using var path = new SKPath();
        path.MoveTo(x + 2f, topY + 9f);
        path.LineTo(x + 6.5f, topY + 13.5f);
        path.LineTo(x + 14.5f, topY + 4.5f);
        canvas.DrawPath(path, checkPaint);
    }

    private static void DrawWarningTriangle(SKCanvas canvas, float cx, float cy)
    {
        using var strokePaint = new SKPaint
        {
            Color = WarningText,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 2f,
            StrokeJoin = SKStrokeJoin.Round,
            IsAntialias = true
        };
        using var path = new SKPath();
        path.MoveTo(cx, cy - 7f);
        path.LineTo(cx + 7f, cy + 6f);
        path.LineTo(cx - 7f, cy + 6f);
        path.Close();
        canvas.DrawPath(path, strokePaint);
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

    private sealed record RenderEntry(string? SectionTitle, ComparisonRowModel? Row, float Height);
}
