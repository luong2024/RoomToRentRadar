using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Services.Compare.Core;

/// <summary>Row types defined by BR-CPR-02 for the side-by-side comparison table.</summary>
public enum ComparisonRowKind
{
    Rent,
    Deposit,
    EstimatedMonthlyCost,
    Area,
    Distance,
    RoomType,
    SafetyScore,
    Amenity,
    AmenityEmpty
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

/// <summary>One cell in the comparison matrix (numeric, categorical, or amenity ✓/✗).</summary>
public sealed record ComparisonCellModel(
    string RoomId,
    string DisplayText,
    string? SubText,
    bool IsBestValue,
    string? BestValueBadgeText,
    bool? HasAmenity,
    bool IsUnavailable,
    string AccessibilityText);

/// <summary>One row of the comparison matrix with its sticky label and per-room cells.</summary>
public sealed record ComparisonRowModel(
    ComparisonRowKind Kind,
    string Label,
    IReadOnlyList<ComparisonCellModel> Cells);

/// <summary>Immutable presentation model of the side-by-side comparison table (SCR-CMP-01, BR-CPR-02).</summary>
public sealed record ComparisonTableModel(
    string CampusId,
    string CampusDisplayName,
    IReadOnlyList<ComparisonColumnModel> Columns,
    IReadOnlyList<ComparisonRowModel> Rows);
