using RoomToRentRadar.Api.Models;
using RoomToRentRadar.Shared.Dtos;

namespace RoomToRentRadar.Api.Data;

/// <summary>
/// US13 / T13.1 — dữ liệu mẫu 5 mức an ninh quanh ICTU / ĐH Thái Nguyên (lưới ô ~550 m, không chồng lấn).
/// Dữ liệu minh họa cho Sprint demo; sẽ thay bằng số liệu Phòng CTSV / công an phường khi có (Stakeholder #1).
/// </summary>
public static class SafetyZoneSeedData
{
    /// <summary>Nửa cạnh mỗi ô (độ) ≈ 260 m kinh độ / 280 m vĩ độ ở Thái Nguyên.</summary>
    public const double HalfCellDegrees = 0.0025;

    private const double Step = 0.0055;
    private const double IctuLng = 105.8066;
    private const double IctuLat = 21.5850;

    private static readonly DateTimeOffset SeedUpdatedAt = new(2026, 12, 12, 0, 0, 0, TimeSpan.FromHours(7));

    public static IReadOnlyList<SafetyZoneDocument> Create() =>
    [
        Cell("sz-ictu-gate", CampusIds.IctuMain, "Cổng chính ICTU – trục đường Z115", SafetyZoneTiers.High, 9.2, 0, 0,
            "Có bảo vệ trường 24/7 và camera cổng; đường rộng, đủ đèn. Phù hợp sinh viên năm nhất."),
        Cell("sz-ictu-west", CampusIds.IctuDorm, "Khu KTX & nhà công vụ ICTU", SafetyZoneTiers.High, 8.6, -1, 0,
            "Gần ký túc xá, có quản lý khu nội trú; ít người lạ ra vào sau 22h."),
        Cell("sz-ictu-east", CampusIds.IctuMain, "Dân cư dọc Z115 (phía Đông)", SafetyZoneTiers.Good, 7.8, 1, 0,
            "Đông hộ gia đình, hàng quán mở muộn; chú ý xe máy đông giờ tan học."),
        Cell("sz-ictu-north", CampusIds.IctuMain, "Khu dân cư phía Bắc ICTU", SafetyZoneTiers.Good, 7.5, 0, 1,
            "Khu dân cư ổn định, nhiều nhà trọ có cổng khóa vân tay."),
        Cell("sz-tnu-center", CampusIds.TnuCenter, "Khu Trung tâm ĐH Thái Nguyên", SafetyZoneTiers.Good, 7.2, 1, 1,
            "Gần trục đường lớn và trụ sở ĐH Thái Nguyên; lưu lượng xe cao, cẩn thận khi qua đường."),
        Cell("sz-ictu-northwest", CampusIds.IctuDorm, "Ngõ nhỏ phía Tây Bắc", SafetyZoneTiers.RiskLow, 6.0, -1, 1,
            "Yên tĩnh nhưng một số ngõ thiếu đèn chiếu sáng; nên về trước 23h."),
        Cell("sz-ictu-south", CampusIds.IctuMain, "Khu trọ phía Nam ICTU", SafetyZoneTiers.RiskLow, 5.8, 0, -1,
            "Mật độ phòng trọ cao, đã ghi nhận vài vụ mất xe đạp; nên chọn trọ có nhà để xe khóa."),
        Cell("sz-ictu-southwest", CampusIds.IctuDorm, "Khu ven đồi phía Tây Nam", SafetyZoneTiers.RiskMid, 4.5, -1, -1,
            "Đường dốc, vắng vào ban đêm; có phản ánh trộm vặt. Hạn chế đi một mình sau 22h."),
        Cell("sz-ictu-southeast", CampusIds.IctuMain, "Bãi đất trống & đường tắt phía Đông Nam", SafetyZoneTiers.RiskHigh, 3.0, 1, -1,
            "Nhiều sự cố mất cắp được sinh viên báo cáo; không có đèn đường. Không khuyến nghị thuê trọ."),
        Box("sz-tuaf-main", CampusIds.TuafMain, "Khu ĐH Nông Lâm Thái Nguyên", SafetyZoneTiers.Good, 7.6, IctuLng, 21.5960,
            "Khu học xá rộng, có bảo vệ; một số đoạn đường nội bộ tối vào ban đêm.")
    ];

    private static SafetyZoneDocument Cell(
        string id, string campusId, string name, string tier, double score, int column, int row, string note) =>
        Box(id, campusId, name, tier, score, IctuLng + column * Step, IctuLat + row * Step, note);

    private static SafetyZoneDocument Box(
        string id, string campusId, string name, string tier, double score, double lng, double lat, string note) => new()
    {
        Id = id,
        CampusId = campusId,
        Name = name,
        Tier = tier,
        SafetyScore = score,
        Note = note,
        UpdatedAt = SeedUpdatedAt,
        Ring =
        [
            [Round(lng - HalfCellDegrees), Round(lat - HalfCellDegrees)],
            [Round(lng + HalfCellDegrees), Round(lat - HalfCellDegrees)],
            [Round(lng + HalfCellDegrees), Round(lat + HalfCellDegrees)],
            [Round(lng - HalfCellDegrees), Round(lat + HalfCellDegrees)],
            [Round(lng - HalfCellDegrees), Round(lat - HalfCellDegrees)]
        ]
    };

    private static double Round(double value) => Math.Round(value, 6);
}
