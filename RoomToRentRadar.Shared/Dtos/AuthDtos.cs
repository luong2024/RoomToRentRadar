namespace RoomToRentRadar.Shared.Dtos;

/// <summary>
/// Các vai trò phân quyền (RBAC) chuẩn của RoomToRentRadar (US17).
/// </summary>
public static class UserRoles
{
    public const string Guest = "Guest";
    public const string Student = "Student";
    public const string Landlord = "Landlord";
    public const string Moderator = "Moderator";
    public const string Admin = "Admin";

    public static readonly IReadOnlyList<string> SelfRegistrableRoles = [Student, Landlord];

    public static string GetDisplayName(string? role) => role?.Trim() switch
    {
        Student => "Sinh viên",
        Landlord => "Chủ trọ",
        Moderator => "Kiểm duyệt viên",
        Admin => "Quản trị viên",
        _ => "Khách"
    };

    public static bool IsStaffRole(string? role) =>
        string.Equals(role?.Trim(), Moderator, StringComparison.OrdinalIgnoreCase)
        || string.Equals(role?.Trim(), Admin, StringComparison.OrdinalIgnoreCase);

    public static bool CanPublishListing(string? role) =>
        string.Equals(role?.Trim(), Landlord, StringComparison.OrdinalIgnoreCase)
        || IsStaffRole(role);
}

public sealed class LoginRequestDto
{
    public string Email { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
}

public sealed class RegisterRequestDto
{
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string Role { get; set; } = UserRoles.Student;
}

public sealed class AuthUserDto
{
    public string UserId { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public string Role { get; set; } = UserRoles.Student;
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class AuthResponseDto
{
    public string AccessToken { get; set; } = string.Empty;
    public string TokenType { get; set; } = "Bearer";
    public DateTimeOffset ExpiresAt { get; set; }
    public AuthUserDto User { get; set; } = new();
}
