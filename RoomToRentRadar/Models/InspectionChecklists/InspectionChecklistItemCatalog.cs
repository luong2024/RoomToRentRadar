namespace RoomToRentRadar.Models.InspectionChecklists;

internal sealed record InspectionChecklistItemDefinition(
    string Code, string TitleKey, string HintKey, string IconSource);

internal static class InspectionChecklistItemCatalog
{
    private static readonly IReadOnlyList<InspectionChecklistItemDefinition> Definitions = Array.AsReadOnly(new[]
    {
        new InspectionChecklistItemDefinition("locks", "Inspection_Item_locks", "Inspection_Hint_locks", "inspection_lock.png"),
        new InspectionChecklistItemDefinition("lighting", "Inspection_Item_lighting", "Inspection_Hint_lighting", "inspection_light.png"),
        new InspectionChecklistItemDefinition("water_supply", "Inspection_Item_water_supply", "Inspection_Hint_water_supply", "inspection_water.png"),
        new InspectionChecklistItemDefinition("ventilation", "Inspection_Item_ventilation", "Inspection_Hint_ventilation", "inspection_ventilation.png")
    });

    public static IEnumerable<string> RequiredCodes => Definitions.Select(item => item.Code);

    public static InspectionChecklistItemDefinition? Find(string code) =>
        Definitions.FirstOrDefault(item => string.Equals(item.Code, code, StringComparison.Ordinal));
}
