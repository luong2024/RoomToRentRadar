namespace RoomToRentRadar.Adapters.Outbound.Routing;

public sealed class RentalConfirmationRoutingOptions
{
    public const string SectionName = "RentalConfirmationRouting";

    public bool QueueNewSubmissions { get; set; }
    public Dictionary<string, RentalConfirmationRoomScope> Rooms { get; set; } = new();
    public Dictionary<string, RentalConfirmationPropertyContacts> Properties { get; set; } = new();
}

public sealed class RentalConfirmationRoomScope
{
    public string PropertyId { get; set; } = string.Empty;
    public string? BuildingId { get; set; }
    public string? UnitLabel { get; set; }
}

public sealed class RentalConfirmationPropertyContacts
{
    public RentalConfirmationRegisteredContact? PropertyContact { get; set; }
    public Dictionary<string, RentalConfirmationRegisteredContact> Buildings { get; set; } = new();
}

public sealed class RentalConfirmationRegisteredContact
{
    public string ContactId { get; set; } = string.Empty;
    public string? PhoneNumber { get; set; }
    public bool Authorized { get; set; }
}
