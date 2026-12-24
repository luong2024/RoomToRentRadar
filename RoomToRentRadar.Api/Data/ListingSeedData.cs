using RoomToRentRadar.Api.Models;
using RoomToRentRadar.Api.Services.Landlord;
using RoomToRentRadar.Shared.Dtos;

namespace RoomToRentRadar.Api.Data;

public static class ListingSeedData
{
    public static IReadOnlyList<ListingDocument> Create()
    {
        var rules = new HouseRulesDocument
        {
            Version = 2,
            UpdatedAt = DateTimeOffset.Parse("2026-11-23T08:00:00Z"),
            QuietHours = "23:00 - 05:30",
            GuestPolicy = "Khách về trước 22:30, qua đêm báo trước chủ nhà",
            CookingRules = "Được nấu ăn bằng bếp từ, không dùng bếp gas mini",
            ParkingRules = "Để xe đúng vạch tầng 1, khóa cổ xe"
        };

        var rooms = new List<ListingDocument>
        {
            new()
            {
                Id = "room-2026-001",
                CampusId = "ictu-main",
                Title = "Studio Ban Công Thoáng Mát Cách Cổng Chính ICTU 400m",
                Description = "Phòng mới xây, an ninh vân tay, giờ giấc tự do, gần cổng Z115.",
                Status = "Available",
                IsVerified = true,
                Rent = 1_800_000m,
                Deposit = 1_800_000m,
                Area = 22.5,
                RoomType = "Studio",
                Address = "Ngõ 112 Đường Z115, Quyết Thắng, TP. Thái Nguyên",
                DistanceMeters = 400,
                Location = new GeoJsonPoint { Coordinates = [105.8066, 21.5850] },
                Amenities = ["Wifi", "WaterHeater", "AirConditioner", "PrivateWC", "FingerprintLock", "Balcony"],
                SecurityScore = 4.5,
                Photos =
                [
                    new PhotoDocument { Url = "https://cdn.example/p1.jpg", Is360 = false, Order = 1 },
                    new PhotoDocument { Url = "https://cdn.example/p360.jpg", Is360 = true, Order = 2 }
                ],
                HouseRules = rules,
                Landlord = new LandlordDocument { Id = "usr-landlord-09", Name = "Cô Nguyễn Thị Lan", Phone = "0987654321" },
                UpdatedAt = DateTimeOffset.Parse("2026-11-23T09:00:00Z")
            },
            new()
            {
                Id = "room-2026-002",
                CampusId = "ictu-main",
                Title = "Studio Full Nội Thất Cổng Phụ ICTU",
                Description = "Phòng sạch sẽ, full nội thất, phù hợp sinh viên năm nhất.",
                Status = "Available",
                IsVerified = true,
                Rent = 1_900_000m,
                Deposit = 1_900_000m,
                Area = 20,
                RoomType = "Studio",
                Address = "Ngõ 68 Đường Z115, Tân Thịnh, TP. Thái Nguyên",
                DistanceMeters = 520,
                Location = new GeoJsonPoint { Coordinates = [105.8080, 21.5865] },
                Amenities = ["Wifi", "AirConditioner", "PrivateWC"],
                SecurityScore = 4.0,
                Photos = [new PhotoDocument { Url = "https://cdn.example/p2.jpg", Is360 = false, Order = 1 }],
                HouseRules = rules,
                Landlord = new LandlordDocument { Id = "usr-landlord-10", Name = "Anh Minh", Phone = "0912345678" },
                UpdatedAt = DateTimeOffset.Parse("2026-11-22T10:00:00Z")
            },
            new()
            {
                Id = "room-2026-003",
                CampusId = "ictu-main",
                Title = "Phòng Khép Kín Gác Xép Gỗ Thoáng Mát",
                Description = "Khép kín, gác xép gỗ, có chỗ để xe máy.",
                Status = "Available",
                IsVerified = true,
                Rent = 1_650_000m,
                Deposit = 1_650_000m,
                Area = 24,
                RoomType = "Khép kín",
                Address = "Khu tập thể ĐH CNTT&TT, Quyết Thắng, TP. Thái Nguyên",
                DistanceMeters = 350,
                Location = new GeoJsonPoint { Coordinates = [105.8050, 21.5840] },
                Amenities = ["Wifi", "WaterHeater", "Parking"],
                SecurityScore = 3.8,
                Photos = [new PhotoDocument { Url = "https://cdn.example/p3.jpg", Is360 = false, Order = 1 }],
                HouseRules = rules,
                Landlord = new LandlordDocument { Id = "usr-landlord-11", Name = "Chị Hoa", Phone = "0909123456" },
                UpdatedAt = DateTimeOffset.Parse("2026-11-21T08:00:00Z")
            },
            new()
            {
                Id = "room-2026-004",
                CampusId = "ictu-main",
                Title = "Studio đã thuê — mẫu unavailable (US02 AC3)",
                Description = "Phòng đã có người thuê; dùng để test unavailable + similarRooms.",
                Status = "Rented",
                IsVerified = true,
                Rent = 1_750_000m,
                Deposit = 1_750_000m,
                Area = 21,
                RoomType = "Studio",
                Address = "Ngõ Z115, Quyết Thắng, TP. Thái Nguyên",
                DistanceMeters = 450,
                Location = new GeoJsonPoint { Coordinates = [105.8070, 21.5855] },
                Amenities = ["Wifi", "WaterHeater", "AirConditioner", "PrivateWC"],
                SecurityScore = 4.2,
                Photos = [new PhotoDocument { Url = "https://cdn.example/p4.jpg", Is360 = false, Order = 1 }],
                HouseRules = rules,
                Landlord = new LandlordDocument { Id = "usr-landlord-09", Name = "Cô Nguyễn Thị Lan", Phone = "0987654321" },
                UpdatedAt = DateTimeOffset.Parse("2026-11-20T12:00:00Z")
            },
            new()
            {
                Id = "room-2026-005",
                CampusId = "ictu-main",
                Title = "Studio cao cấp gần cổng chính ICTU",
                Description = "Full nội thất, ban công rộng.",
                Status = "Available",
                IsVerified = true,
                Rent = 2_500_000m,
                Deposit = 2_500_000m,
                Area = 30,
                RoomType = "Studio",
                Address = "Cổng chính ICTU, Quyết Thắng, TP. Thái Nguyên",
                DistanceMeters = 180,
                Location = new GeoJsonPoint { Coordinates = [105.8060, 21.5845] },
                Amenities = ["Wifi", "WaterHeater", "AirConditioner", "PrivateWC", "Balcony"],
                SecurityScore = 4.7,
                Photos = [new PhotoDocument { Url = "https://cdn.example/p5.jpg", Is360 = false, Order = 1 }],
                HouseRules = rules,
                Landlord = new LandlordDocument { Id = "usr-landlord-12", Name = "Chú Hùng", Phone = "0933456789" },
                UpdatedAt = DateTimeOffset.Parse("2026-11-19T09:00:00Z")
            },
            new()
            {
                Id = "room-2026-006",
                CampusId = "ictu-main",
                Title = "Phòng mới đăng chờ duyệt gần ngã ba Z115",
                Description = "Phòng mới sơn sửa, đầy đủ nóng lạnh, điều hòa, đang chờ kiểm duyệt (US08 T08.3).",
                Status = "PendingReview",
                IsVerified = false,
                ModerationStatus = "PendingReview",
                Rent = 1_850_000m,
                Deposit = 1_850_000m,
                Area = 21,
                RoomType = "Studio",
                Address = "Ngõ 45 Đường Z115, Quyết Thắng, TP. Thái Nguyên",
                DistanceMeters = 480,
                Location = new GeoJsonPoint { Coordinates = [105.8072, 21.5858] },
                Amenities = ["Wifi", "WaterHeater", "AirConditioner", "PrivateWC"],
                SecurityScore = 4.1,
                Photos =
                [
                    new PhotoDocument { Url = "https://cdn.example/p6-1.jpg", Is360 = false, Order = 1 },
                    new PhotoDocument { Url = "https://cdn.example/p6-2.jpg", Is360 = false, Order = 2 },
                    new PhotoDocument { Url = "https://cdn.example/p6-3.jpg", Is360 = false, Order = 3 }
                ],
                HouseRules = rules,
                Landlord = new LandlordDocument { Id = "usr-landlord-09", Name = "Cô Nguyễn Thị Lan", Phone = "0987654321" },
                UpdatedAt = DateTimeOffset.Parse("2026-11-24T10:00:00Z")
            },
            new()
            {
                Id = "room-2026-007",
                CampusId = "ictu-main",
                Title = "Phòng trọ khu Tân Thịnh (bị từ chối kiểm duyệt)",
                Description = "Mẫu tin đăng bị từ chối do ảnh mờ, cần chủ trọ cập nhật lại (US08 T08.3).",
                Status = "Rejected",
                IsVerified = false,
                ModerationStatus = "Rejected",
                Rent = 1_500_000m,
                Deposit = 1_500_000m,
                Area = 18,
                RoomType = "Khép kín",
                Address = "Tổ 7, Tân Thịnh, TP. Thái Nguyên",
                DistanceMeters = 900,
                Location = new GeoJsonPoint { Coordinates = [105.8095, 21.5872] },
                Amenities = ["Wifi", "WaterHeater"],
                SecurityScore = 3.5,
                Photos =
                [
                    new PhotoDocument { Url = "https://cdn.example/p7-1.jpg", Is360 = false, Order = 1 },
                    new PhotoDocument { Url = "https://cdn.example/p7-2.jpg", Is360 = false, Order = 2 },
                    new PhotoDocument { Url = "https://cdn.example/p7-3.jpg", Is360 = false, Order = 3 }
                ],
                HouseRules = rules,
                Landlord = new LandlordDocument { Id = "usr-landlord-10", Name = "Anh Minh", Phone = "0912345678" },
                UpdatedAt = DateTimeOffset.Parse("2026-11-24T08:30:00Z")
            }
        };

        rooms.AddRange(rooms.Take(5).Select((room, index) => CloneWithId(room, $"room-ictu-{(index + 1):000}")));
        rooms.AddRange(CreateMultiCampusRooms(rules));
        return rooms;
    }

    /// <summary>
    /// US18 / T18.1 — mỗi trường còn lại (ngoài ICTU) trong 9 trường Thái Nguyên có 1 phòng công khai,
    /// để CampusPicker (T18.3) chọn trường nào cũng có dữ liệu thật. Địa chỉ nhắc tới POI gần đó cho các chip
    /// "Gần siêu thị / Gần chợ / Gần quảng trường".
    /// </summary>
    private static IEnumerable<ListingDocument> CreateMultiCampusRooms(HouseRulesDocument rules)
    {
        var seeds = new (string CampusId, string Slug, string Title, string RoomType, decimal Rent, double Area,
            string Address, double LatOffset, double LngOffset, string[] Amenities)[]
        {
            (CampusIds.TnusMain, "tnus", "Phòng khép kín gần ĐH Khoa học (TNUS)", "Khép kín", 1_600_000m, 20,
                "Ngõ 15 Tân Thịnh, gần chợ Tân Thịnh, TP. Thái Nguyên", 0.0018, -0.0012, ["Wifi", "WaterHeater", "PrivateWC"]),
            (CampusIds.TuebaMain, "tueba", "Studio mới gần ĐH Kinh tế (TUEBA)", "Studio", 2_100_000m, 25,
                "Đường 3/2, gần quảng trường trung tâm ĐH Thái Nguyên, TP. Thái Nguyên", -0.0015, 0.0010,
                ["Wifi", "WaterHeater", "AirConditioner", "PrivateWC"]),
            (CampusIds.TuafMain, "tuaf", "Phòng gác lửng cạnh ĐH Nông Lâm (TUAF)", "Gác lửng", 1_400_000m, 22,
                "Tổ 3 Quyết Thắng, gần chợ Z115, TP. Thái Nguyên", 0.0016, 0.0009, ["Wifi", "Parking"]),
            (CampusIds.TnutMain, "tnut", "Studio ban công gần ĐH Kỹ thuật Công nghiệp (TNUT)", "Studio", 1_900_000m, 24,
                "Đường 3/2 Tích Lương, gần siêu thị mini, TP. Thái Nguyên", 0.0020, -0.0015,
                ["Wifi", "WaterHeater", "AirConditioner", "Balcony"]),
            (CampusIds.TnueMain, "tnue", "Phòng khép kín gần ĐH Sư phạm (TNUE)", "Khép kín", 1_700_000m, 19,
                "Ngõ 40 Lương Ngọc Quyến, gần chợ Thái, TP. Thái Nguyên", -0.0012, 0.0016, ["Wifi", "WaterHeater", "PrivateWC"]),
            (CampusIds.TumpMain, "tump", "Chung cư mini gần ĐH Y - Dược (TUMP)", "Chung cư mini", 2_400_000m, 28,
                "Lương Ngọc Quyến, gần WinMart Vincom, TP. Thái Nguyên", 0.0014, -0.0010,
                ["Wifi", "WaterHeater", "AirConditioner", "PrivateWC", "FingerprintLock"]),
            (CampusIds.SflMain, "sfl", "Phòng trọ yên tĩnh gần Trường Ngoại ngữ (SFL)", "Khép kín", 1_500_000m, 18,
                "Quyết Thắng, gần WinMart+ Z115 (siêu thị), TP. Thái Nguyên", -0.0016, -0.0008, ["Wifi", "WaterHeater"]),
            (CampusIds.IsTnuMain, "is-tnu", "Studio full nội thất gần Khoa Quốc tế (IS-TNU)", "Studio", 2_200_000m, 26,
                "Tân Thịnh, gần hồ điều hòa và quảng trường trung tâm, TP. Thái Nguyên", 0.0013, 0.0014,
                ["Wifi", "WaterHeater", "AirConditioner", "PrivateWC", "Balcony"])
        };

        var updatedAt = DateTimeOffset.Parse("2026-12-20T08:00:00Z");
        return seeds.Select((s, index) =>
        {
            var campus = CampusLocations.Get(s.CampusId);
            double[] point = [Math.Round(campus[0] + s.LngOffset, 4), Math.Round(campus[1] + s.LatOffset, 4)];
            return new ListingDocument
            {
                Id = $"room-tn-{s.Slug}-001",
                CampusId = s.CampusId,
                Title = s.Title,
                Description = "Phòng đã xác minh, còn trống, gần trường (dữ liệu mẫu đa cơ sở US18).",
                Status = "Available",
                IsVerified = true,
                Rent = s.Rent,
                Deposit = s.Rent,
                Area = s.Area,
                RoomType = s.RoomType,
                Address = s.Address,
                DistanceMeters = Math.Round(CampusLocations.DistanceFromCampusMeters(s.CampusId, point)),
                Location = new GeoJsonPoint { Coordinates = point },
                Amenities = [.. s.Amenities],
                SecurityScore = 4.0,
                Photos = [new PhotoDocument { Url = $"https://cdn.example/tn-{s.Slug}.jpg", Is360 = false, Order = 1 }],
                HouseRules = rules,
                Landlord = new LandlordDocument
                {
                    Id = $"usr-landlord-tn-{index + 1:00}",
                    Name = "Chủ trọ mẫu Thái Nguyên",
                    Phone = $"09880000{index:00}"
                },
                UpdatedAt = updatedAt
            };
        });
    }

    private static ListingDocument CloneWithId(ListingDocument source, string id) => new()
    {
        Id = id,
        CampusId = source.CampusId,
        Title = source.Title,
        Description = source.Description,
        Status = source.Status,
        IsVerified = source.IsVerified,
        ModerationStatus = source.ModerationStatus,
        Rent = source.Rent,
        Deposit = source.Deposit,
        Area = source.Area,
        RoomType = source.RoomType,
        Address = source.Address,
        DistanceMeters = source.DistanceMeters,
        Location = new GeoJsonPoint
        {
            Type = source.Location.Type,
            Coordinates = [.. source.Location.Coordinates]
        },
        Amenities = [.. source.Amenities],
        SecurityScore = source.SecurityScore,
        Photos = source.Photos
            .Select(p => new PhotoDocument { Url = p.Url, Is360 = p.Is360, Order = p.Order })
            .ToList(),
        HouseRules = new HouseRulesDocument
        {
            Version = source.HouseRules.Version,
            UpdatedAt = source.HouseRules.UpdatedAt,
            QuietHours = source.HouseRules.QuietHours,
            GuestPolicy = source.HouseRules.GuestPolicy,
            CookingRules = source.HouseRules.CookingRules,
            ParkingRules = source.HouseRules.ParkingRules
        },
        Landlord = new LandlordDocument
        {
            Id = source.Landlord.Id,
            Name = source.Landlord.Name,
            Phone = source.Landlord.Phone
        },
        UpdatedAt = source.UpdatedAt
    };
}
