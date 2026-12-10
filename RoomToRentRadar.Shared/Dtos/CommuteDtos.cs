namespace RoomToRentRadar.Shared.Dtos;

/// <summary>
/// Kết quả GET /api/v1/listings/{listingId}/commute?campusId=... (US09 / T09.1).
/// Khớp contract MAUI T09.2 (<c>CommuteEstimateDto</c> bên app, JSON camelCase).
/// </summary>
public sealed class CommuteEstimateDto
{
    public string ListingId { get; set; } = string.Empty;

    public string CampusId { get; set; } = CampusIds.Default;

    public string CampusName { get; set; } = string.Empty;

    public int MotorbikeMinutes { get; set; }

    public int BusMinutes { get; set; }

    public int WalkMinutes { get; set; }

    /// <summary>Quãng đường theo tuyến (km); khi fallback = khoảng cách đường chim bay.</summary>
    public double RouteDistanceKm { get; set; }

    /// <summary>true khi dịch vụ định tuyến không khả dụng và số liệu được ước tính từ đường chim bay (US09 AC3).</summary>
    public bool IsFallbackStraightLine { get; set; }

    public double StraightLineKm { get; set; }
}
