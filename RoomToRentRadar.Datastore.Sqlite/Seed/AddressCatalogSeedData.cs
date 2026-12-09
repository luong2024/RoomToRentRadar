using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Datastore.Sqlite.Seed;

/// <summary>
/// BR-ADDR-01..04 / <c>docs/erd.md</c> §4.1b: the official Vietnam address catalog effective
/// 2025-07-01 (QĐ 19/2025/QĐ-TTg, NQ 202/2025/QH15, NQ 1683/NQ-UBTVQH15). This is read-only reference
/// data: 34 provinces, the 92 wards/communes of Thái Nguyên (code <c>19</c>), and 13 verified
/// Thái Nguyên streets/hamlets. Only province <c>19</c> is listing-supported (BR-ADDR-02).
/// </summary>
public static class AddressCatalogSeedData
{
    public const string CatalogVersion = "2025.07-QD19-v1";

    public static readonly DateOnly EffectiveDate = new(2025, 7, 1);

    public const string CatalogSource =
        "Quyết định 19/2025/QĐ-TTg; Nghị quyết 1683/NQ-UBTVQH15; Nghị quyết 202/2025/QH15";

    public static IReadOnlyList<AddressProvince> CreateProvinces() => new List<AddressProvince>(34)
    {
        new("01", "Thành phố Hà Nội", "Hà Nội", "CentrallyGovernedCity", isActive: true, isListingSupported: false, sortOrder: 1),
        new("04", "Tỉnh Cao Bằng", "Cao Bằng", "Province", isActive: true, isListingSupported: false, sortOrder: 2),
        new("08", "Tỉnh Tuyên Quang", "Tuyên Quang", "Province", isActive: true, isListingSupported: false, sortOrder: 3),
        new("11", "Tỉnh Điện Biên", "Điện Biên", "Province", isActive: true, isListingSupported: false, sortOrder: 4),
        new("12", "Tỉnh Lai Châu", "Lai Châu", "Province", isActive: true, isListingSupported: false, sortOrder: 5),
        new("14", "Tỉnh Sơn La", "Sơn La", "Province", isActive: true, isListingSupported: false, sortOrder: 6),
        new("15", "Tỉnh Lào Cai", "Lào Cai", "Province", isActive: true, isListingSupported: false, sortOrder: 7),
        new("19", "Tỉnh Thái Nguyên", "Thái Nguyên", "Province", isActive: true, isListingSupported: true, sortOrder: 8),
        new("20", "Tỉnh Lạng Sơn", "Lạng Sơn", "Province", isActive: true, isListingSupported: false, sortOrder: 9),
        new("22", "Tỉnh Quảng Ninh", "Quảng Ninh", "Province", isActive: true, isListingSupported: false, sortOrder: 10),
        new("24", "Tỉnh Bắc Ninh", "Bắc Ninh", "Province", isActive: true, isListingSupported: false, sortOrder: 11),
        new("25", "Tỉnh Phú Thọ", "Phú Thọ", "Province", isActive: true, isListingSupported: false, sortOrder: 12),
        new("31", "Thành phố Hải Phòng", "Hải Phòng", "CentrallyGovernedCity", isActive: true, isListingSupported: false, sortOrder: 13),
        new("33", "Tỉnh Hưng Yên", "Hưng Yên", "Province", isActive: true, isListingSupported: false, sortOrder: 14),
        new("37", "Tỉnh Ninh Bình", "Ninh Bình", "Province", isActive: true, isListingSupported: false, sortOrder: 15),
        new("38", "Tỉnh Thanh Hóa", "Thanh Hóa", "Province", isActive: true, isListingSupported: false, sortOrder: 16),
        new("40", "Tỉnh Nghệ An", "Nghệ An", "Province", isActive: true, isListingSupported: false, sortOrder: 17),
        new("42", "Tỉnh Hà Tĩnh", "Hà Tĩnh", "Province", isActive: true, isListingSupported: false, sortOrder: 18),
        new("44", "Tỉnh Quảng Trị", "Quảng Trị", "Province", isActive: true, isListingSupported: false, sortOrder: 19),
        new("46", "Thành phố Huế", "Huế", "CentrallyGovernedCity", isActive: true, isListingSupported: false, sortOrder: 20),
        new("48", "Thành phố Đà Nẵng", "Đà Nẵng", "CentrallyGovernedCity", isActive: true, isListingSupported: false, sortOrder: 21),
        new("51", "Tỉnh Quảng Ngãi", "Quảng Ngãi", "Province", isActive: true, isListingSupported: false, sortOrder: 22),
        new("52", "Tỉnh Gia Lai", "Gia Lai", "Province", isActive: true, isListingSupported: false, sortOrder: 23),
        new("56", "Tỉnh Khánh Hòa", "Khánh Hòa", "Province", isActive: true, isListingSupported: false, sortOrder: 24),
        new("66", "Tỉnh Đắk Lắk", "Đắk Lắk", "Province", isActive: true, isListingSupported: false, sortOrder: 25),
        new("68", "Tỉnh Lâm Đồng", "Lâm Đồng", "Province", isActive: true, isListingSupported: false, sortOrder: 26),
        new("75", "Tỉnh Đồng Nai", "Đồng Nai", "Province", isActive: true, isListingSupported: false, sortOrder: 27),
        new("79", "Thành phố Hồ Chí Minh", "Hồ Chí Minh", "CentrallyGovernedCity", isActive: true, isListingSupported: false, sortOrder: 28),
        new("80", "Tỉnh Tây Ninh", "Tây Ninh", "Province", isActive: true, isListingSupported: false, sortOrder: 29),
        new("82", "Tỉnh Đồng Tháp", "Đồng Tháp", "Province", isActive: true, isListingSupported: false, sortOrder: 30),
        new("86", "Tỉnh Vĩnh Long", "Vĩnh Long", "Province", isActive: true, isListingSupported: false, sortOrder: 31),
        new("91", "Tỉnh An Giang", "An Giang", "Province", isActive: true, isListingSupported: false, sortOrder: 32),
        new("92", "Thành phố Cần Thơ", "Cần Thơ", "CentrallyGovernedCity", isActive: true, isListingSupported: false, sortOrder: 33),
        new("96", "Tỉnh Cà Mau", "Cà Mau", "Province", isActive: true, isListingSupported: false, sortOrder: 34)
    };

    public static IReadOnlyList<AddressWard> CreateWards() => new List<AddressWard>(92)
    {
        new("01840", "19", "Phường Đức Xuân", "Ward", isActive: true, sortOrder: 1),
        new("01843", "19", "Phường Bắc Kạn", "Ward", isActive: true, sortOrder: 2),
        new("01849", "19", "Xã Phong Quang", "Commune", isActive: true, sortOrder: 3),
        new("01864", "19", "Xã Bằng Thành", "Commune", isActive: true, sortOrder: 4),
        new("01879", "19", "Xã Cao Minh", "Commune", isActive: true, sortOrder: 5),
        new("01882", "19", "Xã Nghiên Loan", "Commune", isActive: true, sortOrder: 6),
        new("01894", "19", "Xã Phúc Lộc", "Commune", isActive: true, sortOrder: 7),
        new("01906", "19", "Xã Ba Bể", "Commune", isActive: true, sortOrder: 8),
        new("01912", "19", "Xã Chợ Rã", "Commune", isActive: true, sortOrder: 9),
        new("01921", "19", "Xã Thượng Minh", "Commune", isActive: true, sortOrder: 10),
        new("01933", "19", "Xã Đồng Phúc", "Commune", isActive: true, sortOrder: 11),
        new("01936", "19", "Xã Nà Phặc", "Commune", isActive: true, sortOrder: 12),
        new("01942", "19", "Xã Bằng Vân", "Commune", isActive: true, sortOrder: 13),
        new("01954", "19", "Xã Ngân Sơn", "Commune", isActive: true, sortOrder: 14),
        new("01957", "19", "Xã Thượng Quan", "Commune", isActive: true, sortOrder: 15),
        new("01960", "19", "Xã Hiệp Lực", "Commune", isActive: true, sortOrder: 16),
        new("01969", "19", "Xã Phủ Thông", "Commune", isActive: true, sortOrder: 17),
        new("01981", "19", "Xã Vĩnh Thông", "Commune", isActive: true, sortOrder: 18),
        new("02008", "19", "Xã Cẩm Giàng", "Commune", isActive: true, sortOrder: 19),
        new("02014", "19", "Xã Bạch Thông", "Commune", isActive: true, sortOrder: 20),
        new("02020", "19", "Xã Chợ Đồn", "Commune", isActive: true, sortOrder: 21),
        new("02026", "19", "Xã Nam Cường", "Commune", isActive: true, sortOrder: 22),
        new("02038", "19", "Xã Quảng Bạch", "Commune", isActive: true, sortOrder: 23),
        new("02044", "19", "Xã Yên Thịnh", "Commune", isActive: true, sortOrder: 24),
        new("02071", "19", "Xã Nghĩa Tá", "Commune", isActive: true, sortOrder: 25),
        new("02083", "19", "Xã Yên Phong", "Commune", isActive: true, sortOrder: 26),
        new("02086", "19", "Xã Chợ Mới", "Commune", isActive: true, sortOrder: 27),
        new("02101", "19", "Xã Thanh Mai", "Commune", isActive: true, sortOrder: 28),
        new("02104", "19", "Xã Tân Kỳ", "Commune", isActive: true, sortOrder: 29),
        new("02107", "19", "Xã Thanh Thịnh", "Commune", isActive: true, sortOrder: 30),
        new("02116", "19", "Xã Yên Bình", "Commune", isActive: true, sortOrder: 31),
        new("02143", "19", "Xã Văn Lang", "Commune", isActive: true, sortOrder: 32),
        new("02152", "19", "Xã Cường Lợi", "Commune", isActive: true, sortOrder: 33),
        new("02155", "19", "Xã Na Rì", "Commune", isActive: true, sortOrder: 34),
        new("02176", "19", "Xã Trần Phú", "Commune", isActive: true, sortOrder: 35),
        new("02185", "19", "Xã Côn Minh", "Commune", isActive: true, sortOrder: 36),
        new("02191", "19", "Xã Xuân Dương", "Commune", isActive: true, sortOrder: 37),
        new("05443", "19", "Phường Phan Đình Phùng", "Ward", isActive: true, sortOrder: 38),
        new("05455", "19", "Phường Quyết Thắng", "Ward", isActive: true, sortOrder: 39),
        new("05467", "19", "Phường Gia Sàng", "Ward", isActive: true, sortOrder: 40),
        new("05482", "19", "Phường Quan Triều", "Ward", isActive: true, sortOrder: 41),
        new("05488", "19", "Xã Đại Phúc", "Commune", isActive: true, sortOrder: 42),
        new("05500", "19", "Phường Tích Lương", "Ward", isActive: true, sortOrder: 43),
        new("05503", "19", "Xã Tân Cương", "Commune", isActive: true, sortOrder: 44),
        new("05518", "19", "Phường Sông Công", "Ward", isActive: true, sortOrder: 45),
        new("05528", "19", "Phường Bách Quang", "Ward", isActive: true, sortOrder: 46),
        new("05533", "19", "Phường Bá Xuyên", "Ward", isActive: true, sortOrder: 47),
        new("05542", "19", "Xã Lam Vỹ", "Commune", isActive: true, sortOrder: 48),
        new("05551", "19", "Xã Kim Phượng", "Commune", isActive: true, sortOrder: 49),
        new("05563", "19", "Xã Phượng Tiến", "Commune", isActive: true, sortOrder: 50),
        new("05569", "19", "Xã Định Hóa", "Commune", isActive: true, sortOrder: 51),
        new("05581", "19", "Xã Trung Hội", "Commune", isActive: true, sortOrder: 52),
        new("05587", "19", "Xã Bình Yên", "Commune", isActive: true, sortOrder: 53),
        new("05602", "19", "Xã Phú Đình", "Commune", isActive: true, sortOrder: 54),
        new("05605", "19", "Xã Bình Thành", "Commune", isActive: true, sortOrder: 55),
        new("05611", "19", "Xã Phú Lương", "Commune", isActive: true, sortOrder: 56),
        new("05620", "19", "Xã Yên Trạch", "Commune", isActive: true, sortOrder: 57),
        new("05632", "19", "Xã Hợp Thành", "Commune", isActive: true, sortOrder: 58),
        new("05641", "19", "Xã Vô Tranh", "Commune", isActive: true, sortOrder: 59),
        new("05662", "19", "Xã Trại Cau", "Commune", isActive: true, sortOrder: 60),
        new("05665", "19", "Xã Văn Lăng", "Commune", isActive: true, sortOrder: 61),
        new("05674", "19", "Xã Quang Sơn", "Commune", isActive: true, sortOrder: 62),
        new("05680", "19", "Xã Văn Hán", "Commune", isActive: true, sortOrder: 63),
        new("05692", "19", "Xã Đồng Hỷ", "Commune", isActive: true, sortOrder: 64),
        new("05707", "19", "Xã Nam Hòa", "Commune", isActive: true, sortOrder: 65),
        new("05710", "19", "Phường Linh Sơn", "Ward", isActive: true, sortOrder: 66),
        new("05716", "19", "Xã Võ Nhai", "Commune", isActive: true, sortOrder: 67),
        new("05719", "19", "Xã Sảng Mộc", "Commune", isActive: true, sortOrder: 68),
        new("05722", "19", "Xã Nghinh Tường", "Commune", isActive: true, sortOrder: 69),
        new("05725", "19", "Xã Thần Sa", "Commune", isActive: true, sortOrder: 70),
        new("05740", "19", "Xã La Hiên", "Commune", isActive: true, sortOrder: 71),
        new("05746", "19", "Xã Tràng Xá", "Commune", isActive: true, sortOrder: 72),
        new("05755", "19", "Xã Dân Tiến", "Commune", isActive: true, sortOrder: 73),
        new("05773", "19", "Xã Phú Xuyên", "Commune", isActive: true, sortOrder: 74),
        new("05776", "19", "Xã Đức Lương", "Commune", isActive: true, sortOrder: 75),
        new("05788", "19", "Xã Phú Lạc", "Commune", isActive: true, sortOrder: 76),
        new("05800", "19", "Xã Phú Thịnh", "Commune", isActive: true, sortOrder: 77),
        new("05809", "19", "Xã An Khánh", "Commune", isActive: true, sortOrder: 78),
        new("05818", "19", "Xã La Bằng", "Commune", isActive: true, sortOrder: 79),
        new("05830", "19", "Xã Đại Từ", "Commune", isActive: true, sortOrder: 80),
        new("05845", "19", "Xã Vạn Phú", "Commune", isActive: true, sortOrder: 81),
        new("05851", "19", "Xã Quân Chu", "Commune", isActive: true, sortOrder: 82),
        new("05857", "19", "Phường Phúc Thuận", "Ward", isActive: true, sortOrder: 83),
        new("05860", "19", "Phường Phổ Yên", "Ward", isActive: true, sortOrder: 84),
        new("05881", "19", "Xã Thành Công", "Commune", isActive: true, sortOrder: 85),
        new("05890", "19", "Phường Vạn Xuân", "Ward", isActive: true, sortOrder: 86),
        new("05899", "19", "Phường Trung Thành", "Ward", isActive: true, sortOrder: 87),
        new("05908", "19", "Xã Phú Bình", "Commune", isActive: true, sortOrder: 88),
        new("05917", "19", "Xã Tân Khánh", "Commune", isActive: true, sortOrder: 89),
        new("05923", "19", "Xã Tân Thành", "Commune", isActive: true, sortOrder: 90),
        new("05941", "19", "Xã Điềm Thụy", "Commune", isActive: true, sortOrder: 91),
        new("05953", "19", "Xã Kha Sơn", "Commune", isActive: true, sortOrder: 92)
    };

    /// <summary>13 verified Thái Nguyên streets/hamlets; <c>Id</c> is a deterministic system slug.</summary>
    public static IReadOnlyList<AddressHamlet> CreateHamlets() => new List<AddressHamlet>(13)
    {
        new("05455-STR-Z115", "05455", "Đường Z115", AddressSubdivisionKind.Street, isActive: true, sortOrder: 1),
        new("05455-STR-THINH-DAN", "05455", "Đường Thịnh Đán", AddressSubdivisionKind.Street, isActive: true, sortOrder: 2),
        new("05455-HAM-QUYET-THANG", "05455", "Khu dân cư Quyết Thắng", AddressSubdivisionKind.Hamlet, isActive: true, sortOrder: 3),
        new("05443-STR-LUONG-NGOC-QUYEN", "05443", "Đường Lương Ngọc Quyến", AddressSubdivisionKind.Street, isActive: true, sortOrder: 4),
        new("05443-STR-QUANG-TRUNG", "05443", "Đường Quang Trung", AddressSubdivisionKind.Street, isActive: true, sortOrder: 5),
        new("05443-STR-HOANG-VAN-THU", "05443", "Đường Hoàng Văn Thụ", AddressSubdivisionKind.Street, isActive: true, sortOrder: 6),
        new("05443-STR-BAC-KAN", "05443", "Đường Bắc Kạn", AddressSubdivisionKind.Street, isActive: true, sortOrder: 7),
        new("05443-STR-MINH-CAU", "05443", "Đường Minh Cầu", AddressSubdivisionKind.Street, isActive: true, sortOrder: 8),
        new("05443-STR-PHAN-DINH-PHUNG", "05443", "Đường Phan Đình Phùng", AddressSubdivisionKind.Street, isActive: true, sortOrder: 9),
        new("05443-STR-DOI-CAN", "05443", "Đường Đội Cấn", AddressSubdivisionKind.Street, isActive: true, sortOrder: 10),
        new("05443-STR-TAN-THINH", "05443", "Đường Tân Thịnh", AddressSubdivisionKind.Street, isActive: true, sortOrder: 11),
        new("05500-STR-3-2", "05500", "Đường 3/2", AddressSubdivisionKind.Street, isActive: true, sortOrder: 12),
        new("05500-STR-CACH-MANG-THANG-8", "05500", "Đường Cách Mạng Tháng 8", AddressSubdivisionKind.Street, isActive: true, sortOrder: 13)
    };

    /// <summary>
    /// BR-ADDR-04: only verified 1-1 legacy (District, Ward) pairs are mapped. Unresolved pairs such as
    /// <c>Gia Sàng</c>, <c>Cam Giá</c>, or <c>Huyện Đồng Hỷ/Chợ Mới</c> intentionally stay absent.
    /// </summary>
    private static readonly Dictionary<(string District, string Ward), (string ProvinceId, string WardId)>
        LegacyWardMap = new(new OrdinalTupleComparer())
        {
            [("TP. Thái Nguyên", "Phan Đình Phùng")] = ("19", "05443"),
            [("TP. Thái Nguyên", "Đồng Quang")] = ("19", "05443"),
            [("TP. Thái Nguyên", "Quang Trung")] = ("19", "05443"),
            [("TP. Thái Nguyên", "Hoàng Văn Thụ")] = ("19", "05443"),
            [("TP. Thái Nguyên", "Trưng Vương")] = ("19", "05443"),
            [("TP. Thái Nguyên", "Tân Thịnh")] = ("19", "05443"),
            [("TP. Thái Nguyên", "Túc Duyên")] = ("19", "05443"),
            [("TP. Thái Nguyên", "Quyết Thắng")] = ("19", "05455"),
            [("TP. Thái Nguyên", "Thịnh Đán")] = ("19", "05455"),
            [("TP. Thái Nguyên", "Phúc Hà")] = ("19", "05455"),
            [("TP. Thái Nguyên", "Tích Lương")] = ("19", "05500"),
            [("TP. Thái Nguyên", "Trung Thành")] = ("19", "05500"),
            [("TP. Thái Nguyên", "Phú Xá")] = ("19", "05500"),
            [("TP. Thái Nguyên", "Tân Thành")] = ("19", "05500"),
            [("TP. Thái Nguyên", "Tân Lập")] = ("19", "05500")
        };

    public static bool TryResolveLegacyWard(
        string? district,
        string? ward,
        out string provinceId,
        out string wardId)
    {
        var key = (district?.Trim() ?? string.Empty, ward?.Trim() ?? string.Empty);
        if (LegacyWardMap.TryGetValue(key, out var resolved))
        {
            provinceId = resolved.ProvinceId;
            wardId = resolved.WardId;
            return true;
        }

        provinceId = string.Empty;
        wardId = string.Empty;
        return false;
    }

    private sealed class OrdinalTupleComparer : IEqualityComparer<(string District, string Ward)>
    {
        public bool Equals((string District, string Ward) x, (string District, string Ward) y) =>
            StringComparer.Ordinal.Equals(x.District, y.District) &&
            StringComparer.Ordinal.Equals(x.Ward, y.Ward);

        public int GetHashCode((string District, string Ward) obj) =>
            HashCode.Combine(
                StringComparer.Ordinal.GetHashCode(obj.District),
                StringComparer.Ordinal.GetHashCode(obj.Ward));
    }
}
