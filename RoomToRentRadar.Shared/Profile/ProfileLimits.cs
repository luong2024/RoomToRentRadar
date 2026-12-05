namespace RoomToRentRadar.Shared.Profile;

/// <summary>Profile detail limits shared by the API validator, EF configuration and the mobile form.</summary>
public static class ProfileLimits
{
    public const int PhoneMaxLength = 20;
    public const int GenderMaxLength = 20;
    public const int UniversityMaxLength = 200;
    public const int MajorMaxLength = 200;
    public const int AcademicYearMaxLength = 50;
    public const int BudgetMaxLength = 100;
    public const int PreferredLocationMaxLength = 200;
    public const int RoomTypeMaxLength = 100;
    public const int RentalDurationMaxLength = 100;
    public const int OccupantsMaxLength = 50;
    public const int GenderPreferenceMaxLength = 100;
    public const int IntroductionMaxLength = 1000;
    public const int BusinessNameMaxLength = 200;
    public const int ContactAddressMaxLength = 300;

    public static readonly IReadOnlyList<string> GenderOptions = ["Nam", "Nữ", "Khác"];

    public static string NormalizePhone(string? phone)
        => new((phone ?? string.Empty)
            .Where(character => !char.IsWhiteSpace(character) && character is not '-' and not '.')
            .ToArray());

    public static bool IsPhoneValid(string? phone)
    {
        var normalized = NormalizePhone(phone);
        return normalized.Length == 10
            && normalized[0] == '0'
            && normalized.All(char.IsAsciiDigit);
    }

    public static bool IsBirthDateValid(DateTime dateOfBirth)
        => dateOfBirth.Date < DateTime.Today;

    public static bool IsGenderValid(string? gender)
        => string.IsNullOrEmpty(gender) || GenderOptions.Contains(gender);
}
