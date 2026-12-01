using RoomToRentRadar.Shared.Nearby;

namespace RoomToRentRadar.Models;

public static class AmenityCategoryLabels
{
    public static string Get(AmenityCategory category) => category switch
    {
        AmenityCategory.Education => "Giáo dục",
        AmenityCategory.Shopping => "Mua sắm",
        AmenityCategory.Transport => "Giao thông",
        AmenityCategory.Health => "Y tế",
        AmenityCategory.Administration => "Hành chính",
        AmenityCategory.FoodLeisure => "Ăn uống & giải trí",
        _ => category.ToString()
    };
}
