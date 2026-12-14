using NUnit.Framework;
using RoomToRentRadar.Datastore.Sqlite.Configurations;
using RoomToRentRadar.Datastore.Sqlite.Context;
using RoomToRentRadar.Datastore.Sqlite.Repositories;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadarUnitTests.Infrastructure;

[TestFixture]
public sealed class SqlitePendingEmailRegistrationRepositoryTests
{
    private static readonly DateTime Now = new(2026, 12, 9, 10, 0, 0, DateTimeKind.Utc);

    private SqliteDbContext _dbContext = null!;
    private SqlitePendingEmailRegistrationRepository _repo = null!;

    [SetUp]
    public void SetUp()
    {
        _dbContext = new SqliteDbContext(new SqliteSettings { ConnectionString = "Data Source=:memory:" });
        _repo = new SqlitePendingEmailRegistrationRepository(_dbContext);
    }

    [TearDown]
    public void TearDown()
    {
        _dbContext.Dispose();
    }

    [Test]
    public async Task AddGetRevokeAndUpdate_RoundTripsWithOptimisticConcurrency()
    {
        var pending = PendingEmailRegistration.Create(
            "pending@ictu.edu.vn", "Student", "pw-hash", UserRole.Student, null, "DTC01", "1.0", Now, "HASH_ONE", Now);
        await _repo.AddAsync(pending);

        var latest = await _repo.GetLatestActiveByEmailAsync("PENDING@ictu.edu.vn");
        Assert.That(latest, Is.Not.Null);
        Assert.That(latest!.CodeHash, Is.EqualTo("HASH_ONE"));
        Assert.That(latest.PasswordHash, Is.EqualTo("pw-hash"));

        var staleCopy = await _repo.GetLatestActiveByEmailAsync("pending@ictu.edu.vn");
        latest.RecordFailedAttempt(Now.AddSeconds(5));
        await _repo.UpdateAsync(latest);
        Assert.That(latest.Version, Is.EqualTo(2));

        staleCopy!.RecordFailedAttempt(Now.AddSeconds(6));
        await Assert.ThatAsync(
            async () => await _repo.UpdateAsync(staleCopy),
            Throws.TypeOf<ConcurrencyConflictException>());

        await _repo.RevokeActiveByEmailAsync("pending@ictu.edu.vn", Now.AddSeconds(70));
        var activeAfterRevoke = await _repo.GetLatestActiveByEmailAsync("pending@ictu.edu.vn");
        Assert.That(activeAfterRevoke, Is.Null);
    }
}
