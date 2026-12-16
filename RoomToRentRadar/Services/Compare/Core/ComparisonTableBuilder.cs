using System.Globalization;
using RoomToRentRadar.Converters;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Resources.Strings;

namespace RoomToRentRadar.Services.Compare.Core;

/// <summary>
/// Builds localized <see cref="ComparisonTableModel"/> and <see cref="ComparisonExportDocument"/>
/// enforcing BR-CPR-02 (Best Value highlighting &amp; amenity rows), BR-CPR-03 (export metadata),
/// and BR-CPR-04 (value-based metrics, utility breakdown, inline deltas, and real-value insights).
/// </summary>
public static class ComparisonTableBuilder
{
    public const string AppDisplayName = "RoomToRentRadar";

    public static ComparisonTableModel Build(
        ComparisonDto comparison,
        string campusDisplayName,
        CultureInfo? culture = null)
    {
        ArgumentNullException.ThrowIfNull(comparison);

        var effectiveCulture = culture ?? AppResources.Culture ?? CultureInfo.CurrentCulture;
        var campusLabel = string.IsNullOrWhiteSpace(campusDisplayName) ? comparison.CampusId : campusDisplayName.Trim();
        var rooms = comparison.Rooms;
        var bestValueText = AppResources.GetString("Compare_BestValue", effectiveCulture);
        var columns = BuildColumns(rooms, effectiveCulture);

        // Best Value rules (US10 / BR-CPR-02 / BR-CPR-04):
        // Only Available rooms are eligible; >= 2 eligible candidates required; all-way tie highlights none.
        var (eligibleIndices, eligibleCompleteIndices) = ResolveEligibleIndices(rooms);

        var rows = new List<ComparisonRowModel>(24);
        AppendCostAndValueRows(rows, rooms, eligibleIndices, eligibleCompleteIndices, bestValueText, effectiveCulture);

        var hasCostBreakdown = rooms.Any(r => r.ValueMetrics is not null);
        if (hasCostBreakdown)
        {
            AppendUtilityBreakdownRows(rows, rooms, effectiveCulture);
        }

        AppendSpaceAndLocationRows(rows, rooms, eligibleIndices, bestValueText, effectiveCulture);
        rows.Add(BuildSafetyScoreRow(rooms, eligibleIndices, effectiveCulture, bestValueText));
        AppendAmenityRows(rows, rooms, effectiveCulture);

        var insights = ComparisonInsightBuilder.Build(rooms, campusLabel, effectiveCulture);
        var hasIncompleteUtilities = rooms.Any(ComparisonMetricHelper.IsUtilityIncomplete);
        var hasAnyOtherFeesNote = rooms.Any(r => r.ValueMetrics?.MonthlyCostBreakdown.HasOtherFeesNote == true);

        return new ComparisonTableModel(
            comparison.CampusId,
            campusLabel,
            columns,
            rows,
            insights,
            hasCostBreakdown,
            hasIncompleteUtilities,
            hasAnyOtherFeesNote);
    }

    /// <summary>
    /// Filters rows for on-screen display according to the Differences-only toggle and Cost Breakdown expansion state.
    /// </summary>
    public static IReadOnlyList<ComparisonRowModel> FilterRows(
        ComparisonTableModel table,
        bool showDifferencesOnly,
        bool isBreakdownExpanded)
    {
        ArgumentNullException.ThrowIfNull(table);

        return table.Rows
            .Where(row => (!row.IsBreakdownRow || isBreakdownExpanded)
                && (!showDifferencesOnly || row.HasDifference))
            .ToList();
    }

    public static ComparisonExportDocument BuildExportDocument(
        ComparisonTableModel table,
        DateTime generatedLocalDate,
        CultureInfo? culture = null)
    {
        ArgumentNullException.ThrowIfNull(table);

        var effectiveCulture = culture ?? AppResources.Culture ?? CultureInfo.CurrentCulture;
        var datePattern = CultureFormatting.IsVietnamese(effectiveCulture) ? "dd'/'MM'/'yyyy" : "d MMM yyyy";
        var formattedDate = generatedLocalDate.ToString(datePattern, effectiveCulture);

        var title = AppResources.GetString("Compare_Title", effectiveCulture);
        var subtitle = string.Format(
            effectiveCulture,
            AppResources.GetString("Compare_ExportSubtitle", effectiveCulture),
            table.CampusDisplayName,
            formattedDate);
        var footer = string.Format(
            effectiveCulture,
            AppResources.GetString("Compare_ExportFooter", effectiveCulture),
            formattedDate);

        return new ComparisonExportDocument(
            AppName: AppDisplayName,
            Title: title,
            SubtitleCampusAndDate: subtitle,
            FooterText: footer,
            BestValueBadgeText: AppResources.GetString("Compare_BestValue", effectiveCulture),
            UnavailableBadgeText: AppResources.GetString("Compare_Status_Unavailable", effectiveCulture),
            Table: table,
            InsightsTitle: AppResources.GetString("Compare_Insights_Title", effectiveCulture),
            SectionTitles: BuildSectionTitles(effectiveCulture));
    }

    public static IReadOnlyDictionary<ComparisonSectionKind, string> BuildSectionTitles(CultureInfo? culture = null)
    {
        var effectiveCulture = culture ?? AppResources.Culture ?? CultureInfo.CurrentCulture;
        return new Dictionary<ComparisonSectionKind, string>
        {
            [ComparisonSectionKind.CostAndValue] = AppResources.GetString("Compare_Section_CostAndValue", effectiveCulture),
            [ComparisonSectionKind.CostBreakdown] = AppResources.GetString("Compare_Section_CostBreakdown", effectiveCulture),
            [ComparisonSectionKind.SpaceAndLocation] = AppResources.GetString("Compare_Section_SpaceAndLocation", effectiveCulture),
            [ComparisonSectionKind.Safety] = AppResources.GetString("Compare_Section_Safety", effectiveCulture),
            [ComparisonSectionKind.Amenities] = AppResources.GetString("Compare_Section_Amenities", effectiveCulture)
        };
    }

    private static List<ComparisonColumnModel> BuildColumns(IReadOnlyList<CompareRoomDto> rooms, CultureInfo culture)
    {
        var unavailableText = AppResources.GetString("Compare_Status_Unavailable", culture);
        var removeTemplate = AppResources.GetString("Compare_RemoveRoomDescription", culture);

        return rooms.Select(room =>
        {
            var isUnavailable = room.Status != ListingStatus.Available;
            return new ComparisonColumnModel(
                RoomId: room.Id,
                Title: room.Title,
                CoverThumbUrl: room.CoverThumbUrl,
                Status: room.Status,
                IsUnavailable: isUnavailable,
                StatusBadgeText: isUnavailable ? unavailableText : null,
                RemoveDescription: string.Format(culture, removeTemplate, room.Title));
        }).ToList();
    }

    private static (List<int> Eligible, List<int> EligibleCompleteUtilities) ResolveEligibleIndices(
        IReadOnlyList<CompareRoomDto> rooms)
    {
        var eligible = new List<int>(rooms.Count);
        var eligibleComplete = new List<int>(rooms.Count);
        for (var i = 0; i < rooms.Count; i++)
        {
            if (rooms[i].Status != ListingStatus.Available)
            {
                continue;
            }

            eligible.Add(i);
            if (!ComparisonMetricHelper.IsUtilityIncomplete(rooms[i]))
            {
                eligibleComplete.Add(i);
            }
        }

        return (eligible, eligibleComplete);
    }

    private static void AppendCostAndValueRows(
        List<ComparisonRowModel> rows,
        IReadOnlyList<CompareRoomDto> rooms,
        IReadOnlyList<int> eligibleIndices,
        IReadOnlyList<int> eligibleCompleteIndices,
        string bestValueText,
        CultureInfo culture)
    {
        var moveInFormulaSub = AppResources.GetString("Compare_Sub_MoveInFormula", culture);
        var estimateSub = AppResources.GetString("Compare_Sub_Estimate", culture);
        var incompleteSub = AppResources.GetString("Compare_Sub_IncompleteUtilities", culture);

        rows.Add(BuildNumericRow(
            ComparisonRowKind.Rent,
            ComparisonSectionKind.CostAndValue,
            AppResources.GetString("Compare_Row_Rent", culture),
            rooms,
            eligibleIndices,
            r => r.MonthlyRentVnd,
            lowerIsBetter: true,
            r => CultureFormatting.FormatMonthlyPrice(r.MonthlyRentVnd, culture),
            _ => null,
            _ => false,
            (value, best) => FormatMoneyDelta(value - best, culture),
            bestValueText));

        rows.Add(BuildNumericRow(
            ComparisonRowKind.Deposit,
            ComparisonSectionKind.CostAndValue,
            AppResources.GetString("Compare_Row_Deposit", culture),
            rooms,
            eligibleIndices,
            r => r.DepositVnd,
            lowerIsBetter: true,
            r => CultureFormatting.FormatDepositMoney(r.DepositVnd, culture),
            _ => null,
            _ => false,
            (value, best) => FormatMoneyDelta(value - best, culture),
            bestValueText));

        rows.Add(BuildNullableNumericRow(
            ComparisonRowKind.EstimatedMoveInCost,
            ComparisonSectionKind.CostAndValue,
            AppResources.GetString("Compare_Row_MoveInCost", culture),
            rooms,
            eligibleIndices,
            ComparisonMetricHelper.GetMoveInCost,
            lowerIsBetter: true,
            (_, value) => value.HasValue
                ? CultureFormatting.FormatDepositMoney(value.Value, culture)
                : CultureFormatting.FallbackValue,
            _ => moveInFormulaSub,
            _ => false,
            (value, best) => FormatMoneyDelta(value - best, culture),
            bestValueText));

        rows.Add(BuildNullableNumericRow(
            ComparisonRowKind.RentPerM2,
            ComparisonSectionKind.CostAndValue,
            AppResources.GetString("Compare_Row_RentPerM2", culture),
            rooms,
            eligibleIndices,
            ComparisonMetricHelper.GetRentPerM2,
            lowerIsBetter: true,
            (_, value) => FormatPerM2(value, culture),
            _ => null,
            _ => false,
            (value, best) => FormatPerM2Delta(value - best, culture),
            bestValueText));

        rows.Add(BuildNumericRow(
            ComparisonRowKind.EstimatedMonthlyCost,
            ComparisonSectionKind.CostAndValue,
            AppResources.GetString("Compare_Row_EstimatedCost", culture),
            rooms,
            eligibleIndices,
            r => r.EstimatedMonthlyTotalVnd,
            lowerIsBetter: true,
            r => CultureFormatting.FormatMonthlyPrice(r.EstimatedMonthlyTotalVnd, culture),
            r => ComparisonMetricHelper.IsUtilityIncomplete(r)
                ? incompleteSub
                : r.ValueMetrics is not null ? estimateSub : null,
            ComparisonMetricHelper.IsUtilityIncomplete,
            (value, best) => FormatMoneyDelta(value - best, culture),
            bestValueText));

        // BR-CPR-04: only Available rooms with isUtilityPricingComplete == true may win Best Value here.
        rows.Add(BuildNullableNumericRow(
            ComparisonRowKind.EstimatedMonthlyCostPerM2,
            ComparisonSectionKind.CostAndValue,
            AppResources.GetString("Compare_Row_EstimatedCostPerM2", culture),
            rooms,
            eligibleCompleteIndices,
            ComparisonMetricHelper.GetEstimatedMonthlyCostPerM2,
            lowerIsBetter: true,
            (_, value) => FormatPerM2(value, culture),
            r => ComparisonMetricHelper.IsUtilityIncomplete(r) ? incompleteSub : estimateSub,
            ComparisonMetricHelper.IsUtilityIncomplete,
            (value, best) => FormatPerM2Delta(value - best, culture),
            bestValueText));
    }

    private static void AppendSpaceAndLocationRows(
        List<ComparisonRowModel> rows,
        IReadOnlyList<CompareRoomDto> rooms,
        IReadOnlyList<int> eligibleIndices,
        string bestValueText,
        CultureInfo culture)
    {
        rows.Add(BuildNumericRow(
            ComparisonRowKind.Area,
            ComparisonSectionKind.SpaceAndLocation,
            AppResources.GetString("Compare_Row_Area", culture),
            rooms,
            eligibleIndices,
            r => Math.Round(r.AreaM2, 2, MidpointRounding.AwayFromZero),
            lowerIsBetter: false,
            r => CultureFormatting.FormatArea(r.AreaM2, culture),
            _ => null,
            _ => false,
            (value, best) => FormatAreaDelta(best - value, culture),
            bestValueText));

        rows.Add(BuildNumericRow(
            ComparisonRowKind.Distance,
            ComparisonSectionKind.SpaceAndLocation,
            AppResources.GetString("Compare_Row_Distance", culture),
            rooms,
            eligibleIndices,
            r => Math.Round(r.DistanceKm, 1, MidpointRounding.AwayFromZero),
            lowerIsBetter: true,
            r => FormatDistanceKm(r.DistanceKm, culture),
            _ => null,
            _ => false,
            (value, best) => FormatDistanceDelta(value - best, culture),
            bestValueText));

        rows.Add(BuildRoomTypeRow(rooms, culture));
    }

    private static ComparisonRowModel BuildNumericRow<TValue>(
        ComparisonRowKind kind,
        ComparisonSectionKind section,
        string rowLabel,
        IReadOnlyList<CompareRoomDto> rooms,
        IReadOnlyList<int> eligibleIndices,
        Func<CompareRoomDto, TValue> selector,
        bool lowerIsBetter,
        Func<CompareRoomDto, string> formatValue,
        Func<CompareRoomDto, string?> formatSubText,
        Func<CompareRoomDto, bool> isCautionSelector,
        Func<TValue, TValue, string?> formatDelta,
        string bestValueText)
        where TValue : IComparable<TValue>
    {
        var values = rooms.Select(selector).ToArray();
        var (winners, bestValue) = FindBestIndicesAndValue(values, eligibleIndices, lowerIsBetter);
        var hasDifference = values.Distinct().Count() > 1;
        var eligibleSet = new HashSet<int>(eligibleIndices);

        var cells = BuildScoredCells(
            rooms,
            rowLabel,
            winners,
            bestValueText,
            i => formatValue(rooms[i]),
            i => formatSubText(rooms[i]),
            i => isCautionSelector(rooms[i]),
            i => bestValue is not null && eligibleSet.Contains(i) ? formatDelta(values[i], bestValue) : null);

        return new ComparisonRowModel(kind, rowLabel, cells, section, hasDifference, IsBreakdownRow: false);
    }

    private static ComparisonRowModel BuildNullableNumericRow(
        ComparisonRowKind kind,
        ComparisonSectionKind section,
        string rowLabel,
        IReadOnlyList<CompareRoomDto> rooms,
        IReadOnlyList<int> eligibleIndices,
        Func<CompareRoomDto, long?> selector,
        bool lowerIsBetter,
        Func<CompareRoomDto, long?, string> formatValue,
        Func<CompareRoomDto, string?> formatSubText,
        Func<CompareRoomDto, bool> isCautionSelector,
        Func<long, long, string?> formatDelta,
        string bestValueText)
    {
        var values = rooms.Select(selector).ToArray();
        var validEligibleIndices = eligibleIndices.Where(i => values[i].HasValue).ToList();
        var nonNullValues = values.Select(v => v ?? 0L).ToArray();
        var (winners, bestValue) = FindBestIndicesAndValue(nonNullValues, validEligibleIndices, lowerIsBetter);
        var hasDifference = values.Distinct().Count() > 1;
        var validEligibleSet = new HashSet<int>(validEligibleIndices);

        var cells = BuildScoredCells(
            rooms,
            rowLabel,
            winners,
            bestValueText,
            i => formatValue(rooms[i], values[i]),
            i => formatSubText(rooms[i]),
            i => isCautionSelector(rooms[i]),
            i => values[i].HasValue && validEligibleSet.Contains(i) ? formatDelta(values[i]!.Value, bestValue) : null);

        return new ComparisonRowModel(kind, rowLabel, cells, section, hasDifference, IsBreakdownRow: false);
    }

    private static List<ComparisonCellModel> BuildScoredCells(
        IReadOnlyList<CompareRoomDto> rooms,
        string rowLabel,
        HashSet<int> winners,
        string bestValueText,
        Func<int, string> getDisplayText,
        Func<int, string?> getSubText,
        Func<int, bool> getIsCaution,
        Func<int, string?> getDeltaText)
    {
        var cells = new List<ComparisonCellModel>(rooms.Count);
        for (var i = 0; i < rooms.Count; i++)
        {
            var room = rooms[i];
            var displayText = getDisplayText(i);
            var subText = getSubText(i);
            var isBest = winners.Contains(i);
            var isCaution = getIsCaution(i);
            var deltaText = !isBest && winners.Count > 0 && !isCaution ? getDeltaText(i) : null;

            cells.Add(new ComparisonCellModel(
                RoomId: room.Id,
                DisplayText: displayText,
                SubText: subText,
                IsBestValue: isBest,
                BestValueBadgeText: isBest ? bestValueText : null,
                HasAmenity: null,
                IsUnavailable: room.Status != ListingStatus.Available,
                AccessibilityText: BuildAccessibilityText(room.Title, rowLabel, displayText, subText, isBest ? bestValueText : null, deltaText),
                DeltaText: deltaText,
                IsCaution: isCaution));
        }

        return cells;
    }

    private static void AppendUtilityBreakdownRows(
        List<ComparisonRowModel> rows,
        IReadOnlyList<CompareRoomDto> rooms,
        CultureInfo culture)
    {
        var notListed = AppResources.GetString("Compare_Value_NotListed", culture);
        var freeText = AppResources.GetString("Compare_Value_Free", culture);
        var includedText = AppResources.GetString("Compare_Value_Included", culture);
        var noneText = AppResources.GetString("Compare_Value_None", culture);

        rows.Add(BuildBreakdownRow(
            ComparisonRowKind.UtilityElectricity,
            AppResources.GetString("Compare_Row_Electricity", culture),
            rooms,
            room => FormatElectricityCell(room.ValueMetrics?.MonthlyCostBreakdown, notListed, culture)));

        rows.Add(BuildBreakdownRow(
            ComparisonRowKind.UtilityWater,
            AppResources.GetString("Compare_Row_Water", culture),
            rooms,
            room => FormatWaterCell(room.ValueMetrics?.MonthlyCostBreakdown, includedText, notListed, culture)));

        rows.Add(BuildBreakdownRow(
            ComparisonRowKind.UtilityInternet,
            AppResources.GetString("Compare_Row_Internet", culture),
            rooms,
            room => FormatFlatFeeCell(room.ValueMetrics?.MonthlyCostBreakdown.InternetFeeVnd, freeText, notListed, culture)));

        rows.Add(BuildBreakdownRow(
            ComparisonRowKind.UtilityParking,
            AppResources.GetString("Compare_Row_Parking", culture),
            rooms,
            room => FormatFlatFeeCell(room.ValueMetrics?.MonthlyCostBreakdown.ParkingFeeVnd, freeText, notListed, culture)));

        if (rooms.Any(r => r.ValueMetrics?.MonthlyCostBreakdown.HasOtherFeesNote == true))
        {
            rows.Add(BuildBreakdownRow(
                ComparisonRowKind.UtilityOtherFees,
                AppResources.GetString("Compare_Row_OtherFees", culture),
                rooms,
                room => FormatOtherFeesCell(room.ValueMetrics?.MonthlyCostBreakdown.OtherFeesNote, noneText)));
        }
    }

    private static (string Display, string? SubText, bool IsCaution) FormatElectricityCell(
        MonthlyCostBreakdownDto? breakdown,
        string notListed,
        CultureInfo culture)
    {
        if (breakdown?.ElectricityPriceVndPerKwh is null)
        {
            return (notListed, null, true);
        }

        var rate = string.Format(
            culture,
            AppResources.GetString("Compare_Value_PerKwh", culture),
            CultureFormatting.FormatCurrency(breakdown.ElectricityPriceVndPerKwh.Value, culture));
        var estimate = breakdown.EstimatedElectricityVnd.HasValue
            ? string.Format(
                culture,
                AppResources.GetString("Compare_Sub_AssumedKwh", culture),
                ComparisonMetricHelper.FormatRoundedShortMoney(breakdown.EstimatedElectricityVnd.Value, culture),
                breakdown.AssumedElectricityKwh)
            : null;
        return (rate, estimate, false);
    }

    private static (string Display, string? SubText, bool IsCaution) FormatWaterCell(
        MonthlyCostBreakdownDto? breakdown,
        string includedText,
        string notListed,
        CultureInfo culture)
    {
        if (breakdown is null)
        {
            return (notListed, null, true);
        }

        if (breakdown.WaterPriceUnit == WaterPriceUnit.Included)
        {
            return (includedText, null, false);
        }

        if (!breakdown.WaterPriceVnd.HasValue)
        {
            return (notListed, null, true);
        }

        if (breakdown.WaterPriceUnit == WaterPriceUnit.PerPerson)
        {
            var perPerson = string.Format(
                culture,
                AppResources.GetString("Compare_Value_PerPerson", culture),
                ComparisonMetricHelper.FormatRoundedShortMoney(breakdown.WaterPriceVnd.Value, culture));
            return (perPerson, null, false);
        }

        var unitRate = string.Format(
            culture,
            AppResources.GetString("Compare_Value_PerCubicMeter", culture),
            ComparisonMetricHelper.FormatRoundedShortMoney(breakdown.WaterPriceVnd.Value, culture));
        var estimate = breakdown.EstimatedWaterVnd.HasValue
            ? string.Format(
                culture,
                AppResources.GetString("Compare_Sub_AssumedM3", culture),
                ComparisonMetricHelper.FormatRoundedShortMoney(breakdown.EstimatedWaterVnd.Value, culture),
                breakdown.AssumedWaterCubicMeters)
            : null;
        return (unitRate, estimate, false);
    }

    private static (string Display, string? SubText, bool IsCaution) FormatFlatFeeCell(
        long? feeVnd,
        string freeText,
        string notListed,
        CultureInfo culture)
    {
        if (!feeVnd.HasValue)
        {
            return (notListed, null, true);
        }

        return feeVnd.Value == 0
            ? (freeText, null, false)
            : (CultureFormatting.FormatMonthlyPrice(feeVnd.Value, culture), null, false);
    }

    private static (string Display, string? SubText, bool IsCaution) FormatOtherFeesCell(string? note, string noneText) =>
        string.IsNullOrWhiteSpace(note)
            ? (noneText, null, false)
            : (note.Trim(), null, true);

    private static ComparisonRowModel BuildBreakdownRow(
        ComparisonRowKind kind,
        string rowLabel,
        IReadOnlyList<CompareRoomDto> rooms,
        Func<CompareRoomDto, (string Display, string? SubText, bool IsCaution)> formatter)
    {
        var formatted = rooms.Select(formatter).ToArray();
        var hasDifference = formatted
            .Select(f => $"{f.Display}|{f.SubText}")
            .Distinct(StringComparer.Ordinal)
            .Count() > 1;

        var cells = new List<ComparisonCellModel>(rooms.Count);
        for (var i = 0; i < rooms.Count; i++)
        {
            var room = rooms[i];
            var (display, subText, isCaution) = formatted[i];
            cells.Add(new ComparisonCellModel(
                RoomId: room.Id,
                DisplayText: display,
                SubText: subText,
                IsBestValue: false,
                BestValueBadgeText: null,
                HasAmenity: null,
                IsUnavailable: room.Status != ListingStatus.Available,
                AccessibilityText: BuildAccessibilityText(room.Title, rowLabel, display, subText, null, null),
                DeltaText: null,
                IsCaution: isCaution));
        }

        return new ComparisonRowModel(
            kind,
            rowLabel,
            cells,
            ComparisonSectionKind.CostBreakdown,
            hasDifference,
            IsBreakdownRow: true);
    }

    private static ComparisonRowModel BuildSafetyScoreRow(
        IReadOnlyList<CompareRoomDto> rooms,
        IReadOnlyList<int> eligibleIndices,
        CultureInfo culture,
        string bestValueText)
    {
        var rowLabel = AppResources.GetString("Compare_Row_SafetyScore", culture);
        var winners = ComparisonMetricHelper.FindBestSafetyScoreIndices(rooms, eligibleIndices);
        var bestVerifiedScore = winners.Count > 0 ? rooms[winners.First()].SafetyScore : 0;
        var hasDifference = rooms
            .Select(r => (r.IsSafetyVerified, r.SafetyScore))
            .Distinct()
            .Count() > 1;
        var eligibleSet = new HashSet<int>(eligibleIndices);

        var cells = BuildScoredCells(
            rooms,
            rowLabel,
            winners,
            bestValueText,
            i => string.Format(culture, AppResources.GetString("Compare_SafetyScoreValue", culture), rooms[i].SafetyScore),
            i => AppResources.GetString(rooms[i].IsSafetyVerified ? "Compare_SafetyVerified" : "Compare_SafetyUnverified", culture),
            _ => false,
            i => eligibleSet.Contains(i) && rooms[i].IsSafetyVerified && bestVerifiedScore > rooms[i].SafetyScore
                ? string.Format(culture, AppResources.GetString("Compare_Delta_MinusSafety", culture), bestVerifiedScore - rooms[i].SafetyScore)
                : null);

        return new ComparisonRowModel(
            ComparisonRowKind.SafetyScore,
            rowLabel,
            cells,
            ComparisonSectionKind.Safety,
            hasDifference,
            IsBreakdownRow: false);
    }

    private static ComparisonRowModel BuildRoomTypeRow(IReadOnlyList<CompareRoomDto> rooms, CultureInfo culture)
    {
        var rowLabel = AppResources.GetString("Compare_Row_RoomType", culture);
        var hasDifference = rooms.Select(r => r.RoomType).Distinct().Count() > 1;
        var cells = rooms.Select(room =>
        {
            var text = AppResources.GetString($"RoomType_{room.RoomType}", culture);
            return new ComparisonCellModel(
                RoomId: room.Id,
                DisplayText: text,
                SubText: null,
                IsBestValue: false,
                BestValueBadgeText: null,
                HasAmenity: null,
                IsUnavailable: room.Status != ListingStatus.Available,
                AccessibilityText: $"{room.Title}, {rowLabel}, {text}");
        }).ToList();

        return new ComparisonRowModel(
            ComparisonRowKind.RoomType,
            rowLabel,
            cells,
            ComparisonSectionKind.SpaceAndLocation,
            hasDifference,
            IsBreakdownRow: false);
    }

    private static void AppendAmenityRows(
        List<ComparisonRowModel> rows,
        IReadOnlyList<CompareRoomDto> rooms,
        CultureInfo culture)
    {
        var roomAmenitySets = rooms
            .Select(room => room.Amenities is null ? new HashSet<Amenity>() : new HashSet<Amenity>(room.Amenities))
            .ToList();

        var unionAmenities = roomAmenitySets
            .SelectMany(set => set)
            .Distinct()
            .ToList();

        if (unionAmenities.Count == 0)
        {
            var label = AppResources.GetString("Compare_Row_AmenitiesSection", culture);
            var emptyText = AppResources.GetString("Compare_Row_NoAmenities", culture);
            var emptyCells = rooms.Select(room => new ComparisonCellModel(
                RoomId: room.Id,
                DisplayText: emptyText,
                SubText: null,
                IsBestValue: false,
                BestValueBadgeText: null,
                HasAmenity: null,
                IsUnavailable: room.Status != ListingStatus.Available,
                AccessibilityText: $"{room.Title}, {label}, {emptyText}")).ToList();

            rows.Add(new ComparisonRowModel(
                ComparisonRowKind.AmenityEmpty,
                label,
                emptyCells,
                ComparisonSectionKind.Amenities,
                HasDifference: false,
                IsBreakdownRow: false));
            return;
        }

        // T10.4: differing amenities surface ahead of shared amenities, preserving enum order (1..15) within each group.
        var orderedAmenities = unionAmenities
            .Select(amenity =>
            {
                var presentCount = roomAmenitySets.Count(set => set.Contains(amenity));
                return (Amenity: amenity, HasDifference: presentCount > 0 && presentCount < rooms.Count);
            })
            .OrderByDescending(item => item.HasDifference)
            .ThenBy(item => (int)item.Amenity)
            .ToList();

        var yesText = AppResources.GetString("Compare_Amenity_Yes", culture);
        var noText = AppResources.GetString("Compare_Amenity_No", culture);

        foreach (var (amenity, hasDifference) in orderedAmenities)
        {
            var label = AppResources.GetString($"Amenity_{amenity}", culture);
            var cells = new List<ComparisonCellModel>(rooms.Count);
            for (var i = 0; i < rooms.Count; i++)
            {
                var room = rooms[i];
                var hasAmenity = roomAmenitySets[i].Contains(amenity);
                var statusText = hasAmenity ? yesText : noText;
                cells.Add(new ComparisonCellModel(
                    RoomId: room.Id,
                    DisplayText: statusText,
                    SubText: null,
                    IsBestValue: false,
                    BestValueBadgeText: null,
                    HasAmenity: hasAmenity,
                    IsUnavailable: room.Status != ListingStatus.Available,
                    AccessibilityText: $"{room.Title}, {label}, {statusText}"));
            }

            rows.Add(new ComparisonRowModel(
                ComparisonRowKind.Amenity,
                label,
                cells,
                ComparisonSectionKind.Amenities,
                hasDifference,
                IsBreakdownRow: false));
        }
    }

    private static (HashSet<int> Winners, TValue? BestValue) FindBestIndicesAndValue<TValue>(
        IReadOnlyList<TValue> values,
        IReadOnlyList<int> eligibleIndices,
        bool lowerIsBetter)
        where TValue : IComparable<TValue>
    {
        var winners = new HashSet<int>();
        if (eligibleIndices.Count < 2)
        {
            return (winners, default);
        }

        var best = values[eligibleIndices[0]];
        var worst = best;

        for (var k = 1; k < eligibleIndices.Count; k++)
        {
            var candidate = values[eligibleIndices[k]];
            var cmpBest = candidate.CompareTo(best);
            var cmpWorst = candidate.CompareTo(worst);

            if (lowerIsBetter)
            {
                if (cmpBest < 0) best = candidate;
                if (cmpWorst > 0) worst = candidate;
            }
            else
            {
                if (cmpBest > 0) best = candidate;
                if (cmpWorst < 0) worst = candidate;
            }
        }

        if (best.CompareTo(worst) == 0)
        {
            return (winners, default);
        }

        foreach (var index in eligibleIndices)
        {
            if (values[index].CompareTo(best) == 0)
            {
                winners.Add(index);
            }
        }

        return (winners, best);
    }

    private static string FormatPerM2(long? amountVnd, CultureInfo culture)
    {
        if (!amountVnd.HasValue || amountVnd.Value < 0)
        {
            return CultureFormatting.FallbackValue;
        }

        var compact = ComparisonMetricHelper.FormatRoundedShortMoney(amountVnd.Value, culture);
        return string.Format(culture, AppResources.GetString("Compare_Value_PerM2", culture), compact);
    }

    private static string? FormatMoneyDelta(long diffVnd, CultureInfo culture) =>
        diffVnd <= 0
            ? null
            : string.Format(
                culture,
                AppResources.GetString("Compare_Delta_PlusMoney", culture),
                ComparisonMetricHelper.FormatRoundedShortMoney(diffVnd, culture));

    private static string? FormatPerM2Delta(long diffVnd, CultureInfo culture) =>
        diffVnd < 1_000
            ? null
            : string.Format(
                culture,
                AppResources.GetString("Compare_Delta_PlusPerM2", culture),
                ComparisonMetricHelper.FormatRoundedShortMoney(diffVnd, culture));

    private static string? FormatAreaDelta(double diffM2, CultureInfo culture)
    {
        var rounded = Math.Round(diffM2, 1, MidpointRounding.AwayFromZero);
        return rounded < 0.1
            ? null
            : string.Format(culture, AppResources.GetString("Compare_Delta_MinusArea", culture), rounded.ToString("0.#", culture));
    }

    private static string? FormatDistanceDelta(double diffKm, CultureInfo culture)
    {
        var rounded = Math.Round(diffKm, 1, MidpointRounding.AwayFromZero);
        return rounded < 0.1
            ? null
            : string.Format(culture, AppResources.GetString("Compare_Delta_PlusDistance", culture), rounded.ToString("0.0", culture));
    }

    private static string BuildAccessibilityText(
        string roomTitle,
        string rowLabel,
        string displayText,
        string? subText,
        string? bestValueBadgeText,
        string? deltaText)
    {
        var parts = new List<string>(6) { roomTitle, rowLabel, displayText };
        if (!string.IsNullOrWhiteSpace(subText))
        {
            parts.Add(subText);
        }

        if (!string.IsNullOrWhiteSpace(bestValueBadgeText))
        {
            parts.Add(bestValueBadgeText);
        }

        if (!string.IsNullOrWhiteSpace(deltaText))
        {
            parts.Add(deltaText);
        }

        return string.Join(", ", parts);
    }

    private static string FormatDistanceKm(double distanceKm, CultureInfo culture)
    {
        if (!double.IsFinite(distanceKm) || distanceKm < 0)
        {
            return CultureFormatting.FallbackValue;
        }

        // BR-SRCH-03 / ui-ux-spec §6: 1 decimal in km, "< 0.1 km" when rounded value is 0.0.
        if (distanceKm < 0.05)
        {
            return string.Format(
                culture,
                AppResources.GetString("Compare_DistanceLessThan", culture),
                0.1.ToString("0.0", culture));
        }

        return string.Format(
            culture,
            AppResources.GetString("Compare_DistanceValue", culture),
            distanceKm.ToString("0.0", culture));
    }
}
