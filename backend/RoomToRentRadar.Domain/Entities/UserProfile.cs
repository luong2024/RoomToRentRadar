namespace RoomToRentRadar.Domain.Entities;

public sealed class UserProfile
{
    public Guid UserId { get; set; }
    public string Phone { get; set; } = string.Empty;
    public DateTime? DateOfBirth { get; set; }
    public string Gender { get; set; } = string.Empty;
    public string University { get; set; } = string.Empty;
    public string Major { get; set; } = string.Empty;
    public string AcademicYear { get; set; } = string.Empty;
    public string Budget { get; set; } = string.Empty;
    public string PreferredLocation { get; set; } = string.Empty;
    public string RoomType { get; set; } = string.Empty;
    public DateTime? MoveInDate { get; set; }
    public string RentalDuration { get; set; } = string.Empty;
    public string Occupants { get; set; } = string.Empty;
    public string GenderPreference { get; set; } = string.Empty;
    public bool HasPets { get; set; }
    public bool IsSmoker { get; set; }
    public string Introduction { get; set; } = string.Empty;
    public string BusinessName { get; set; } = string.Empty;
    public string ContactAddress { get; set; } = string.Empty;
    public DateTime UpdatedAt { get; set; }
}
