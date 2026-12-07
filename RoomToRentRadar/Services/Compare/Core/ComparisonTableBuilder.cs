using System.Globalization;
using RoomToRentRadar.Converters;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Resources.Strings;

namespace RoomToRentRadar.Services.Compare.Core;

/// <summary>
/// Builds localized <see cref="ComparisonTableModel"/> and <see cref="ComparisonExportDocument"/>
/// enforcing BR-CPR-02 (Best Value highlighting &amp; amenity rows) and BR-CPR-03 (export metadata).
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

        // Best Value rules (US10 / BR-CPR-02):
        // - Only Available rooms are eligible; unavailable rooms never win Best Value.
        // - Requires >= 2 Available rooms to highlight any winner.
        // - All-way tie among eligible rooms -> highlight none; partial tie (2 of 3) -> highlight all tied winners.
        var eligibleIndices = new List<int>(rooms.Count);
        for (var i = 0; i < rooms.Count; i++)
        {
            if (rooms[i].Status == ListingStatus.Available)
            {
                eligibleIndices.Add(i);
            }
        }

        var rows = new List<ComparisonRowModel>(16)
        {
            BuildNumericRow(
                ComparisonRowKind.Rent,
                AppResources.GetString("Compare_Row_Rent", effectiveCulture),
                rooms,
                eligibleIndices,
                r => r.MonthlyRentVnd,
                lowerIsBetter: true,
                r => CultureFormatting.FormatMonthlyPrice(r.MonthlyRentVnd, effectiveCulture),
                _ => null,
                bestValueText),

            BuildNumericRow(
                ComparisonRowKind.Deposit,
                AppResources.GetString("Compare_Row_Deposit", effectiveCulture),
                rooms,
                eligibleIndices,
                r => r.DepositVnd,
                lowerIsBetter: true,
                r => CultureFormatting.FormatDepositMoney(r.DepositVnd, effectiveCulture),
                _ => null,
                bestValueText),

            BuildNumericRow(
                ComparisonRowKind.EstimatedMonthlyCost,
                AppResources.GetString("Compare_Row_EstimatedCost", effectiveCulture),
                rooms,
                eligibleIndices,
                r => r.EstimatedMonthlyTotalVnd,
                lowerIsBetter: true,
                r => CultureFormatting.FormatMonthlyPrice(r.EstimatedMonthlyTotalVnd, effectiveCulture),
                _ => null,
                bestValueText),

            BuildNumericRow(
                ComparisonRowKind.Area,
                AppResources.GetString("Compare_Row_Area", effectiveCulture),
                rooms,
                eligibleIndices,
                r => Math.Round(r.AreaM2, 2, MidpointRounding.AwayFromZero),
                lowerIsBetter: false,
                r => CultureFormatting.FormatArea(r.AreaM2, effectiveCulture),
                _ => null,
                bestValueText),

            BuildNumericRow(
                ComparisonRowKind.Distance,
                AppResources.GetString("Compare_Row_Distance", effectiveCulture),
                rooms,
                eligibleIndices,
                r => Math.Round(r.DistanceKm, 1, MidpointRounding.AwayFromZero),
                lowerIsBetter: true,
                r => FormatDistanceKm(r.DistanceKm, effectiveCulture),
                _ => null,
                bestValueText),

            BuildRoomTypeRow(rooms, effectiveCulture),

            BuildSafetyScoreRow(rooms, eligibleIndices, effectiveCulture, bestValueText)
        };

        AppendAmenityRows(rows, rooms, effectiveCulture);

        return new ComparisonTableModel(comparison.CampusId, campusLabel, columns, rows);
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

        return new ComparisonExportDocument(
            AppName: AppDisplayName,
            Title: title,
            SubtitleCampusAndDate: subtitle,
            FooterText: footer,
            BestValueBadgeText: bestValueText,
            UnavailableBadgeText: unavailableText,
            Table: table);
    }

    private static ComparisonRowModel BuildNumericRow<TValue>(
        ComparisonRowKind kind,
        string rowLabel,
        IReadOnlyList<CompareRoomDto> rooms,
        IReadOnlyList<int> eligibleIndices,
        Func<CompareRoomDto, TValue> selector,
        bool lowerIsBetter,
        Func<CompareRoomDto, string> formatValue,
        Func<CompareRoomDto, string?> formatSubText,
        string bestValueText)
        where TValue : IComparable<TValue>
    {
        var values = rooms.Select(selector).ToArray();
        var winners = FindBestIndices(values, eligibleIndices, lowerIsBetter);

        var cells = new List<ComparisonCellModel>(rooms.Count);
        for (var i = 0; i < rooms.Count; i++)
        {
            var room = rooms[i];
            var displayText = formatValue(room);
            var subText = formatSubText(room);
            var isBest = winners.Contains(i);
            var isUnavailable = room.Status != ListingStatus.Available;
            var parts = new List<string>(4) { room.Title, rowLabel, displayText };
            if (!string.IsNullOrWhiteSpace(subText))
            {
                parts.Add(subText);
            }

            if (isBest)
            {
                parts.Add(bestValueText);
            }

            cells.Add(new ComparisonCellModel(
                RoomId: room.Id,
                DisplayText: displayText,
                SubText: subText,
                IsBestValue: isBest,
                BestValueBadgeText: isBest ? bestValueText : null,
                HasAmenity: null,
                IsUnavailable: isUnavailable,
                AccessibilityText: string.Join(", ", parts)));
        }

        return new ComparisonRowModel(kind, rowLabel, cells);
    }

    private static ComparisonRowModel BuildSafetyScoreRow(
        IReadOnlyList<CompareRoomDto> rooms,
        IReadOnlyList<int> eligibleIndices,
        CultureInfo culture,
        string bestValueText)
    {
        var rowLabel = AppResources.GetString("Compare_Row_SafetyScore", culture);
        var winners = FindBestSafetyScoreIndices(rooms, eligibleIndices);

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
            var parts = new List<string>(4) { room.Title, rowLabel, displayText, subText };
            if (isBest)
            {
                parts.Add(bestValueText);
            }

            cells.Add(new ComparisonCellModel(
                RoomId: room.Id,
                DisplayText: displayText,
                SubText: subText,
                IsBestValue: isBest,
                BestValueBadgeText: isBest ? bestValueText : null,
                HasAmenity: null,
                IsUnavailable: isUnavailable,
                AccessibilityText: string.Join(", ", parts)));
        }

        return new ComparisonRowModel(ComparisonRowKind.SafetyScore, rowLabel, cells);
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

        return new ComparisonRowModel(ComparisonRowKind.RoomType, rowLabel, cells);
    }

    private static void AppendAmenityRows(
        List<ComparisonRowModel> rows,
        IReadOnlyList<CompareRoomDto> rooms,
        CultureInfo culture)
    {
        var unionAmenities = rooms
            .SelectMany(room => room.Amenities ?? Array.Empty<Amenity>())
            .Distinct()
            .OrderBy(amenity => (int)amenity)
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

            rows.Add(new ComparisonRowModel(ComparisonRowKind.AmenityEmpty, label, emptyCells));
            return;
        }

        var yesText = AppResources.GetString("Compare_Amenity_Yes", culture);
        var noText = AppResources.GetString("Compare_Amenity_No", culture);

        var roomAmenitySets = rooms
            .Select(room => room.Amenities is null ? new HashSet<Amenity>() : new HashSet<Amenity>(room.Amenities))
            .ToList();

        foreach (var amenity in unionAmenities)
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

            rows.Add(new ComparisonRowModel(ComparisonRowKind.Amenity, label, cells));
        }
    }

    private static HashSet<int> FindBestIndices<TValue>(
        IReadOnlyList<TValue> values,
        IReadOnlyList<int> eligibleIndices,
        bool lowerIsBetter)
        where TValue : IComparable<TValue>
    {
        var winners = new HashSet<int>();
        if (eligibleIndices.Count < 2)
        {
            return winners;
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
            return winners;
        }

        foreach (var index in eligibleIndices)
        {
            if (values[index].CompareTo(best) == 0)
            {
                winners.Add(index);
            }
        }

        return winners;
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
