namespace RoomToRentRadar.Ports.Models.Auth;

public sealed record UpdateProfileDetailsCommand(
    string Phone,
    DateTime? DateOfBirth,
    string Gender,
    string University,
    string Major,
    string AcademicYear,
    string Budget,
    string PreferredLocation,
    string RoomType,
    DateTime? MoveInDate,
    string RentalDuration,
    string Occupants,
    string GenderPreference,
    bool HasPets,
    bool IsSmoker,
    string Introduction,
    string BusinessName,
    string ContactAddress);
