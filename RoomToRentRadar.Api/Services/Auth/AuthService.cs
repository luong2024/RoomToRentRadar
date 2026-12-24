using System.Net.Mail;
using RoomToRentRadar.Api.Models;
using RoomToRentRadar.Api.Repositories;
using RoomToRentRadar.Shared.Dtos;

namespace RoomToRentRadar.Api.Services.Auth;

public sealed class AuthService(
    IUserAccountRepository userRepository,
    IJwtTokenService jwtTokenService,
    TimeProvider? timeProvider = null,
    ILoginAttemptTracker? loginAttemptTracker = null) : IAuthService
{
    public const int MaxPasswordLength = 128;

    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    private readonly ILoginAttemptTracker _loginAttempts = loginAttemptTracker ?? new InMemoryLoginAttemptTracker(timeProvider);

    public async Task<AuthResponseDto> RegisterAsync(
        RegisterRequestDto request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var fullName = request.FullName?.Trim() ?? string.Empty;
        if (fullName.Length is < 2 or > 100)
        {
            throw new AuthValidationException("Họ và tên phải có độ dài từ 2 đến 100 ký tự.");
        }

        var email = request.Email?.Trim() ?? string.Empty;
        if (!IsValidEmail(email))
        {
            throw new AuthValidationException("Địa chỉ email không hợp lệ.");
        }

        var password = request.Password ?? string.Empty;
        if (password.Length is < 6 or > MaxPasswordLength)
        {
            throw new AuthValidationException($"Mật khẩu phải có từ 6 đến {MaxPasswordLength} ký tự.");
        }

        var phone = request.Phone?.Trim() ?? string.Empty;
        if (phone.Length > 20)
        {
            throw new AuthValidationException("Số điện thoại tối đa 20 ký tự.");
        }

        var requestedRole = string.IsNullOrWhiteSpace(request.Role)
            ? UserRoles.Student
            : request.Role.Trim();

        var canonicalRole = UserRoles.SelfRegistrableRoles
            .FirstOrDefault(r => string.Equals(r, requestedRole, StringComparison.OrdinalIgnoreCase));
        if (canonicalRole is null)
        {
            throw new AuthValidationException(
                "Chỉ được tự đăng ký vai trò Sinh viên (Student) hoặc Chủ trọ (Landlord).");
        }

        var existing = await userRepository.GetByEmailAsync(email, cancellationToken);
        if (existing is not null)
        {
            throw new AuthConflictException("Email này đã được đăng ký tài khoản.");
        }

        var (hash, salt) = PasswordHasher.HashPassword(password);
        var user = new UserAccountDocument
        {
            Id = $"usr-{Guid.NewGuid():N}"[..16],
            FullName = fullName,
            Email = email,
            NormalizedEmail = InMemoryUserAccountRepository.NormalizeEmail(email),
            Phone = phone,
            Role = canonicalRole,
            PasswordHash = hash,
            PasswordSalt = salt,
            CreatedAt = _timeProvider.GetUtcNow()
        };

        var added = await userRepository.TryAddAsync(user, cancellationToken);
        if (!added)
        {
            throw new AuthConflictException("Email này đã được đăng ký tài khoản.");
        }

        return BuildAuthResponse(user);
    }

    public async Task<AuthResponseDto> LoginAsync(
        LoginRequestDto request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var email = request.Email?.Trim() ?? string.Empty;
        var password = request.Password ?? string.Empty;
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrEmpty(password))
        {
            throw new AuthValidationException("Vui lòng nhập đầy đủ email và mật khẩu.");
        }

        if (password.Length > MaxPasswordLength || email.Length > 150)
        {
            // Chặn trước PBKDF2: mật khẩu cực dài làm tốn CPU, không ảnh hưởng bộ đếm khoá.
            throw new AuthValidationException($"Email tối đa 150 ký tự và mật khẩu tối đa {MaxPasswordLength} ký tự.");
        }

        var attemptKey = InMemoryUserAccountRepository.NormalizeEmail(email);
        if (_loginAttempts.GetRemainingLockout(attemptKey) is { } remaining)
        {
            throw new AuthLockedOutException(
                $"Bạn đã nhập sai quá {InMemoryLoginAttemptTracker.MaxFailedAttempts} lần. Vui lòng thử lại sau {Math.Ceiling(remaining.TotalMinutes)} phút.",
                remaining);
        }

        var user = await userRepository.GetByEmailAsync(email, cancellationToken);
        var passwordOk = user is null
            ? PasswordHasher.VerifyAgainstDummy(password)
            : PasswordHasher.VerifyPassword(password, user.PasswordHash, user.PasswordSalt);
        if (user is null || !passwordOk)
        {
            // Email không tồn tại cũng bị đếm để không lộ email nào đã đăng ký.
            _loginAttempts.RecordFailure(attemptKey);
            throw new AuthUnauthorizedException("Email hoặc mật khẩu không chính xác.");
        }

        _loginAttempts.Reset(attemptKey);
        return BuildAuthResponse(user);
    }

    public async Task<AuthUserDto?> GetCurrentUserAsync(string userId, CancellationToken cancellationToken = default)
    {
        var user = await userRepository.GetByIdAsync(userId, cancellationToken);
        return user is null ? null : MapUser(user);
    }

    private AuthResponseDto BuildAuthResponse(UserAccountDocument user)
    {
        var (token, expiresAt) = jwtTokenService.CreateToken(user);
        return new AuthResponseDto
        {
            AccessToken = token,
            TokenType = "Bearer",
            ExpiresAt = expiresAt,
            User = MapUser(user)
        };
    }

    private static AuthUserDto MapUser(UserAccountDocument user) => new()
    {
        UserId = user.Id,
        FullName = user.FullName,
        Email = user.Email,
        Phone = user.Phone,
        Role = user.Role,
        CreatedAt = user.CreatedAt
    };

    private static bool IsValidEmail(string email)
    {
        if (string.IsNullOrWhiteSpace(email) || email.Length > 150)
        {
            return false;
        }

        try
        {
            var address = new MailAddress(email);
            return string.Equals(address.Address, email, StringComparison.OrdinalIgnoreCase);
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
