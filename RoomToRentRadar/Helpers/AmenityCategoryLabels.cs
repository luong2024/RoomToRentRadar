using RoomToRentRadar.Shared.Amenities;

namespace RoomToRentRadar.Helpers;

public static class AmenityCategoryLabels
{
    public static string Title(AmenityCategory category) => category switch
    {
        AmenityCategory.Education => "Giáo dục",
        AmenityCategory.Shopping => "Mua sắm",
        AmenityCategory.Transport => "Giao thông",
        AmenityCategory.Healthcare => "Y tế",
        AmenityCategory.Administration => "Hành chính & an ninh",
        AmenityCategory.FoodLeisure => "Ăn uống & giải trí",
        _ => category.ToString()
    };
}
