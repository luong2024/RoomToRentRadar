namespace RoomToRentRadar.Services.Compare.Core;

/// <summary>
/// Platform-neutral document describing a comparison table PNG export (US10 AC3, UC-14, BR-CPR-03).
/// </summary>
public sealed record ComparisonExportDocument(
    string AppName,
    string Title,
    string SubtitleCampusAndDate,
    string FooterText,
    string BestValueBadgeText,
    string UnavailableBadgeText,
    ComparisonTableModel Table);
