using NUnit.Framework;
using RoomToRentRadar.Datastore.Sqlite.Configurations;
using RoomToRentRadar.Datastore.Sqlite.Context;
using RoomToRentRadar.Datastore.Sqlite.Repositories;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadarUnitTests.Infrastructure;

[TestFixture]
public sealed class SqliteEmailVerificationRepositoryTests
{
    private static readonly DateTime Now = new(2026, 12, 9, 10, 0, 0, DateTimeKind.Utc);

    private SqliteDbContext _dbContext = null!;
    private SqliteUserRepository _userRepo = null!;
    private SqliteEmailVerificationRepository _otpRepo = null!;

    [SetUp]
    public void SetUp()
    {
        _dbContext = new SqliteDbContext(new SqliteSettings { ConnectionString = "Data Source=:memory:" });
        _userRepo = new SqliteUserRepository(_dbContext);
        _otpRepo = new SqliteEmailVerificationRepository(_dbContext);
    }

    [TearDown]
    public void TearDown()
    {
        _dbContext.Dispose();
    }

    [Test]
    public async Task AddGetRevokeAndUpdate_RoundTripsWithOptimisticConcurrency()
    {
        var user = User.RegisterLocal("otp@ictu.edu.vn", "hash", "Student", UserRole.Student, null, null, Now);
        await _userRepo.AddAsync(user);

        var loadedUser = await _userRepo.GetByEmailAsync(user.Email.Value);
        Assert.That(loadedUser, Is.Not.Null);
        Assert.That(loadedUser!.IsEmailVerified, Is.False);

        var code1 = EmailVerificationCode.Create(user.Id, "HASH_ONE", Now);
        await _otpRepo.AddAsync(code1);

        var latest = await _otpRepo.GetLatestActiveByUserIdAsync(user.Id);
        Assert.That(latest, Is.Not.Null);
        Assert.That(latest!.CodeHash, Is.EqualTo("HASH_ONE"));

        // Stale copy for concurrency conflict test
        var staleCopy = await _otpRepo.GetLatestActiveByUserIdAsync(user.Id);
        latest.RecordFailedAttempt(Now.AddSeconds(5));
        await _otpRepo.UpdateAsync(latest);
        Assert.That(latest.Version, Is.EqualTo(2));

        staleCopy!.RecordFailedAttempt(Now.AddSeconds(6));
        Assert.ThrowsAsync<ConcurrencyConflictException>(async () =>
            await _otpRepo.UpdateAsync(staleCopy));

        await _otpRepo.RevokeActiveByUserIdAsync(user.Id, Now.AddSeconds(70));
        var activeAfterRevoke = await _otpRepo.GetLatestActiveByUserIdAsync(user.Id);
        Assert.That(activeAfterRevoke, Is.Null);
    }
}
