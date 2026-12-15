using System.Globalization;
using RoomToRentRadar.Converters;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Services;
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
        var unavailableText = AppResources.GetString("Compare_Status_Unavailable", effectiveCulture);

        var columns = rooms.Select(room =>
        {
            var isUnavailable = room.Status != ListingStatus.Available;
            var removeDescription = string.Format(
                effectiveCulture,
                AppResources.GetString("Compare_RemoveRoomDescription", effectiveCulture),
                room.Title);

            return new ComparisonColumnModel(
                RoomId: room.Id,
                Title: room.Title,
                CoverThumbUrl: room.CoverThumbUrl,
                Status: room.Status,
                IsUnavailable: isUnavailable,
                StatusBadgeText: isUnavailable ? unavailableText : null,
                RemoveDescription: removeDescription);
        }).ToList();

        // Best Value rules (US10 / BR-CPR-02 / BR-CPR-04):
        // - Only Available rooms are eligible; unavailable rooms never win Best Value.
        // - Requires >= 2 eligible rooms to highlight any winner.
        // - All-way tie among eligible rooms -> highlight none; partial tie (2 of 3) -> highlight all tied winners.
        var eligibleIndices = new List<int>(rooms.Count);
        var eligibleCompleteUtilitiesIndices = new List<int>(rooms.Count);
        for (var i = 0; i < rooms.Count; i++)
        {
            if (rooms[i].Status == ListingStatus.Available)
            {
                eligibleIndices.Add(i);
                if (!IsUtilityIncomplete(rooms[i]))
                {
                    eligibleCompleteUtilitiesIndices.Add(i);
                }
            }
        }

        var moveInFormulaSub = AppResources.GetString("Compare_Sub_MoveInFormula", effectiveCulture);
        var estimateSub = AppResources.GetString("Compare_Sub_Estimate", effectiveCulture);
        var incompleteSub = AppResources.GetString("Compare_Sub_IncompleteUtilities", effectiveCulture);

        var rows = new List<ComparisonRowModel>(24)
        {
            // Section 1: Cost & real value (BR-CPR-02 + BR-CPR-04)
            BuildNumericRow(
                ComparisonRowKind.Rent,
                ComparisonSectionKind.CostAndValue,
                AppResources.GetString("Compare_Row_Rent", effectiveCulture),
                rooms,
                eligibleIndices,
                r => r.MonthlyRentVnd,
                lowerIsBetter: true,
                r => CultureFormatting.FormatMonthlyPrice(r.MonthlyRentVnd, effectiveCulture),
                _ => null,
                _ => false,
                (value, best) => FormatMoneyDelta(value - best, effectiveCulture),
                bestValueText),

            BuildNumericRow(
                ComparisonRowKind.Deposit,
                ComparisonSectionKind.CostAndValue,
                AppResources.GetString("Compare_Row_Deposit", effectiveCulture),
                rooms,
                eligibleIndices,
                r => r.DepositVnd,
                lowerIsBetter: true,
                r => CultureFormatting.FormatDepositMoney(r.DepositVnd, effectiveCulture),
                _ => null,
                _ => false,
                (value, best) => FormatMoneyDelta(value - best, effectiveCulture),
                bestValueText),

            BuildNullableNumericRow(
                ComparisonRowKind.EstimatedMoveInCost,
                ComparisonSectionKind.CostAndValue,
                AppResources.GetString("Compare_Row_MoveInCost", effectiveCulture),
                rooms,
                eligibleIndices,
                GetMoveInCost,
                lowerIsBetter: true,
                (_, value) => value.HasValue
                    ? CultureFormatting.FormatDepositMoney(value.Value, effectiveCulture)
                    : CultureFormatting.FallbackValue,
                _ => moveInFormulaSub,
                _ => false,
                (value, best) => FormatMoneyDelta(value - best, effectiveCulture),
                bestValueText),

            BuildNullableNumericRow(
                ComparisonRowKind.RentPerM2,
                ComparisonSectionKind.CostAndValue,
                AppResources.GetString("Compare_Row_RentPerM2", effectiveCulture),
                rooms,
                eligibleIndices,
                GetRentPerM2,
                lowerIsBetter: true,
                (_, value) => FormatPerM2(value, effectiveCulture),
                _ => null,
                _ => false,
                (value, best) => FormatPerM2Delta(value - best, effectiveCulture),
                bestValueText),

            BuildNumericRow(
                ComparisonRowKind.EstimatedMonthlyCost,
                ComparisonSectionKind.CostAndValue,
                AppResources.GetString("Compare_Row_EstimatedCost", effectiveCulture),
                rooms,
                eligibleIndices,
                r => r.EstimatedMonthlyTotalVnd,
                lowerIsBetter: true,
                r => CultureFormatting.FormatMonthlyPrice(r.EstimatedMonthlyTotalVnd, effectiveCulture),
                r => IsUtilityIncomplete(r)
                    ? incompleteSub
                    : r.ValueMetrics is not null ? estimateSub : null,
                IsUtilityIncomplete,
                (value, best) => FormatMoneyDelta(value - best, effectiveCulture),
                bestValueText),

            // BR-CPR-04: only Available rooms with isUtilityPricingComplete == true may win Best Value here.
            BuildNullableNumericRow(
                ComparisonRowKind.EstimatedMonthlyCostPerM2,
                ComparisonSectionKind.CostAndValue,
                AppResources.GetString("Compare_Row_EstimatedCostPerM2", effectiveCulture),
                rooms,
                eligibleCompleteUtilitiesIndices,
                GetEstimatedMonthlyCostPerM2,
                lowerIsBetter: true,
                (_, value) => FormatPerM2(value, effectiveCulture),
                r => IsUtilityIncomplete(r) ? incompleteSub : estimateSub,
                IsUtilityIncomplete,
                (value, best) => FormatPerM2Delta(value - best, effectiveCulture),
                bestValueText)
        };

        // Section 2: Collapsible Utility Cost Breakdown (BR-CPR-04 / BR-LST-03)
        var hasCostBreakdown = rooms.Any(r => r.ValueMetrics is not null);
        if (hasCostBreakdown)
        {
            AppendUtilityBreakdownRows(rows, rooms, effectiveCulture);
        }

        // Section 3: Space & Location
        rows.Add(BuildNumericRow(
            ComparisonRowKind.Area,
            ComparisonSectionKind.SpaceAndLocation,
            AppResources.GetString("Compare_Row_Area", effectiveCulture),
            rooms,
            eligibleIndices,
            r => Math.Round(r.AreaM2, 2, MidpointRounding.AwayFromZero),
            lowerIsBetter: false,
            r => CultureFormatting.FormatArea(r.AreaM2, effectiveCulture),
            _ => null,
            _ => false,
            (value, best) => FormatAreaDelta(best - value, effectiveCulture),
            bestValueText));

        rows.Add(BuildNumericRow(
            ComparisonRowKind.Distance,
            ComparisonSectionKind.SpaceAndLocation,
            AppResources.GetString("Compare_Row_Distance", effectiveCulture),
            rooms,
            eligibleIndices,
            r => Math.Round(r.DistanceKm, 1, MidpointRounding.AwayFromZero),
            lowerIsBetter: true,
            r => FormatDistanceKm(r.DistanceKm, effectiveCulture),
            _ => null,
            _ => false,
            (value, best) => FormatDistanceDelta(value - best, effectiveCulture),
            bestValueText));

        rows.Add(BuildRoomTypeRow(rooms, effectiveCulture));

        // Section 4: Safety
        rows.Add(BuildSafetyScoreRow(rooms, eligibleIndices, effectiveCulture, bestValueText));

        // Section 5: Amenities (differing amenities sorted ahead of shared amenities)
        AppendAmenityRows(rows, rooms, effectiveCulture);

        var insights = ComparisonInsightBuilder.Build(rooms, campusLabel, effectiveCulture);
        var hasIncompleteUtilities = rooms.Any(IsUtilityIncomplete);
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
        var bestValueText = AppResources.GetString("Compare_BestValue", effectiveCulture);
        var unavailableText = AppResources.GetString("Compare_Status_Unavailable", effectiveCulture);
        var insightsTitle = AppResources.GetString("Compare_Insights_Title", effectiveCulture);
        var sectionTitles = BuildSectionTitles(effectiveCulture);

        return new ComparisonExportDocument(
            AppName: AppDisplayName,
            Title: title,
            SubtitleCampusAndDate: subtitle,
            FooterText: footer,
            BestValueBadgeText: bestValueText,
            UnavailableBadgeText: unavailableText,
            Table: table,
            InsightsTitle: insightsTitle,
            SectionTitles: sectionTitles);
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

        var cells = new List<ComparisonCellModel>(rooms.Count);
        for (var i = 0; i < rooms.Count; i++)
        {
            var room = rooms[i];
            var displayText = formatValue(room);
            var subText = formatSubText(room);
            var isBest = winners.Contains(i);
            var isUnavailable = room.Status != ListingStatus.Available;
            var isCaution = isCautionSelector(room);
            string? deltaText = null;

            if (!isBest
                && winners.Count > 0
                && bestValue is not null
                && eligibleSet.Contains(i)
                && !isCaution)
            {
                deltaText = formatDelta(values[i], bestValue);
            }

            cells.Add(new ComparisonCellModel(
                RoomId: room.Id,
                DisplayText: displayText,
                SubText: subText,
                IsBestValue: isBest,
                BestValueBadgeText: isBest ? bestValueText : null,
                HasAmenity: null,
                IsUnavailable: isUnavailable,
                AccessibilityText: BuildAccessibilityText(room.Title, rowLabel, displayText, subText, isBest ? bestValueText : null, deltaText),
                DeltaText: deltaText,
                IsCaution: isCaution));
        }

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

        var cells = new List<ComparisonCellModel>(rooms.Count);
        for (var i = 0; i < rooms.Count; i++)
        {
            var room = rooms[i];
            var value = values[i];
            var displayText = formatValue(room, value);
            var subText = formatSubText(room);
            var isBest = winners.Contains(i);
            var isUnavailable = room.Status != ListingStatus.Available;
            var isCaution = isCautionSelector(room);
            string? deltaText = null;

            if (!isBest
                && winners.Count > 0
                && value.HasValue
                && validEligibleSet.Contains(i)
                && !isCaution)
            {
                deltaText = formatDelta(value.Value, bestValue);
            }

            cells.Add(new ComparisonCellModel(
                RoomId: room.Id,
                DisplayText: displayText,
                SubText: subText,
                IsBestValue: isBest,
                BestValueBadgeText: isBest ? bestValueText : null,
                HasAmenity: null,
                IsUnavailable: isUnavailable,
                AccessibilityText: BuildAccessibilityText(room.Title, rowLabel, displayText, subText, isBest ? bestValueText : null, deltaText),
                DeltaText: deltaText,
                IsCaution: isCaution));
        }

        return new ComparisonRowModel(kind, rowLabel, cells, section, hasDifference, IsBreakdownRow: false);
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
            room =>
            {
                var bd = room.ValueMetrics?.MonthlyCostBreakdown;
                if (bd?.ElectricityPriceVndPerKwh is null)
                {
                    return (notListed, null, true);
                }

                var rate = string.Format(
                    culture,
                    AppResources.GetString("Compare_Value_PerKwh", culture),
                    CultureFormatting.FormatCurrency(bd.ElectricityPriceVndPerKwh.Value, culture));
                var est = bd.EstimatedElectricityVnd.HasValue
                    ? string.Format(
                        culture,
                        AppResources.GetString("Compare_Sub_AssumedKwh", culture),
                        CultureFormatting.FormatCompactMoney(bd.EstimatedElectricityVnd.Value, culture),
                        bd.AssumedElectricityKwh)
                    : null;
                return (rate, est, false);
            }));

        rows.Add(BuildBreakdownRow(
            ComparisonRowKind.UtilityWater,
            AppResources.GetString("Compare_Row_Water", culture),
            rooms,
            room =>
            {
                var bd = room.ValueMetrics?.MonthlyCostBreakdown;
                if (bd is null)
                {
                    return (notListed, null, true);
                }

                if (bd.WaterPriceUnit == WaterPriceUnit.Included)
                {
                    return (includedText, null, false);
                }

                if (!bd.WaterPriceVnd.HasValue)
                {
                    return (notListed, null, true);
                }

                if (bd.WaterPriceUnit == WaterPriceUnit.PerPerson)
                {
                    var text = string.Format(
                        culture,
                        AppResources.GetString("Compare_Value_PerPerson", culture),
                        CultureFormatting.FormatCompactMoney(bd.WaterPriceVnd.Value, culture));
                    return (text, null, false);
                }

                var unitRate = string.Format(
                    culture,
                    AppResources.GetString("Compare_Value_PerCubicMeter", culture),
                    CultureFormatting.FormatCompactMoney(bd.WaterPriceVnd.Value, culture));
                var waterEst = bd.EstimatedWaterVnd.HasValue
                    ? string.Format(
                        culture,
                        AppResources.GetString("Compare_Sub_AssumedM3", culture),
                        CultureFormatting.FormatCompactMoney(bd.EstimatedWaterVnd.Value, culture),
                        bd.AssumedWaterCubicMeters)
                    : null;
                return (unitRate, waterEst, false);
            }));

        rows.Add(BuildBreakdownRow(
            ComparisonRowKind.UtilityInternet,
            AppResources.GetString("Compare_Row_Internet", culture),
            rooms,
            room =>
            {
                var fee = room.ValueMetrics?.MonthlyCostBreakdown.InternetFeeVnd;
                if (!fee.HasValue)
                {
                    return (notListed, null, true);
                }

                return fee.Value == 0
                    ? (freeText, null, false)
                    : (CultureFormatting.FormatMonthlyPrice(fee.Value, culture), null, false);
            }));

        rows.Add(BuildBreakdownRow(
            ComparisonRowKind.UtilityParking,
            AppResources.GetString("Compare_Row_Parking", culture),
            rooms,
            room =>
            {
                var fee = room.ValueMetrics?.MonthlyCostBreakdown.ParkingFeeVnd;
                if (!fee.HasValue)
                {
                    return (notListed, null, true);
                }

                return fee.Value == 0
                    ? (freeText, null, false)
                    : (CultureFormatting.FormatMonthlyPrice(fee.Value, culture), null, false);
            }));

        if (rooms.Any(r => r.ValueMetrics?.MonthlyCostBreakdown.HasOtherFeesNote == true))
        {
            rows.Add(BuildBreakdownRow(
                ComparisonRowKind.UtilityOtherFees,
                AppResources.GetString("Compare_Row_OtherFees", culture),
                rooms,
                room =>
                {
                    var note = room.ValueMetrics?.MonthlyCostBreakdown.OtherFeesNote;
                    return string.IsNullOrWhiteSpace(note)
                        ? (noneText, null, false)
                        : (note.Trim(), null, true);
                }));
        }
    }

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
        var winners = FindBestSafetyScoreIndices(rooms, eligibleIndices);
        var bestVerifiedScore = winners.Count > 0 ? rooms[winners.First()].SafetyScore : 0;
        var hasDifference = rooms
            .Select(r => (r.IsSafetyVerified, r.SafetyScore))
            .Distinct()
            .Count() > 1;
        var eligibleSet = new HashSet<int>(eligibleIndices);

        var cells = new List<ComparisonCellModel>(rooms.Count);
        for (var i = 0; i < rooms.Count; i++)
        {
            var room = rooms[i];
            var displayText = string.Format(
                culture,
                AppResources.GetString("Compare_SafetyScoreValue", culture),
                room.SafetyScore);
            var subText = AppResources.GetString(
                room.IsSafetyVerified ? "Compare_SafetyVerified" : "Compare_SafetyUnverified",
                culture);
            var isBest = winners.Contains(i);
            var isUnavailable = room.Status != ListingStatus.Available;
            string? deltaText = null;

            if (!isBest
                && winners.Count > 0
                && eligibleSet.Contains(i)
                && room.IsSafetyVerified
                && bestVerifiedScore > room.SafetyScore)
            {
                deltaText = string.Format(
                    culture,
                    AppResources.GetString("Compare_Delta_MinusSafety", culture),
                    bestVerifiedScore - room.SafetyScore);
            }

            cells.Add(new ComparisonCellModel(
                RoomId: room.Id,
                DisplayText: displayText,
                SubText: subText,
                IsBestValue: isBest,
                BestValueBadgeText: isBest ? bestValueText : null,
                HasAmenity: null,
                IsUnavailable: isUnavailable,
                AccessibilityText: BuildAccessibilityText(room.Title, rowLabel, displayText, subText, isBest ? bestValueText : null, deltaText),
                DeltaText: deltaText,
                IsCaution: false));
        }

        return new ComparisonRowModel(
            ComparisonRowKind.SafetyScore,
            rowLabel,
            cells,
            ComparisonSectionKind.Safety,
            hasDifference,
            IsBreakdownRow: false);
    }

    // BR-LST-08 + BR-CPR-02: only Available rooms with an Admin-verified positive SafetyScore
    // may win Best Value; unverified self-declared scores never beat verified rooms.
    private static HashSet<int> FindBestSafetyScoreIndices(
        IReadOnlyList<CompareRoomDto> rooms,
        IReadOnlyList<int> eligibleIndices)
    {
        var winners = new HashSet<int>();
        if (eligibleIndices.Count < 2)
        {
            return winners;
        }

        var first = rooms[eligibleIndices[0]];
        var allEqual = eligibleIndices.All(i =>
            rooms[i].IsSafetyVerified == first.IsSafetyVerified
            && rooms[i].SafetyScore == first.SafetyScore);

        if (allEqual)
        {
            return winners;
        }

        var verifiedCandidates = eligibleIndices
            .Where(i => rooms[i].IsSafetyVerified && rooms[i].SafetyScore > 0)
            .ToList();

        if (verifiedCandidates.Count == 0)
        {
            return winners;
        }

        var bestScore = verifiedCandidates.Max(i => rooms[i].SafetyScore);
        foreach (var index in verifiedCandidates)
        {
            if (rooms[index].SafetyScore == bestScore)
            {
                winners.Add(index);
            }
        }

        return winners;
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

        // T10.4: differing amenities (some rooms ✓, some ✗) surface ahead of shared amenities,
        // preserving fixed Amenity enum order (1..15) within each group.
        var orderedAmenities = unionAmenities
            .Select(amenity =>
            {
                var presentCount = roomAmenitySets.Count(set => set.Contains(amenity));
                var hasDifference = presentCount > 0 && presentCount < rooms.Count;
                return (Amenity: amenity, HasDifference: hasDifference);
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

        // All eligible rooms tie on this row -> highlight none.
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

    private static bool IsUtilityIncomplete(CompareRoomDto room) =>
        room.ValueMetrics?.MonthlyCostBreakdown.IsUtilityPricingComplete == false;

    private static long? GetRentPerM2(CompareRoomDto room) =>
        room.ValueMetrics?.RentPerM2Vnd
        ?? RoomValueMetricsCalculator.CalculatePerSquareMeterVnd(room.MonthlyRentVnd, room.AreaM2);

    private static long? GetEstimatedMonthlyCostPerM2(CompareRoomDto room) =>
        room.ValueMetrics?.EstimatedMonthlyCostPerM2Vnd
        ?? RoomValueMetricsCalculator.CalculatePerSquareMeterVnd(room.EstimatedMonthlyTotalVnd, room.AreaM2);

    private static long? GetMoveInCost(CompareRoomDto room) =>
        room.ValueMetrics?.EstimatedMoveInCostVnd
        ?? RoomValueMetricsCalculator.CalculateEstimatedMoveInCostVnd(room.MonthlyRentVnd, room.DepositVnd);

    private static string FormatPerM2(long? amountVnd, CultureInfo culture)
    {
        if (!amountVnd.HasValue || amountVnd.Value < 0)
        {
            return CultureFormatting.FallbackValue;
        }

        var compact = amountVnd.Value >= 1_000
            ? FormatRoundedShortMoney(amountVnd.Value, culture)
            : CultureFormatting.FormatCurrency(amountVnd.Value, culture);

        return string.Format(culture, AppResources.GetString("Compare_Value_PerM2", culture), compact);
    }

    private static string? FormatMoneyDelta(long diffVnd, CultureInfo culture)
    {
        if (diffVnd <= 0)
        {
            return null;
        }

        return string.Format(
            culture,
            AppResources.GetString("Compare_Delta_PlusMoney", culture),
            FormatRoundedShortMoney(diffVnd, culture));
    }

    private static string? FormatPerM2Delta(long diffVnd, CultureInfo culture)
    {
        if (diffVnd < 1_000)
        {
            return null;
        }

        return string.Format(
            culture,
            AppResources.GetString("Compare_Delta_PlusPerM2", culture),
            FormatRoundedShortMoney(diffVnd, culture));
    }

    private static string? FormatAreaDelta(double diffM2, CultureInfo culture)
    {
        var rounded = Math.Round(diffM2, 1, MidpointRounding.AwayFromZero);
        if (rounded < 0.1)
        {
            return null;
        }

        return string.Format(
            culture,
            AppResources.GetString("Compare_Delta_MinusArea", culture),
            rounded.ToString("0.#", culture));
    }

    private static string? FormatDistanceDelta(double diffKm, CultureInfo culture)
    {
        var rounded = Math.Round(diffKm, 1, MidpointRounding.AwayFromZero);
        if (rounded < 0.1)
        {
            return null;
        }

        return string.Format(
            culture,
            AppResources.GetString("Compare_Delta_PlusDistance", culture),
            rounded.ToString("0.0", culture));
    }

    /// <summary>
    /// Formats a VND amount compactly for deltas and per-m² metrics (e.g. 125,432 -> "125k", 1,400,000 -> "1.4M" / "1,4 tr").
    /// Exact multiples of 1,000 delegate to <see cref="CultureFormatting.FormatCompactMoney"/>.
    /// </summary>
    private static string FormatRoundedShortMoney(long amountVnd, CultureInfo culture)
    {
        if (amountVnd >= 1_000 && amountVnd % 1_000 == 0)
        {
            return CultureFormatting.FormatCompactMoney(amountVnd, culture);
        }

        if (amountVnd >= 1_000)
        {
            var roundedThousands = (long)Math.Round(amountVnd / 1_000m, 0, MidpointRounding.AwayFromZero) * 1_000L;
            return CultureFormatting.FormatCompactMoney(roundedThousands, culture);
        }

        return CultureFormatting.FormatCurrency(amountVnd, culture);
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
