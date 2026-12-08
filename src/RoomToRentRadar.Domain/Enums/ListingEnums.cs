namespace RoomToRentRadar.Domain.Enums;

/// <summary>
/// Role declared by the listing contact person. Starts at 1 so default(0) is never a valid value.
/// </summary>
public enum LandlordType
{
    Owner = 1,
    Broker = 2
}

/// <summary>
/// Billing unit or inclusion mode for utility and additional rental fees. Starts at 1 so default(0) is invalid.
/// </summary>
public enum FeeBillingType
{
    PerKwh = 1,
    PerMonth = 2,
    PerCubicMeter = 3,
    PerPersonPerMonth = 4,
    PerRoomPerMonth = 5,
    PerVehiclePerMonth = 6,
    Free = 7,
    IncludedInRent = 8
}

/// <summary>
/// Tri-state access level for shared or private room facilities.
/// </summary>
public enum FacilityAccessType
{
    None = 0,
    Shared = 1,
    Private = 2
}

/// <summary>
/// Access hours rule for tenants. Starts at 1 so default(0) is invalid.
/// </summary>
public enum AccessHoursType
{
    Unrestricted = 1,
    Curfew = 2
}

/// <summary>
/// Visitor policy for a rental room. Starts at 1 so default(0) is invalid.
/// </summary>
public enum VisitorPolicy
{
    Allowed = 1,
    NotAllowed = 2,
    Conditional = 3
}

/// <summary>
/// Preferred tenant gender policy. Starts at 1 so default(0) is invalid.
/// </summary>
public enum TenantGenderPreference
{
    Any = 1,
    Male = 2,
    Female = 3
}
