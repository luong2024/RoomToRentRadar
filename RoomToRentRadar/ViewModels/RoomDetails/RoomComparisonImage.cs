using RoomToRentRadar.Core.Localization;

namespace RoomToRentRadar.ViewModels.RoomDetails;

internal sealed record RoomComparisonImage(
    string Title, string RouteDescription, IReadOnlyList<string> Headings,
    IReadOnlyList<IReadOnlyList<string>> Columns)
{
    internal static IReadOnlyList<string> HeadingKeys { get; } = Array.AsReadOnly(new[]
    {
        "Comparison_Room", "Comparison_Rent", "Comparison_Deposit", "Comparison_Area",
        "Comparison_Route", "Filter_Amenities", "Comparison_Security", "Comparison_Status"
    });

    internal static RoomComparisonImage From(IReadOnlyList<RoomComparisonColumn> columns)
    {
        var strings = LocalizationResourceManager.Instance;
        var headings = HeadingKeys.Select(key => strings[key]).ToArray();
        var values = columns.Select<RoomComparisonColumn, IReadOnlyList<string>>(column =>
        [
            column.Title, column.RentText, column.DepositText, column.AreaText,
            column.TravelText, column.AmenitiesText, column.SecurityText, column.StatusText
        ]).ToArray();

        return new RoomComparisonImage(strings["Comparison_Title"], strings["Comparison_DrivingToCampus"], headings, values);
    }
}
