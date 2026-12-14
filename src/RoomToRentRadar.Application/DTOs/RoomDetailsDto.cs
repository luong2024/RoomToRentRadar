namespace RoomToRentRadar.Application.DTOs;

public class RoomDetailsDto
{
    public string Id { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public decimal Price { get; set; }
    public string FormattedPrice { get; set; } = string.Empty;
    public decimal? Deposit { get; set; }
    public string FormattedDeposit { get; set; } = string.Empty;
    public double Area { get; set; }
    public string FormattedArea { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public string? ThumbnailUrl { get; set; }
    public string? CoverImageId { get; set; }
    public string? CoverImageUrl { get; set; }
    public List<string> ImageUrls { get; set; } = [];
    public List<ListingImageDto> Images { get; set; } = [];
    public string RoomType { get; set; } = string.Empty;
    public int? Bedrooms { get; set; }
    public int? Bathrooms { get; set; }
    public List<string> Amenities { get; set; } = [];
    public List<string> HouseRules { get; set; } = [];
    public RoomHouseRulesDto? StructuredHouseRules { get; set; }
    public Guid? LandlordId { get; set; }
    public string LandlordPhone { get; set; } = string.Empty;
    public DateTime? LastUpdatedDate { get; set; }
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public bool IsVerified { get; set; }
    public bool IsPublished { get; set; }
    public string Status { get; set; } = string.Empty;
    public bool IsAvailable { get; set; } = true;
    public string? UnavailableMessage { get; set; }
    public List<SimilarRoomDto> SimilarRooms { get; set; } = [];
    public int? AvailableRoomCount { get; set; }
    public int? MaxOccupants { get; set; }
    public string? AvailableFrom { get; set; }
    public RentalFeesDto? RentalFees { get; set; }
    public AdministrativeAddressDto? AdministrativeAddress { get; set; }
    public ContactInformationDto? ContactInformation { get; set; }
    public RoomFacilitiesDto? Facilities { get; set; }
    public RentalRulesDto? RentalRules { get; set; }
}
