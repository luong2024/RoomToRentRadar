using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Domain.ValueObjects;

/// <summary>
/// Value object representing the four tri-state room facilities.
/// Nullable properties preserve unknown state for legacy listings without defaulting to None.
/// </summary>
public sealed record RoomFacilities
{
    public FacilityAccessType? WashingMachineType { get; }
    public FacilityAccessType? BathroomType { get; }
    public FacilityAccessType? KitchenType { get; }
    public FacilityAccessType? ParkingType { get; }

    private RoomFacilities(
        FacilityAccessType? washingMachineType,
        FacilityAccessType? bathroomType,
        FacilityAccessType? kitchenType,
        FacilityAccessType? parkingType)
    {
        WashingMachineType = washingMachineType;
        BathroomType = bathroomType;
        KitchenType = kitchenType;
        ParkingType = parkingType;
    }

    public bool HasAnyValue =>
        WashingMachineType.HasValue ||
        BathroomType.HasValue ||
        KitchenType.HasValue ||
        ParkingType.HasValue;

    public bool IsComplete =>
        WashingMachineType.HasValue &&
        BathroomType.HasValue &&
        KitchenType.HasValue &&
        ParkingType.HasValue;

    public static RoomFacilities Create(
        FacilityAccessType? washingMachineType = null,
        FacilityAccessType? bathroomType = null,
        FacilityAccessType? kitchenType = null,
        FacilityAccessType? parkingType = null)
    {
        ValidateOptional(washingMachineType, "washingMachineType");
        ValidateOptional(bathroomType, "bathroomType");
        ValidateOptional(kitchenType, "kitchenType");
        ValidateOptional(parkingType, "parkingType");

        return new RoomFacilities(washingMachineType, bathroomType, kitchenType, parkingType);
    }

    /// <summary>
    /// Rehydrates previously persisted room facilities without fabricating defaults for unknown values.
    /// </summary>
    public static RoomFacilities Rehydrate(
        FacilityAccessType? washingMachineType = null,
        FacilityAccessType? bathroomType = null,
        FacilityAccessType? kitchenType = null,
        FacilityAccessType? parkingType = null) =>
        new(washingMachineType, bathroomType, kitchenType, parkingType);

    private static void ValidateOptional(FacilityAccessType? value, string fieldName)
    {
        if (value.HasValue && !Enum.IsDefined(value.Value))
        {
            throw new ListingDomainException(fieldName, $"{fieldName} value '{value.Value}' is invalid.");
        }
    }
}
