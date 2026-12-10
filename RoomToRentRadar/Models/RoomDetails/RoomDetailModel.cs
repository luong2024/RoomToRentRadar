using System.Globalization;
using RoomToRentRadar.Core.Localization;

namespace RoomToRentRadar.Models.RoomDetails;

public class RoomDetailModel
{
    public string Id { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string? UnitLabel { get; set; }
    public string Description { get; set; } = string.Empty;
    public decimal Price { get; set; }
    public decimal? Deposit { get; set; }
    public double AreaSquareMeters { get; set; }
    public string RoomType { get; set; } = "Private room";
    public string Address { get; set; } = string.Empty;
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public ListingStatus Status { get; set; } = ListingStatus.Available;
    public DateTime? LastUpdated { get; set; }

    public bool IsVerified { get; set; } = true;
    public bool IsAvailable { get; set; } = true;
    public string? UnavailableMessage { get; set; }

    // Các thông số phòng
    public int? SittingRooms { get; set; }
    public int? Bedrooms { get; set; }
    public int? Bathrooms { get; set; }
    public int? Kitchens { get; set; }

    // Đánh giá sao
    public double? Rating { get; set; }
    public int? ReviewCount { get; set; }

    // Thông tin chủ trọ
    public string LandlordName { get; set; } = "Landlord information unavailable";
    public string? LandlordPhone { get; set; }
    public string? LandlordEmail { get; set; }
    public string? LandlordAvatar { get; set; }

    public List<string> ImageUrls { get; set; } = [];
    public bool HasImages => ImageUrls.Count > 0;
    public bool HasBedrooms => Bedrooms.HasValue;
    public bool HasBathrooms => Bathrooms.HasValue;
    public bool HasLastUpdated => LastUpdated.HasValue;
    public List<RoomAmenityModel> Amenities { get; set; } = [];
    public List<string> HouseRules { get; set; } = [];
    public RoomHouseRulesModel? StructuredHouseRules { get; set; }
    public List<SimilarRoomModel> SimilarRooms { get; set; } = [];
    public int? AvailableRoomCount { get; set; }
    public int? MaxOccupants { get; set; }
    public string? AvailableFrom { get; set; }
    public RentalFeesApiDto? RentalFees { get; set; }
    public ContactInformationApiDto? ContactInformation { get; set; }
    public RoomFacilitiesApiDto? Facilities { get; set; }
    public RentalRulesApiDto? RentalRules { get; set; }

    public bool HasAdditionalDetails => AdditionalDetails.Length > 0;
    public string AdditionalDetails
    {
        get
        {
            var lines = new List<string>();
            void Add(string label, string? value) { if (!string.IsNullOrWhiteSpace(value)) lines.Add($"{Localize(label)}: {value}"); }
            void AddNumber(string label, int? value, string suffix = "") { if (value.HasValue) Add(label, $"{value}{suffix}"); }
            void AddBool(string label, bool? value) { if (value.HasValue) Add(label, Localize(value.Value ? "Có" : "Không")); }
            void AddFee(string label, UtilityFeeApiDto? fee)
            {
                if (fee is null) return;
                var unit = Localize(Translate(fee.BillingType));
                var amount = fee.Amount is decimal value ? $"{value:N0} ₫" : null;
                Add(label, amount is null ? unit : string.IsNullOrEmpty(unit) ? amount : $"{amount} ({unit})");
            }

            AddNumber("Số phòng còn trống", AvailableRoomCount);
            AddNumber("Số người tối đa", MaxOccupants);
            Add("Ngày có thể nhận phòng", DateOnly.TryParseExact(AvailableFrom, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) : AvailableFrom);
            if (RentalFees is { } fees)
            {
                AddFee("Tiền điện", fees.ElectricityFee);
                AddFee("Tiền nước", fees.WaterFee);
                AddFee("Phí rác", fees.GarbageFee);
                AddFee("Internet", fees.InternetFee);
                AddFee("Giữ xe", fees.ParkingFee);
                foreach (var fee in fees.OtherFees ?? [])
                    if (!string.IsNullOrWhiteSpace(fee.Name)) AddFee(fee.Name, new UtilityFeeApiDto { Amount = fee.Amount, BillingType = fee.BillingType });
            }
            if (Facilities is { } facilities)
            {
                Add("Máy giặt", Localize(Translate(facilities.WashingMachineType)));
                Add("Phòng tắm", Localize(Translate(facilities.BathroomType)));
                Add("Bếp", Localize(Translate(facilities.KitchenType)));
                Add("Chỗ để xe", Localize(Translate(facilities.ParkingType)));
            }
            if (RentalRules is { } rules)
            {
                Add("Giờ giấc", Localize(Translate(rules.AccessHoursType)));
                Add("Giờ đóng cửa", rules.CurfewTime);
                AddBool("Ở cùng chủ", rules.LivesWithLandlord);
                AddBool("Cho phép thú cưng", rules.AllowsPets);
                AddBool("Cho phép nấu ăn", rules.AllowsCooking);
                Add("Khách đến thăm", Localize(Translate(rules.VisitorPolicy)));
                Add("Điều kiện khách đến thăm", rules.VisitorConditions);
                Add("Ưu tiên giới tính", Localize(Translate(rules.TenantGenderPreference)));
                AddNumber("Thời hạn thuê tối thiểu", rules.MinimumLeaseMonths, Localize(" tháng") ?? "");
                AddNumber("Chu kỳ thanh toán", rules.PaymentCycleMonths, Localize(" tháng") ?? "");
                AddBool("Có hợp đồng thuê", rules.HasRentalContract);
            }
            if (IsAvailable && ContactInformation is { } contact)
            {
                Add("Loại người đăng", Localize(Translate(contact.LandlordType)));
                Add("Zalo liên hệ", contact.ContactZalo);
            }
            return string.Join(Environment.NewLine, lines);
        }
    }

    private static string? Translate(string? value) => value switch
    {
        "PerKwh" => "theo kWh", "PerMonth" => "mỗi tháng", "PerCubicMeter" => "theo m³",
        "PerPersonPerMonth" => "người/tháng", "PerRoomPerMonth" => "phòng/tháng", "PerVehiclePerMonth" => "xe/tháng",
        "Free" => "Miễn phí", "IncludedInRent" => "Đã bao gồm trong tiền thuê",
        "None" => "Không có", "Shared" => "Dùng chung", "Private" => "Riêng",
        "Unrestricted" => "Tự do", "Curfew" => "Có giờ đóng cửa", "Allowed" => "Cho phép", "NotAllowed" => "Không cho phép", "Conditional" => "Có điều kiện",
        "Any" => "Không yêu cầu", "Male" => "Nam", "Female" => "Nữ", "Owner" => "Chủ nhà", "Broker" => "Môi giới",
        _ => value
    };

    private static string? Localize(string? value)
    {
        if (LocalizationResourceManager.Instance.IsVietnamese) return value;
        return value switch
        {
            "Số phòng còn trống" => "Available rooms", "Số người tối đa" => "Maximum occupants", "Ngày có thể nhận phòng" => "Available from",
            "Tiền điện" => "Electricity", "Tiền nước" => "Water", "Phí rác" => "Garbage", "Giữ xe" => "Parking fee",
            "Máy giặt" => "Washing machine", "Phòng tắm" => "Bathroom", "Bếp" => "Kitchen", "Chỗ để xe" => "Parking",
            "Giờ giấc" => "Access hours", "Giờ đóng cửa" => "Curfew", "Ở cùng chủ" => "Lives with landlord", "Cho phép thú cưng" => "Pets allowed", "Cho phép nấu ăn" => "Cooking allowed",
            "Khách đến thăm" => "Visitors", "Điều kiện khách đến thăm" => "Visitor conditions", "Ưu tiên giới tính" => "Tenant gender preference",
            "Thời hạn thuê tối thiểu" => "Minimum lease", "Chu kỳ thanh toán" => "Payment cycle", "Có hợp đồng thuê" => "Rental contract", "Loại người đăng" => "Contact type", "Zalo liên hệ" => "Zalo contact",
            "Có" => "Yes", "Không" => "No", " tháng" => " months",
            "theo kWh" => "per kWh", "mỗi tháng" => "per month", "theo m³" => "per m³", "người/tháng" => "per person/month", "phòng/tháng" => "per room/month", "xe/tháng" => "per vehicle/month",
            "Miễn phí" => "Free", "Đã bao gồm trong tiền thuê" => "Included in rent", "Không có" => "None", "Dùng chung" => "Shared", "Riêng" => "Private",
            "Tự do" => "Unrestricted", "Có giờ đóng cửa" => "Curfew", "Cho phép" => "Allowed", "Không cho phép" => "Not allowed", "Có điều kiện" => "Conditional",
            "Không yêu cầu" => "Any", "Nam" => "Male", "Nữ" => "Female", "Chủ nhà" => "Owner", "Môi giới" => "Broker", _ => value
        };
    }

    // Helper tính toán & định dạng
    public string FormattedPrice => $"₫{Price:N0}/month";
    public string FormattedDeposit => Deposit is decimal deposit ? $"{deposit:N0} ₫" : "Not provided";
    public string FormattedArea => $"{AreaSquareMeters:0.#} m²";
    public string FormattedLastUpdated => LastUpdated is DateTime lastUpdated
        ? $"Updated: {lastUpdated:dd/MM/yyyy}"
        : "";
    public string RatingDisplay => Rating is double rating ? rating.ToString("0.0") : "No ratings yet";
    public decimal? TotalPackage => Deposit is decimal deposit ? Price + deposit : null;
    public string FormattedTotalPackage => TotalPackage is decimal totalPackage ? $"{totalPackage:N0} ₫" : "Not provided";
}
