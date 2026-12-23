using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Services.Compare.Core;

/// <summary>Logical sections displayed on SCR-CMP-01 and exported PNGs.</summary>
public enum ComparisonSectionKind
{
    CostAndValue,
    CostBreakdown,
    SpaceAndLocation,
    Safety,
    Amenities
}

/// <summary>Row types defined by BR-CPR-02 and BR-CPR-04 for the side-by-side comparison table.</summary>
public enum ComparisonRowKind
{
    Rent,
    Deposit,
    EstimatedMoveInCost,
    RentPerM2,
    EstimatedMonthlyCost,
    EstimatedMonthlyCostPerM2,
    UtilityElectricity,
    UtilityWater,
    UtilityInternet,
    UtilityParking,
    UtilityOtherFees,
    Area,
    Distance,
    RoomType,
    SafetyScore,
    Amenity,
    AmenityEmpty
}

/// <summary>Concrete real-data advantages for one available compared room.</summary>
public sealed record ComparisonRoomInsightModel(
    string RoomId,
    string RoomTitle,
    IReadOnlyList<string> Highlights);

/// <summary>Real-value comparison insights summary rendered at the top of SCR-CMP-01 and exported PNGs.</summary>
public sealed record ComparisonInsightsSummaryModel(
    IReadOnlyList<ComparisonRoomInsightModel> RoomInsights,
    string? CautionText)
{
    public static readonly ComparisonInsightsSummaryModel Empty = new([], null);

    public bool HasInsights => RoomInsights.Count > 0;

    public bool HasCaution => !string.IsNullOrWhiteSpace(CautionText);

    public bool HasAnyContent => HasInsights || HasCaution;
}

/// <summary>Header model for one compared room column on SCR-CMP-01.</summary>
public sealed record ComparisonColumnModel(
    string RoomId,
    string Title,
    string? CoverThumbUrl,
    ListingStatus Status,
    bool IsUnavailable,
    string? StatusBadgeText,
    string RemoveDescription);

/// <summary>One cell in the comparison matrix (numeric, value-metric, breakdown, categorical, or amenity ✓/✗).</summary>
public sealed record ComparisonCellModel(
    string RoomId,
    string DisplayText,
    string? SubText,
    bool IsBestValue,
    string? BestValueBadgeText,
    bool? HasAmenity,
    bool IsUnavailable,
    string AccessibilityText,
    string? DeltaText = null,
    bool IsCaution = false);

/// <summary>One row of the comparison matrix with its sticky label, section metadata, and per-room cells.</summary>
public sealed record ComparisonRowModel(
    ComparisonRowKind Kind,
    string Label,
    IReadOnlyList<ComparisonCellModel> Cells,
    ComparisonSectionKind Section = ComparisonSectionKind.CostAndValue,
    bool HasDifference = true,
    bool IsBreakdownRow = false);

/// <summary>Immutable presentation model of the side-by-side comparison table (SCR-CMP-01, BR-CPR-02, BR-CPR-04).</summary>
public sealed record ComparisonTableModel(
    string CampusId,
    string CampusDisplayName,
    IReadOnlyList<ComparisonColumnModel> Columns,
    IReadOnlyList<ComparisonRowModel> Rows,
    ComparisonInsightsSummaryModel? Insights = null,
    bool HasCostBreakdown = false,
    bool HasIncompleteUtilities = false,
    bool HasAnyOtherFeesNote = false)
{
    public ComparisonInsightsSummaryModel EffectiveInsights => Insights ?? ComparisonInsightsSummaryModel.Empty;
}
