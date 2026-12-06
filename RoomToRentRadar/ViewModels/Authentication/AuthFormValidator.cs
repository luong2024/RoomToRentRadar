using System.Text;
using System.Text.RegularExpressions;
using RoomToRentRadar.Core.Models.Authentication;

namespace RoomToRentRadar.ViewModels.Authentication;

/// <summary>
/// Presentation-layer validator for sign-in and sign-up authentication forms.
/// </summary>
internal static class AuthFormValidator
{
    private const int MaxEmailLength = 254;
    private const int MinPasswordLength = 8;
    private const int MaxPasswordUtf8Bytes = 72;

    private static readonly Regex EmailRegex = new(
        @"^[a-zA-Z0-9.!#$%&'*+/=?^_`{|}~-]+@[a-zA-Z0-9](?:[a-zA-Z0-9-]{0,61}[a-zA-Z0-9])?(?:\.[a-zA-Z0-9](?:[a-zA-Z0-9-]{0,61}[a-zA-Z0-9])?)+$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static string? ValidateEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return "Email address is required.";
        }

        var trimmed = email.Trim();
        if (trimmed.Length > MaxEmailLength || !EmailRegex.IsMatch(trimmed))
        {
            return "Please enter a valid email address (maximum 254 characters).";
        }

        return null;
    }

    public static string? ValidateLoginPassword(string? password) =>
        string.IsNullOrEmpty(password) ? "Password is required." : null;

    public static string? ValidateSignUpPassword(string? password)
    {
        if (string.IsNullOrEmpty(password))
        {
            return "Password is required.";
        }

        var byteCount = Encoding.UTF8.GetByteCount(password);
        if (password.Length < MinPasswordLength || byteCount > MaxPasswordUtf8Bytes)
        {
            return "Password must be at least 8 characters long and not exceed 72 bytes.";
        }

        if (!password.Any(char.IsLetter) || !password.Any(char.IsDigit))
        {
            return "Password must contain at least one letter and one number.";
        }

        return null;
    }

    public static string? ValidateConfirmPassword(string? password, string? confirmPassword) =>
        password != confirmPassword ? "Passwords do not match." : null;

    public static string? ValidateRegistrationRole(string? role) =>
        string.IsNullOrWhiteSpace(role) || !UserRoleConstants.IsValidRegistrationRole(role)
            ? "Please select whether you are a Student or a Landlord."
            : null;
}
