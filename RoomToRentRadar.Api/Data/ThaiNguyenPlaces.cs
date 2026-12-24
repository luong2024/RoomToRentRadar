using RoomToRentRadar.Shared.Dtos;

namespace RoomToRentRadar.Api.Data;

/// <summary>Một địa điểm cố định tại TP. Thái Nguyên.</summary>
public sealed record ThaiNguyenPlace(
    string Id,
    string Name,
    string? ShortName,
    string Category,
    string Address,
    double Latitude,
    double Longitude);

/// <summary>
/// US18 / T18.1 — 20 địa điểm Thái Nguyên cho bản đồ OSM: 9 trường đại học + 11 POI (siêu thị, chợ, quảng trường).
/// Tọa độ trường khớp <c>ThaiNguyenCampusCatalog</c> bên MAUI (T18.3); tọa độ POI là gần đúng, đủ cho hiển thị ghim.
/// </summary>
public static class ThaiNguyenPlaces
{
    public static IReadOnlyList<ThaiNguyenPlace> Campuses { get; } =
    [
        Campus(CampusIds.IctuMain, "ICTU", "ĐH CNTT & Truyền thông (ICTU)", "Đường Z115, Quyết Thắng", 21.5850, 105.8066),
        Campus(CampusIds.TnusMain, "TNUS", "ĐH Khoa học (TNUS)", "Tân Thịnh", 21.5889, 105.8068),
        Campus(CampusIds.TuebaMain, "TUEBA", "ĐH Kinh tế & QTKD (TUEBA)", "Đường 3/2, Tân Thịnh", 21.5877, 105.8141),
        Campus(CampusIds.TuafMain, "TUAF", "ĐH Nông Lâm (TUAF)", "Quyết Thắng", 21.5945, 105.8082),
        Campus(CampusIds.TnutMain, "TNUT", "ĐH Kỹ thuật Công nghiệp (TNUT)", "666 Đường 3/2, Tích Lương", 21.5536, 105.8473),
        Campus(CampusIds.TnueMain, "TNUE", "ĐH Sư phạm (TNUE)", "20 Lương Ngọc Quyến, Quang Trung", 21.5924, 105.8442),
        Campus(CampusIds.TumpMain, "TUMP", "ĐH Y - Dược (TUMP)", "284 Lương Ngọc Quyến, Quang Trung", 21.5946, 105.8403),
        Campus(CampusIds.SflMain, "SFL", "Trường Ngoại ngữ - ĐHTN (SFL)", "Quyết Thắng", 21.5914, 105.8086),
        Campus(CampusIds.IsTnuMain, "IS-TNU", "Khoa Quốc tế - ĐHTN (IS-TNU)", "Tân Thịnh", 21.5895, 105.8135)
    ];

    public static IReadOnlyList<ThaiNguyenPlace> Pois { get; } =
    [
        Poi("poi-go-thai-nguyen", "Siêu thị GO! Thái Nguyên", MapPlaceCategories.Supermarket, "Đường Phan Đình Phùng, Phan Đình Phùng", 21.5797, 105.8306),
        Poi("poi-winmart-vincom", "WinMart Vincom Plaza Thái Nguyên", MapPlaceCategories.Supermarket, "Đường Lương Ngọc Quyến, Hoàng Văn Thụ", 21.5940, 105.8425),
        Poi("poi-coopmart", "Co.opmart Thái Nguyên", MapPlaceCategories.Supermarket, "Đường Hoàng Văn Thụ, Hoàng Văn Thụ", 21.5869, 105.8355),
        Poi("poi-winmart-z115", "WinMart+ Z115 (gần ICTU)", MapPlaceCategories.Supermarket, "Đường Z115, Quyết Thắng", 21.5862, 105.8075),
        Poi("poi-cho-thai", "Chợ Thái (chợ trung tâm)", MapPlaceCategories.Market, "Đường Lương Ngọc Quyến, Đồng Quang", 21.5935, 105.8475),
        Poi("poi-cho-tuc-duyen", "Chợ Túc Duyên", MapPlaceCategories.Market, "Đường Túc Duyên, Túc Duyên", 21.5960, 105.8550),
        Poi("poi-cho-tan-thinh", "Chợ Tân Thịnh", MapPlaceCategories.Market, "Đường Z115, Tân Thịnh", 21.5835, 105.8148),
        Poi("poi-cho-z115", "Chợ Z115 (Quyết Thắng)", MapPlaceCategories.Market, "Đường Z115, Quyết Thắng", 21.5878, 105.8030),
        Poi("poi-quang-truong-vng", "Quảng trường Võ Nguyên Giáp", MapPlaceCategories.Square, "Đường Hoàng Văn Thụ, Trưng Vương", 21.5964, 105.8465),
        Poi("poi-ho-dieu-hoa", "Hồ điều hòa Xương Rồng", MapPlaceCategories.Square, "Đường Bắc Nam, Phan Đình Phùng", 21.5945, 105.8320),
        Poi("poi-quang-truong-dhtn", "Quảng trường Trung tâm ĐH Thái Nguyên", MapPlaceCategories.Square, "Đường 3/2, Tân Thịnh", 21.5889, 105.8144)
    ];

    public static IEnumerable<ThaiNguyenPlace> All => Campuses.Concat(Pois);

    private static ThaiNguyenPlace Campus(string id, string shortName, string name, string street, double lat, double lng) =>
        new(id, name, shortName, MapPlaceCategories.Campus, $"{street}, TP. Thái Nguyên", lat, lng);

    private static ThaiNguyenPlace Poi(string id, string name, string category, string street, double lat, double lng) =>
        new(id, name, null, category, $"{street}, TP. Thái Nguyên", lat, lng);
}
