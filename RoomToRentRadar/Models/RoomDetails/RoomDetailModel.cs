using System.Globalization;
using Fonts;
using RoomToRentRadar.Core.Localization;

namespace RoomToRentRadar.Models.RoomDetails;

public sealed record RoomDetailFieldItem(string Label, string Value, string IconGlyph);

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
    public AdministrativeAddressApiDto? AdministrativeAddress { get; set; }
    public ContactInformationApiDto? ContactInformation { get; set; }
    public RoomFacilitiesApiDto? Facilities { get; set; }
    public RentalRulesApiDto? RentalRules { get; set; }

    public string FormattedFullAddress
    {
        get
        {
            if (!IsAvailable)
            {
                return string.Empty;
            }

            if (AdministrativeAddress is { } admin)
            {
                var parts = new List<string>(3);
                foreach (var raw in new[] { admin.StreetAddress, admin.WardName, admin.ProvinceName })
                {
                    var trimmed = raw?.Trim();
                    if (!string.IsNullOrWhiteSpace(trimmed) &&
                        !parts.Contains(trimmed, StringComparer.OrdinalIgnoreCase))
                    {
                        parts.Add(trimmed);
                    }
                }

                if (parts.Count > 0)
                {
                    return string.Join(", ", parts);
                }
            }

            return Address;
        }
    }

    public string LandlordTypeDisplay => IsAvailable
        ? Localize(Translate(ContactInformation?.LandlordType)) ?? string.Empty
        : string.Empty;

    public IReadOnlyList<RoomDetailFieldItem> AvailabilityItems
    {
        get
        {
            var items = new List<RoomDetailFieldItem>();
            if (AvailableRoomCount.HasValue)
            {
                items.Add(new RoomDetailFieldItem(
                    Localize("Số phòng còn trống")!,
                    AvailableRoomCount.Value.ToString(CultureInfo.InvariantCulture),
                    FluentUI.door_20_regular));
            }

            if (MaxOccupants.HasValue)
            {
                items.Add(new RoomDetailFieldItem(
                    Localize("Số người tối đa")!,
                    MaxOccupants.Value.ToString(CultureInfo.InvariantCulture),
                    FluentUI.people_20_regular));
            }

            var formattedAvailableFrom = FormatAvailableFrom(AvailableFrom);
            if (!string.IsNullOrWhiteSpace(formattedAvailableFrom))
            {
                items.Add(new RoomDetailFieldItem(
                    Localize("Ngày có thể nhận phòng")!,
                    formattedAvailableFrom,
                    FluentUI.calendar_ltr_20_regular));
            }

            return items;
        }
    }

    public bool HasAvailabilityDetails => AvailabilityItems.Count > 0;

    public IReadOnlyList<RoomDetailFieldItem> FeeItems
    {
        get
        {
            var items = new List<RoomDetailFieldItem>();
            if (RentalFees is not { } fees)
            {
                return items;
            }

            void AddFeeItem(string labelKey, UtilityFeeApiDto? fee, string glyph)
            {
                var formatted = FormatFee(fee);
                if (!string.IsNullOrWhiteSpace(formatted))
                {
                    items.Add(new RoomDetailFieldItem(Localize(labelKey)!, formatted, glyph));
                }
            }

            AddFeeItem("Tiền điện", fees.ElectricityFee, FluentUI.flash_20_regular);
            AddFeeItem("Tiền nước", fees.WaterFee, FluentUI.drop_20_regular);
            AddFeeItem("Phí rác", fees.GarbageFee, FluentUI.delete_20_regular);
            AddFeeItem("Internet", fees.InternetFee, FluentUI.wifi_1_20_regular);
            AddFeeItem("Giữ xe", fees.ParkingFee, FluentUI.vehicle_car_20_regular);

            foreach (var otherFee in fees.OtherFees ?? [])
            {
                if (string.IsNullOrWhiteSpace(otherFee.Name))
                {
                    continue;
                }

                var formatted = FormatFee(new UtilityFeeApiDto { Amount = otherFee.Amount, BillingType = otherFee.BillingType });
                if (!string.IsNullOrWhiteSpace(formatted))
                {
                    items.Add(new RoomDetailFieldItem(otherFee.Name.Trim(), formatted, FluentUI.receipt_20_regular));
                }
            }

            return items;
        }
    }

    public bool HasFeeDetails => FeeItems.Count > 0;

    public IReadOnlyList<RoomDetailFieldItem> FacilityItems
    {
        get
        {
            var items = new List<RoomDetailFieldItem>();
            if (Facilities is not { } facilities)
            {
                return items;
            }

            void AddFacility(string labelKey, string? rawValue, string glyph)
            {
                var localizedValue = Localize(Translate(rawValue));
                if (!string.IsNullOrWhiteSpace(localizedValue))
                {
                    items.Add(new RoomDetailFieldItem(Localize(labelKey)!, localizedValue, glyph));
                }
            }

            AddFacility("Máy giặt", facilities.WashingMachineType, FluentUI.washer_20_regular);
            AddFacility("Phòng tắm", facilities.BathroomType, FluentUI.showerhead_24_regular);
            AddFacility("Bếp", facilities.KitchenType, FluentUI.food_20_regular);
            AddFacility("Chỗ để xe", facilities.ParkingType, FluentUI.vehicle_car_20_regular);

            return items;
        }
    }

    public bool HasFacilityDetails => FacilityItems.Count > 0;

    public IReadOnlyList<RoomDetailFieldItem> ExtendedRuleItems
    {
        get
        {
            var items = new List<RoomDetailFieldItem>();
            if (RentalRules is not { } rules)
            {
                return items;
            }

            void AddRule(string labelKey, string? value, string glyph)
            {
                if (!string.IsNullOrWhiteSpace(value))
                {
                    items.Add(new RoomDetailFieldItem(Localize(labelKey)!, value, glyph));
                }
            }

            void AddBoolRule(string labelKey, bool? value, string glyph)
            {
                if (value.HasValue)
                {
                    AddRule(labelKey, Localize(value.Value ? "Có" : "Không"), glyph);
                }
            }

            void AddMonthsRule(string labelKey, int? value, string glyph)
            {
                if (value.HasValue)
                {
                    AddRule(labelKey, $"{value.Value}{Localize(" tháng") ?? string.Empty}", glyph);
                }
            }

            AddRule("Giờ giấc", Localize(Translate(rules.AccessHoursType)), FluentUI.clock_20_regular);
            AddRule("Giờ đóng cửa", rules.CurfewTime, FluentUI.weather_moon_20_regular);
            AddBoolRule("Ở cùng chủ", rules.LivesWithLandlord, FluentUI.home_20_regular);
            AddBoolRule("Cho phép thú cưng", rules.AllowsPets, FluentUI.animal_cat_20_regular);
            AddBoolRule("Cho phép nấu ăn", rules.AllowsCooking, FluentUI.food_20_regular);
            AddRule("Khách đến thăm", Localize(Translate(rules.VisitorPolicy)), FluentUI.people_20_regular);
            AddRule("Điều kiện khách đến thăm", rules.VisitorConditions, FluentUI.info_20_regular);
            AddRule("Ưu tiên giới tính", Localize(Translate(rules.TenantGenderPreference)), FluentUI.person_20_regular);
            AddMonthsRule("Thời hạn thuê tối thiểu", rules.MinimumLeaseMonths, FluentUI.calendar_ltr_20_regular);
            AddMonthsRule("Chu kỳ thanh toán", rules.PaymentCycleMonths, FluentUI.money_20_regular);
            AddBoolRule("Có hợp đồng thuê", rules.HasRentalContract, FluentUI.document_20_regular);

            return items;
        }
    }

    public bool HasExtendedRuleDetails => ExtendedRuleItems.Count > 0;

    private static string? FormatAvailableFrom(string? availableFrom) =>
        DateOnly.TryParseExact(availableFrom, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)
            : availableFrom;

    private static string? FormatFee(UtilityFeeApiDto? fee)
    {
        if (fee is null)
        {
            return null;
        }

        var unit = Localize(Translate(fee.BillingType));
        var amount = fee.Amount is decimal value ? $"{value:N0} ₫" : null;
        return amount is null ? unit : string.IsNullOrEmpty(unit) ? amount : $"{amount} ({unit})";
    }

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
