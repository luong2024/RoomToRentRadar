namespace RoomToRentRadar.Api.Models;

/// <summary>
/// Lưu lịch sử các phiên bản nội quy cũ của một tin đăng (US11 / T11.1).
/// </summary>
public sealed class HouseRulesHistoryDocument
{
    public string ListingId { get; set; } = string.Empty;
    public List<HouseRulesDocument> Snapshots { get; set; } = [];
}
