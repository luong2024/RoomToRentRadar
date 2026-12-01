using System.Text.Json.Serialization;

namespace RoomToRentRadar.Shared.Amenities;

/// <summary>
/// The six nearby-amenity groups required by US16. Every provider place is mapped
/// to exactly one of these groups by <see cref="AmenityCategoryMapping"/>.
/// </summary>
public enum AmenityCategory
{
    [JsonStringEnumMemberName("education")]
    Education,

    [JsonStringEnumMemberName("shopping")]
    Shopping,

    [JsonStringEnumMemberName("transport")]
    Transport,

    [JsonStringEnumMemberName("healthcare")]
    Healthcare,

    [JsonStringEnumMemberName("administration")]
    Administration,

    [JsonStringEnumMemberName("food_leisure")]
    FoodLeisure
}
