namespace RoomToRentRadar.Models.RoomDetails;

/// <summary>
/// Client-side DTO representing room details returned by GET api/rooms/{id}.
/// Decoupled from backend assembly references.
/// </summary>
public class RoomDetailApiDto
{
    public string Id { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string? UnitLabel { get; set; }
    public string Description { get; set; } = string.Empty;
    public decimal Price { get; set; }
    public string FormattedPrice { get; set; } = string.Empty;
    public decimal? Deposit { get; set; }
    public string FormattedDeposit { get; set; } = string.Empty;
    public double Area { get; set; }
    public string FormattedArea { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public string? ThumbnailUrl { get; set; }
    public List<string> ImageUrls { get; set; } = [];
    public string RoomType { get; set; } = string.Empty;
    public int? Bedrooms { get; set; }
    public int? Bathrooms { get; set; }
    public List<string> Amenities { get; set; } = [];
    public List<string> HouseRules { get; set; } = [];
    public RoomHouseRulesApiDto? StructuredHouseRules { get; set; }
    public string LandlordPhone { get; set; } = string.Empty;
    public DateTime? LastUpdatedDate { get; set; }
    public bool IsVerified { get; set; }
    public string Status { get; set; } = string.Empty;
    public bool? IsAvailable { get; set; }
    public string? UnavailableMessage { get; set; }
    public List<SimilarRoomApiDto> SimilarRooms { get; set; } = [];
    public int? AvailableRoomCount { get; set; }
    public int? MaxOccupants { get; set; }
    public string? AvailableFrom { get; set; }
    public RentalFeesApiDto? RentalFees { get; set; }
    public AdministrativeAddressApiDto? AdministrativeAddress { get; set; }
    public ContactInformationApiDto? ContactInformation { get; set; }
    public RoomFacilitiesApiDto? Facilities { get; set; }
    public RentalRulesApiDto? RentalRules { get; set; }
}

public sealed class AdministrativeAddressApiDto
{
    public string? ProvinceCode { get; set; }
    public string? ProvinceName { get; set; }
    public string? WardCode { get; set; }
    public string? WardName { get; set; }
    public string? StreetAddress { get; set; }
}

public sealed class UtilityFeeApiDto
{
    public decimal? Amount { get; set; }
    public string? BillingType { get; set; }
}

public sealed class AdditionalFeeApiDto
{
    public string? Name { get; set; }
    public decimal? Amount { get; set; }
    public string? BillingType { get; set; }
}

public sealed class RentalFeesApiDto
{
    public UtilityFeeApiDto? ElectricityFee { get; set; }
    public UtilityFeeApiDto? WaterFee { get; set; }
    public UtilityFeeApiDto? GarbageFee { get; set; }
    public UtilityFeeApiDto? InternetFee { get; set; }
    public UtilityFeeApiDto? ParkingFee { get; set; }
    public List<AdditionalFeeApiDto>? OtherFees { get; set; }
}

public sealed class ContactInformationApiDto
{
    public string? ContactName { get; set; }
    public string? ContactPhone { get; set; }
    public string? ContactZalo { get; set; }
    public string? LandlordType { get; set; }
}

public sealed class RoomFacilitiesApiDto
{
    public string? WashingMachineType { get; set; }
    public string? BathroomType { get; set; }
    public string? KitchenType { get; set; }
    public string? ParkingType { get; set; }
}

public sealed class RentalRulesApiDto
{
    public string? AccessHoursType { get; set; }
    public string? CurfewTime { get; set; }
    public bool? LivesWithLandlord { get; set; }
    public bool? AllowsPets { get; set; }
    public bool? AllowsCooking { get; set; }
    public string? VisitorPolicy { get; set; }
    public string? VisitorConditions { get; set; }
    public string? TenantGenderPreference { get; set; }
    public int? MinimumLeaseMonths { get; set; }
    public int? PaymentCycleMonths { get; set; }
    public bool? HasRentalContract { get; set; }
}

/// <summary>
/// Client-side DTO for similar rooms embedded inside RoomDetailApiDto.
/// </summary>
public class SimilarRoomApiDto
{
    public string Id { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public decimal Price { get; set; }
    public string FormattedPrice { get; set; } = string.Empty;
    public double Area { get; set; }
    public string FormattedArea { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public string? ThumbnailUrl { get; set; }
    public string RoomType { get; set; } = string.Empty;
    public bool IsVerified { get; set; }
}
