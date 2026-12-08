using RoomToRentRadar.Core.Localization;

namespace RoomToRentRadar.ViewModels.RoomDetails;

internal sealed record RoomComparisonImage(
    string Title, string RouteDescription, IReadOnlyList<string> Headings,
    IReadOnlyList<IReadOnlyList<RoomComparisonImage.Cell>> Columns)
{
    internal readonly record struct Cell(string Text, string? Badge = null);

    internal static IReadOnlyList<string> HeadingKeys { get; } = Array.AsReadOnly(new[]
    {
        "Comparison_Room", "Comparison_Rent", "Comparison_Deposit", "Comparison_Area",
        "Comparison_Route", "Filter_Amenities", "Comparison_Security", "Comparison_Status"
    });

    internal static RoomComparisonImage From(IReadOnlyList<RoomComparisonColumn> columns)
    {
        var strings = LocalizationResourceManager.Instance;
        var headings = HeadingKeys.Select(key => strings[key]).ToArray();
        var values = columns.Select<RoomComparisonColumn, IReadOnlyList<Cell>>(column =>
        [
            new(column.Title),
            new(column.RentText, column.HasLowestRent ? AdvantageLabel(ComparisonAdvantage.Rent) : null),
            new(column.DepositText, column.HasLowestDeposit ? AdvantageLabel(ComparisonAdvantage.Deposit) : null),
            new(column.AreaText, column.HasLargestArea ? AdvantageLabel(ComparisonAdvantage.Area) : null),
            new(column.TravelText, column.HasFastestDrive ? AdvantageLabel(ComparisonAdvantage.DrivingTime) : null),
            new(column.AmenitiesText), new(column.SecurityText), new(column.StatusText)
        ]).ToArray();

        return new RoomComparisonImage(strings["Comparison_Title"], strings["Comparison_DrivingToCampus"], headings, values);
    }

    internal static string AdvantageLabel(ComparisonAdvantage advantage) => LocalizationResourceManager.Instance[advantage switch
    {
        ComparisonAdvantage.Rent => "Comparison_LowestRent",
        ComparisonAdvantage.Deposit => "Comparison_LowestDeposit",
        ComparisonAdvantage.Area => "Comparison_LargestArea",
        ComparisonAdvantage.DrivingTime => "Comparison_FastestDrive",
        _ => throw new ArgumentOutOfRangeException(nameof(advantage))
    }];
}
