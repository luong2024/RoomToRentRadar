namespace RoomToRentRadar.Api.Models;

/// <summary>
/// US13 / T13.1 — vùng đánh giá an ninh, lưu trong container SafetyZones (Partition Key: /campusId).
/// <see cref="Ring"/> là ring GeoJSON đã đóng, mỗi điểm [longitude, latitude].
/// </summary>
public sealed class SafetyZoneDocument
{
    public string Id { get; set; } = string.Empty;

    public string CampusId { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string Tier { get; set; } = string.Empty;

    public double SafetyScore { get; set; }

    public string Note { get; set; } = string.Empty;

    public IReadOnlyList<double[]> Ring { get; set; } = [];

    public DateTimeOffset UpdatedAt { get; set; }
}
