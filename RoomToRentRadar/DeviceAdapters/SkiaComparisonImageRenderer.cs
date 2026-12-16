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
    private const float CardCornerRadius = 18f;
    private const float HeaderHeight = 132f;
    private const float BrandAccentBarHeight = 5f;
    private const float ColumnHeaderHeight = 112f;
    private const float SectionHeaderHeight = 44f;
    private const float AmenityRowHeight = 56f;
    private const float StandardRowMinHeight = 68f;
    private const float MultiSlotRowMinHeight = 84f;
    private const float FooterHeight = 62f;
    private const float LabelColumnWidth = 260f;
    private const float CellPadding = 14f;

    private const float LabelLineHeight = 22f;
    private const float LabelVerticalPadding = 24f;
    private const float CellTopPadding = 16f;
    private const float CellBottomPadding = 12f;
    private const float CellValueLineHeight = 24f;
    private const float CellSubTopGap = 4f;
    private const float CellSubLineHeight = 18f;
    private const float CellBadgeSlotHeight = 24f;

    private const float InsightHorizontalPadding = 24f;
    private const float InsightTopPadding = 22f;
    private const float InsightBottomPadding = 12f;
    private const float InsightHeaderHeight = 40f;
    private const float InsightBoxGap = 10f;
    private const float InsightBoxInnerPadding = 14f;
    private const float InsightRoomHeaderHeight = 42f;
    private const float InsightRoomBottomPadding = 10f;
    private const float InsightBulletIndent = 22f;
    private const float InsightBodyLineHeight = 21f;
    private const float InsightHighlightGap = 4f;
    private const float InsightCautionVerticalPadding = 20f;
    private const float InsightCautionLineHeight = 20f;
    private const float InsightCautionIconIndent = 24f;

    private static readonly SKColor BrandNavy = SKColor.Parse("#163A5F");
    private static readonly SKColor BrandAccent = SKColor.Parse("#4CB5AE");
    private static readonly SKColor BrandSubtitle = SKColor.Parse("#CBD5E1");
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

        using var fonts = new RenderFonts(regular, semibold);
        var measuredInsights = MeasureInsights(table.EffectiveInsights, tableWidth, fonts);
        var renderEntries = BuildRenderEntries(document, table, roomColWidth, fonts);
        var totalMatrixHeight = renderEntries.Sum(entry => entry.Height);

        var canvasHeight = (int)Math.Ceiling(
            OuterMargin + HeaderHeight + measuredInsights.TotalHeight + ColumnHeaderHeight + totalMatrixHeight + FooterHeight + OuterMargin);

        var info = new SKImageInfo(CanvasWidth, canvasHeight, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var bitmap = new SKBitmap(info);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(CanvasBg);

        using var cardPaint = new SKPaint { Color = CardBg, IsAntialias = true, Style = SKPaintStyle.Fill };
        using var borderPaint = new SKPaint { Color = BorderSubtle, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.5f };

        var containerRect = new SKRect(OuterMargin, OuterMargin, CanvasWidth - OuterMargin, canvasHeight - OuterMargin);
        canvas.DrawRoundRect(containerRect, CardCornerRadius, CardCornerRadius, cardPaint);

        canvas.Save();
        using var clipPath = new SKPath();
        clipPath.AddRoundRect(containerRect, CardCornerRadius, CardCornerRadius);
        canvas.ClipPath(clipPath, SKClipOperation.Intersect, true);

        var y = OuterMargin;
        DrawBrandHeader(canvas, document, OuterMargin, y, tableWidth, regular, semibold);
        y += HeaderHeight;

        if (measuredInsights.TotalHeight > 0f)
        {
            DrawInsightsSection(canvas, document, measuredInsights, OuterMargin, y, tableWidth, semibold, fonts);
            y += measuredInsights.TotalHeight;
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
                DrawRow(canvas, entry.Row, stripeIndex, OuterMargin, y, tableWidth, roomColWidth, fonts);
                stripeIndex++;
            }

            y += entry.Height;
        }

        DrawFooter(canvas, document.FooterText, OuterMargin, y, tableWidth, FooterHeight, regular);
        canvas.Restore();

        canvas.DrawRoundRect(containerRect, CardCornerRadius, CardCornerRadius, borderPaint);

        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        return encoded.ToArray();
    }

    private static MeasuredInsights MeasureInsights(
        ComparisonInsightsSummaryModel insights,
        float tableWidth,
        RenderFonts fonts)
    {
        if (!insights.HasAnyContent)
        {
            return MeasuredInsights.Empty;
        }

        var boxInnerWidth = tableWidth - InsightHorizontalPadding * 2f - InsightBoxInnerPadding * 2f;
        var rooms = new List<MeasuredInsightRoom>(insights.RoomInsights.Count);
        var totalHeight = InsightTopPadding + InsightHeaderHeight;

        foreach (var room in insights.RoomInsights)
        {
            var highlightLines = new List<IReadOnlyList<string>>(room.Highlights.Count);
            var boxHeight = InsightRoomHeaderHeight;
            foreach (var highlight in room.Highlights)
            {
                var lines = WrapText(highlight, fonts.InsightBody, boxInnerWidth - InsightBulletIndent, maxLines: 2);
                highlightLines.Add(lines);
                boxHeight += Math.Max(1, lines.Count) * InsightBodyLineHeight + InsightHighlightGap;
            }

            boxHeight += InsightRoomBottomPadding;
            rooms.Add(new MeasuredInsightRoom(room.RoomTitle, highlightLines, boxHeight));
            totalHeight += boxHeight + InsightBoxGap;
        }

        IReadOnlyList<string> cautionLines = [];
        var cautionBoxHeight = 0f;
        if (insights.HasCaution && !string.IsNullOrWhiteSpace(insights.CautionText))
        {
            cautionLines = WrapText(insights.CautionText, fonts.Caution, boxInnerWidth - InsightCautionIconIndent, maxLines: 3);
            cautionBoxHeight = InsightCautionVerticalPadding + Math.Max(1, cautionLines.Count) * InsightCautionLineHeight;
            totalHeight += cautionBoxHeight + InsightBoxGap;
        }

        totalHeight += InsightBottomPadding;
        return new MeasuredInsights(rooms, cautionLines, cautionBoxHeight, totalHeight);
    }

    private static void DrawInsightsSection(
        SKCanvas canvas,
        ComparisonExportDocument doc,
        MeasuredInsights measured,
        float x,
        float y,
        float width,
        SKTypeface semibold,
        RenderFonts fonts)
    {
        using var bgPaint = new SKPaint { Color = CardBg, IsAntialias = true };
        canvas.DrawRect(new SKRect(x, y, x + width, y + measured.TotalHeight), bgPaint);

        using var dividerPaint = new SKPaint { Color = BorderSubtle, StrokeWidth = 1.5f };
        canvas.DrawLine(x, y + measured.TotalHeight, x + width, y + measured.TotalHeight, dividerPaint);

        using var titleFont = new SKFont(semibold, 20f);
        using var titlePaint = new SKPaint { Color = BrandNavy, IsAntialias = true };
        using var accentDotPaint = new SKPaint { Color = BrandAccent, IsAntialias = true };

        var cursorY = y + InsightTopPadding;
        canvas.DrawCircle(x + 30f, cursorY + 11f, 6f, accentDotPaint);
        var sectionTitle = string.IsNullOrWhiteSpace(doc.InsightsTitle) ? "Key differences" : doc.InsightsTitle;
        canvas.DrawText(sectionTitle, x + 44f, cursorY + 18f, titleFont, titlePaint);
        cursorY += InsightHeaderHeight;

        var boxX = x + InsightHorizontalPadding;
        var boxWidth = width - InsightHorizontalPadding * 2f;
        var boxInnerWidth = boxWidth - InsightBoxInnerPadding * 2f;

        using var roomBoxPaint = new SKPaint { Color = RowAltBg, IsAntialias = true };
        using var roomBoxStroke = new SKPaint { Color = BorderSubtle, Style = SKPaintStyle.Stroke, StrokeWidth = 1f, IsAntialias = true };
        using var roomTitlePaint = new SKPaint { Color = BrandNavy, IsAntialias = true };
        using var bodyPaint = new SKPaint { Color = TextPrimary, IsAntialias = true };

        foreach (var room in measured.Rooms)
        {
            var rect = new SKRect(boxX, cursorY, boxX + boxWidth, cursorY + room.BoxHeight);
            canvas.DrawRoundRect(rect, 12f, 12f, roomBoxPaint);
            canvas.DrawRoundRect(rect, 12f, 12f, roomBoxStroke);

            var innerY = cursorY + 30f;
            canvas.DrawText(Ellipsize(room.Title, fonts.InsightRoom, boxInnerWidth), boxX + InsightBoxInnerPadding, innerY, fonts.InsightRoom, roomTitlePaint);
            innerY += 24f;

            foreach (var lines in room.HighlightLines)
            {
                DrawSmallCheckmark(canvas, boxX + 16f, innerY - 11f);
                foreach (var line in lines)
                {
                    canvas.DrawText(line, boxX + InsightBoxInnerPadding + InsightBulletIndent, innerY, fonts.InsightBody, bodyPaint);
                    innerY += InsightBodyLineHeight;
                }

                innerY += InsightHighlightGap;
            }

            cursorY += room.BoxHeight + InsightBoxGap;
        }

        if (measured.CautionBoxHeight > 0f)
        {
            var warnRect = new SKRect(boxX, cursorY, boxX + boxWidth, cursorY + measured.CautionBoxHeight);
            using var warnBgPaint = new SKPaint { Color = WarningBg, IsAntialias = true };
            using var warnTextPaint = new SKPaint { Color = WarningText, IsAntialias = true };
            canvas.DrawRoundRect(warnRect, 10f, 10f, warnBgPaint);
            DrawWarningTriangle(canvas, boxX + 20f, cursorY + 20f);

            var textY = cursorY + 25f;
            foreach (var line in measured.CautionLines)
            {
                canvas.DrawText(line, boxX + InsightBoxInnerPadding + InsightCautionIconIndent, textY, fonts.Caution, warnTextPaint);
                textY += InsightCautionLineHeight;
            }
        }
    }

    private static List<RenderEntry> BuildRenderEntries(
        ComparisonExportDocument doc,
        ComparisonTableModel table,
        float roomColWidth,
        RenderFonts fonts)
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

            var measuredRow = MeasureRow(row, roomColWidth, fonts);
            entries.Add(new RenderEntry(null, measuredRow, measuredRow.Height));
        }

        return entries;
    }

    private static MeasuredRow MeasureRow(ComparisonRowModel row, float roomColWidth, RenderFonts fonts)
    {
        var labelLines = WrapText(row.Label, fonts.Label, LabelColumnWidth - CellPadding * 2f, maxLines: 2);
        if (row.Kind == ComparisonRowKind.Amenity)
        {
            var amenityCells = row.Cells
                .Select(c => new MeasuredCell(c, [], [], HasBadge: false, HasDelta: false, ContentHeight: 0f))
                .ToList();
            return new MeasuredRow(row, labelLines, amenityCells, AmenityRowHeight);
        }

        var maxHeight = Math.Max(StandardRowMinHeight, LabelVerticalPadding + Math.Max(1, labelLines.Count) * LabelLineHeight);
        var activeValueFont = row.Kind == ComparisonRowKind.AmenityEmpty ? fonts.ValueRegular : fonts.Value;
        var cellTextWidth = roomColWidth - CellPadding * 2f;
        var measuredCells = new List<MeasuredCell>(row.Cells.Count);

        foreach (var cell in row.Cells)
        {
            var valueLines = WrapText(cell.DisplayText, activeValueFont, cellTextWidth, maxLines: 2);
            var hasSub = !string.IsNullOrWhiteSpace(cell.SubText);
            var subLines = hasSub ? WrapText(cell.SubText!, fonts.Sub, cellTextWidth, maxLines: 2) : (IReadOnlyList<string>)[];
            var hasBadge = cell.IsBestValue && !string.IsNullOrWhiteSpace(cell.BestValueBadgeText);
            var hasDelta = !hasBadge && !string.IsNullOrWhiteSpace(cell.DeltaText);

            var contentHeight = Math.Max(1, valueLines.Count) * CellValueLineHeight
                + (hasSub ? CellSubTopGap + Math.Max(1, subLines.Count) * CellSubLineHeight : 0f)
                + (hasBadge || hasDelta ? CellBadgeSlotHeight : 0f);

            var rowHeight = CellTopPadding + contentHeight + CellBottomPadding;
            if (hasSub || hasBadge || hasDelta)
            {
                rowHeight = Math.Max(MultiSlotRowMinHeight, rowHeight);
            }

            if (rowHeight > maxHeight)
            {
                maxHeight = rowHeight;
            }

            measuredCells.Add(new MeasuredCell(cell, valueLines, subLines, hasBadge, hasDelta, contentHeight));
        }

        return new MeasuredRow(row, labelLines, measuredCells, maxHeight);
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
        canvas.DrawRect(new SKRect(x, y + HeaderHeight - BrandAccentBarHeight, x + width, y + HeaderHeight), accentPaint);

        using var appFont = new SKFont(semibold, 20f);
        using var appPaint = new SKPaint { Color = BrandAccent, IsAntialias = true };
        canvas.DrawText(doc.AppName, x + 24f, y + 38f, appFont, appPaint);

        using var titleFont = new SKFont(semibold, 30f);
        using var titlePaint = new SKPaint { Color = SKColors.White, IsAntialias = true };
        canvas.DrawText(doc.Title, x + 24f, y + 78f, titleFont, titlePaint);

        using var subFont = new SKFont(regular, 19f);
        using var subPaint = new SKPaint { Color = BrandSubtitle, IsAntialias = true };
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
        MeasuredRow measured,
        int stripeIndex,
        float x,
        float y,
        float width,
        float roomColWidth,
        RenderFonts fonts)
    {
        var rowHeight = measured.Height;
        using var rowBgPaint = new SKPaint { Color = stripeIndex % 2 == 0 ? CardBg : RowAltBg, IsAntialias = true };
        canvas.DrawRect(new SKRect(x, y, x + width, y + rowHeight), rowBgPaint);

        using var dividerPaint = new SKPaint { Color = BorderSubtle, StrokeWidth = 1f };
        using var labelPaint = new SKPaint { Color = TextSecondary, IsAntialias = true };

        var labelBaseY = y + (rowHeight - (measured.LabelLines.Count - 1) * LabelLineHeight) / 2f + 6f;
        foreach (var line in measured.LabelLines)
        {
            canvas.DrawText(line, x + CellPadding, labelBaseY, fonts.Label, labelPaint);
            labelBaseY += LabelLineHeight;
        }

        for (var i = 0; i < measured.Cells.Count; i++)
        {
            var cellX = x + LabelColumnWidth + i * roomColWidth;
            DrawDataCell(canvas, measured.Row.Kind, measured.Cells[i], cellX, y, roomColWidth, rowHeight, dividerPaint, fonts);
        }

        canvas.DrawLine(x, y + rowHeight, x + width, y + rowHeight, dividerPaint);
    }

    private static void DrawDataCell(
        SKCanvas canvas,
        ComparisonRowKind rowKind,
        MeasuredCell measuredCell,
        float cellX,
        float y,
        float roomColWidth,
        float rowHeight,
        SKPaint dividerPaint,
        RenderFonts fonts)
    {
        var cell = measuredCell.Model;
        if (cell.IsBestValue)
        {
            using var bestBgPaint = new SKPaint { Color = BestValueBg, IsAntialias = true };
            canvas.DrawRect(new SKRect(cellX, y, cellX + roomColWidth, y + rowHeight), bestBgPaint);
        }

        canvas.DrawLine(cellX, y, cellX, y + rowHeight, dividerPaint);

        if (rowKind == ComparisonRowKind.Amenity && cell.HasAmenity.HasValue)
        {
            DrawAmenityMark(canvas, cell.HasAmenity.Value, cellX + roomColWidth / 2f, y + rowHeight / 2f);
            return;
        }

        var valueColor = cell.IsBestValue
            ? SuccessGreen
            : cell.IsCaution
                ? WarningText
                : cell.IsUnavailable
                    ? TextSecondary
                    : TextPrimary;

        using var valPaint = new SKPaint { Color = valueColor, IsAntialias = true };
        var activeFont = rowKind == ComparisonRowKind.AmenityEmpty ? fonts.ValueRegular : fonts.Value;
        var cellTextWidth = roomColWidth - CellPadding * 2f;
        var cursorY = y + (rowHeight - measuredCell.ContentHeight) / 2f + 18f;

        foreach (var line in measuredCell.ValueLines)
        {
            canvas.DrawText(line, cellX + CellPadding, cursorY, activeFont, valPaint);
            cursorY += CellValueLineHeight;
        }

        // SubText always renders independently even on Best Value cells (preserves "Verified" on SafetyScore).
        if (measuredCell.SubLines.Count > 0)
        {
            cursorY += CellSubTopGap;
            using var subPaint = new SKPaint { Color = cell.IsCaution ? WarningText : TextSecondary, IsAntialias = true };
            foreach (var line in measuredCell.SubLines)
            {
                canvas.DrawText(line, cellX + CellPadding, cursorY - 4f, fonts.Sub, subPaint);
                cursorY += CellSubLineHeight;
            }
        }

        if (measuredCell.HasBadge)
        {
            DrawBestValueBadge(canvas, cell.BestValueBadgeText!, cellX + CellPadding, cursorY - 14f, fonts.Badge);
        }
        else if (measuredCell.HasDelta)
        {
            DrawDeltaPill(canvas, cell.DeltaText!, cellX + CellPadding, cursorY - 15f, cellTextWidth, fonts.Badge);
        }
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

    private sealed class RenderFonts(SKTypeface regular, SKTypeface semibold) : IDisposable
    {
        public SKFont Label { get; } = new(semibold, 17f);
        public SKFont Value { get; } = new(semibold, 19f);
        public SKFont ValueRegular { get; } = new(regular, 18f);
        public SKFont Sub { get; } = new(regular, 14f);
        public SKFont Badge { get; } = new(semibold, 14f);
        public SKFont InsightRoom { get; } = new(semibold, 18f);
        public SKFont InsightBody { get; } = new(regular, 16f);
        public SKFont Caution { get; } = new(semibold, 15f);

        public void Dispose()
        {
            Label.Dispose();
            Value.Dispose();
            ValueRegular.Dispose();
            Sub.Dispose();
            Badge.Dispose();
            InsightRoom.Dispose();
            InsightBody.Dispose();
            Caution.Dispose();
        }
    }

    private sealed record MeasuredInsightRoom(string Title, IReadOnlyList<IReadOnlyList<string>> HighlightLines, float BoxHeight);

    private sealed record MeasuredInsights(
        IReadOnlyList<MeasuredInsightRoom> Rooms,
        IReadOnlyList<string> CautionLines,
        float CautionBoxHeight,
        float TotalHeight)
    {
        public static readonly MeasuredInsights Empty = new([], [], 0f, 0f);
    }

    private sealed record MeasuredCell(
        ComparisonCellModel Model,
        IReadOnlyList<string> ValueLines,
        IReadOnlyList<string> SubLines,
        bool HasBadge,
        bool HasDelta,
        float ContentHeight);

    private sealed record MeasuredRow(
        ComparisonRowModel Row,
        IReadOnlyList<string> LabelLines,
        IReadOnlyList<MeasuredCell> Cells,
        float Height);

    private sealed record RenderEntry(string? SectionTitle, MeasuredRow? Row, float Height);
}
