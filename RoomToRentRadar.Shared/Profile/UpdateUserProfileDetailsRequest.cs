namespace RoomToRentRadar.Shared.Profile;

/// <summary>Profile detail fields a student or landlord can update; omitted fields reset to empty.</summary>
public sealed record UpdateUserProfileDetailsRequest(
    string? Phone = null,
    DateTime? DateOfBirth = null,
    string? Gender = null,
    string? University = null,
    string? Major = null,
    string? AcademicYear = null,
    string? Budget = null,
    string? PreferredLocation = null,
    string? RoomType = null,
    DateTime? MoveInDate = null,
    string? RentalDuration = null,
    string? Occupants = null,
    string? GenderPreference = null,
    bool HasPets = false,
    bool IsSmoker = false,
    string? Introduction = null,
    string? BusinessName = null,
    string? ContactAddress = null);
