namespace RoomToRentRadarUIAppiumTests.Support;

public static class Locators
{
    public const string AccountLanguageRow = "AccountLanguageRow";

    public static string ResourceId(string packageName, string automationId) =>
        $"{packageName}:id/{automationId}";
}
