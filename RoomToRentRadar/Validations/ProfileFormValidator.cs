using RoomToRentRadar.Shared.Profile;

namespace RoomToRentRadar.Validations;

public static class ProfileFormValidator
{
    public static string NormalizePhone(string? phone)
        => ProfileLimits.NormalizePhone(phone);

    public static bool IsValidPhone(string? phone)
        => ProfileLimits.IsPhoneValid(phone);

    public static bool IsValidBirthDate(DateTime dateOfBirth)
        => ProfileLimits.IsBirthDateValid(dateOfBirth);
}
