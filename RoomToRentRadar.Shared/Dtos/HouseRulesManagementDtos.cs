namespace RoomToRentRadar.Shared.Dtos;

/// <summary>
/// Request cập nhật nội quy phòng trọ (US11 / T11.1).
/// </summary>
public sealed class UpdateHouseRulesRequestDto
{
    public string QuietHours { get; set; } = string.Empty;
    public string GuestPolicy { get; set; } = string.Empty;
    public string CookingRules { get; set; } = string.Empty;
    public string ParkingRules { get; set; } = string.Empty;
}

/// <summary>
/// Ảnh chụp một phiên bản nội quy đã lưu trong lịch sử (US11 AC3).
/// </summary>
public sealed class HouseRulesVersionSnapshotDto
{
    public int Version { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public string QuietHours { get; set; } = string.Empty;
    public string GuestPolicy { get; set; } = string.Empty;
    public string CookingRules { get; set; } = string.Empty;
    public string ParkingRules { get; set; } = string.Empty;
}

/// <summary>
/// Response trả về cho GET / PUT /api/v1/listings/{id}/house-rules (khớp HouseRulesResponseContract ở MAUI).
/// </summary>
public sealed class HouseRulesResponseDto
{
    public string ListingId { get; set; } = string.Empty;
    public int Version { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public string QuietHours { get; set; } = string.Empty;
    public string GuestPolicy { get; set; } = string.Empty;
    public string CookingRules { get; set; } = string.Empty;
    public string ParkingRules { get; set; } = string.Empty;
    public List<HouseRulesVersionSnapshotDto> History { get; set; } = [];
}
