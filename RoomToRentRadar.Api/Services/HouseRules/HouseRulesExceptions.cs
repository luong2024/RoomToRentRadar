namespace RoomToRentRadar.Api.Services.HouseRules;

public sealed class HouseRulesValidationException(string message) : Exception(message);

public sealed class HouseRulesNotFoundException(string listingId)
    : Exception($"Không tìm thấy phòng trọ '{listingId}'.")
{
    public string ListingId { get; } = listingId;
}

public sealed class HouseRulesForbiddenException(string message) : Exception(message);
