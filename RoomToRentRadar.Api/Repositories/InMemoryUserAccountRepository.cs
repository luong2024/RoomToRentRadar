using System.Collections.Concurrent;
using RoomToRentRadar.Api.Models;
using RoomToRentRadar.Api.Services.Auth;
using RoomToRentRadar.Shared.Dtos;

namespace RoomToRentRadar.Api.Repositories;

/// <summary>
/// Kho tài khoản In-Memory thread-safe (US17 T17.1) kèm 3 tài khoản demo mật khẩu <c>123456</c>.
/// </summary>
public sealed class InMemoryUserAccountRepository : IUserAccountRepository
{
    private readonly ConcurrentDictionary<string, UserAccountDocument> _byEmail = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, UserAccountDocument> _byId = new(StringComparer.Ordinal);

    public InMemoryUserAccountRepository(bool seedDemoAccounts = true)
    {
        if (seedDemoAccounts)
        {
            SeedDemoAccount(
                id: "student-tn-01",
                fullName: "Nguyễn Văn An",
                email: "student@tn.edu.vn",
                phone: "0912345678",
                role: UserRoles.Student);
            SeedDemoAccount(
                id: "usr-landlord-01",
                fullName: "Trần Minh Chủ Trọ",
                email: "landlord@tn.edu.vn",
                phone: "0987654321",
                role: UserRoles.Landlord);
            SeedDemoAccount(
                id: "mod-tn-01",
                fullName: "Lê Hoàng Kiểm Duyệt",
                email: "mod@tn.edu.vn",
                phone: "0909123456",
                role: UserRoles.Moderator);
        }
    }

    public Task<UserAccountDocument?> GetByEmailAsync(string email, CancellationToken cancellationToken = default)
    {
        var normalized = NormalizeEmail(email);
        _byEmail.TryGetValue(normalized, out var user);
        return Task.FromResult(user);
    }

    public Task<UserAccountDocument?> GetByIdAsync(string userId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(userId))
        {
            return Task.FromResult<UserAccountDocument?>(null);
        }

        _byId.TryGetValue(userId.Trim(), out var user);
        return Task.FromResult(user);
    }

    public Task<bool> TryAddAsync(UserAccountDocument user, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        user.NormalizedEmail = NormalizeEmail(user.Email);

        if (!_byEmail.TryAdd(user.NormalizedEmail, user))
        {
            return Task.FromResult(false);
        }

        if (!_byId.TryAdd(user.Id, user))
        {
            _byEmail.TryRemove(user.NormalizedEmail, out _);
            return Task.FromResult(false);
        }

        return Task.FromResult(true);
    }

    private void SeedDemoAccount(string id, string fullName, string email, string phone, string role)
    {
        var (hash, salt) = PasswordHasher.HashPassword("123456");
        var doc = new UserAccountDocument
        {
            Id = id,
            FullName = fullName,
            Email = email,
            NormalizedEmail = NormalizeEmail(email),
            Phone = phone,
            Role = role,
            PasswordHash = hash,
            PasswordSalt = salt,
            CreatedAt = DateTimeOffset.UtcNow.AddDays(-30)
        };
        _byEmail[doc.NormalizedEmail] = doc;
        _byId[doc.Id] = doc;
    }

    public static string NormalizeEmail(string? email) => (email ?? string.Empty).Trim().ToLowerInvariant();
}
