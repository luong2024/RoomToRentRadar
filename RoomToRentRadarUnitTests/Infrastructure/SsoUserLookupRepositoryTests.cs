using RoomToRentRadar.Datastore.Sqlite.Configurations;
using RoomToRentRadar.Datastore.Sqlite.Context;
using RoomToRentRadar.Datastore.Sqlite.Repositories;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Infrastructure.Adapters.Mocks;

namespace RoomToRentRadarUnitTests.Infrastructure;

[TestFixture]
public class SsoUserLookupRepositoryTests
{
    private static readonly DateTime Now = new(2026, 12, 7, 10, 0, 0, DateTimeKind.Utc);

    [Test]
    public async Task SqliteUserRepository_GetBySsoSubjectIdAsync_FindsLinkedUserAndReturnsNullWhenMissing()
    {
        using var db = new SqliteDbContext(new SqliteSettings { ConnectionString = "Data Source=:memory:" });
        var repo = new SqliteUserRepository(db);

        var user = User.RegisterGoogle(
            email: "lookup@gmail.com",
            fullName: "Lookup User",
            ssoSubjectId: "google-sub-sqlite-1",
            role: UserRole.Student,
            phoneNumber: null,
            studentCode: null,
            isIctuHostedDomain: false,
            utcNow: Now);
        await repo.AddAsync(user);

        var found = await repo.GetBySsoSubjectIdAsync("google-sub-sqlite-1");
        var missing = await repo.GetBySsoSubjectIdAsync("non-existent-sub");

        Assert.Multiple(() =>
        {
            Assert.That(found, Is.Not.Null);
            Assert.That(found!.Id, Is.EqualTo(user.Id));
            Assert.That(found.AuthProvider, Is.EqualTo(AuthProvider.Google));
            Assert.That(missing, Is.Null);
        });
    }

    [Test]
    public async Task InMemoryUserRepository_GetBySsoSubjectIdAsync_MatchesSqliteBehavior()
    {
        var repo = new InMemoryUserRepository();
        var user = User.RegisterGoogle(
            email: "memlookup@gmail.com",
            fullName: "Mem User",
            ssoSubjectId: "google-sub-mem-1",
            role: UserRole.Student,
            phoneNumber: null,
            studentCode: null,
            isIctuHostedDomain: false,
            utcNow: Now);
        await repo.AddAsync(user);

        var found = await repo.GetBySsoSubjectIdAsync("google-sub-mem-1");
        var missing = await repo.GetBySsoSubjectIdAsync("non-existent-sub");

        Assert.Multiple(() =>
        {
            Assert.That(found, Is.Not.Null);
            Assert.That(found!.Id, Is.EqualTo(user.Id));
            Assert.That(missing, Is.Null);
        });
    }

    [Test]
    public async Task SqliteUserRepository_LegacyIctuSsoRow_MapsDefensivelyToGoogleAuthProvider()
    {
        using var db = new SqliteDbContext(new SqliteSettings { ConnectionString = "Data Source=:memory:" });
        var repo = new SqliteUserRepository(db);

        var conn = db.CreateOpenConnection();
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                INSERT INTO Users (
                    Id, Email, NormalizedEmail, FullName, PasswordHash, Role, AuthProvider,
                    SsoSubjectId, PhoneNumber, StudentCode, IsVerified, FailedLoginCount,
                    LockoutEndUtc, CreatedAtUtc, UpdatedAtUtc, SelectedCampusId, PreferredLanguage, Version
                ) VALUES (
                    'legacy-1', 'dtc225180@ictu.edu.vn', 'dtc225180@ictu.edu.vn', 'Legacy Student', NULL,
                    'Student', 'IctuSso', 'legacy-sub-1', NULL, 'DTC225180', 1, 0,
                    NULL, '2026-11-11T00:00:00.0000000Z', '2026-11-11T00:00:00.0000000Z', 'ICTU', 'en', 1
                );
                """;
            await cmd.ExecuteNonQueryAsync();
        }

        var loaded = await repo.GetBySsoSubjectIdAsync("legacy-sub-1");

        Assert.Multiple(() =>
        {
            Assert.That(loaded, Is.Not.Null);
            Assert.That(loaded!.AuthProvider, Is.EqualTo(AuthProvider.Google));
            Assert.That(loaded.StudentCode, Is.EqualTo("DTC225180"));
        });
    }
}
