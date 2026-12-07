using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using RoomToRentRadar.Datastore.Sqlite;
using RoomToRentRadar.Datastore.Sqlite.Configurations;
using RoomToRentRadar.Datastore.Sqlite.Context;
using RoomToRentRadar.Datastore.Sqlite.Repositories;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadarUnitTests.Infrastructure;

/// <summary>
/// US08 / T08.5 / UC-40 / BR-AUTH-03: SQLite read model of the pending-landlord queue, including the
/// <c>Landlord AND IsVerified = 0</c> filter, oldest-first ordering, paging and least-privilege projection.
/// </summary>
[TestFixture]
public class SqlitePendingLandlordReadRepositoryTests
{
    private static readonly SqliteSettings InMemorySettings = new() { ConnectionString = "Data Source=:memory:" };
    private static readonly DateTime BaseTime = new(2026, 11, 1, 8, 0, 0, DateTimeKind.Utc);

    private SqliteDbContext _dbContext = null!;
    private IPendingLandlordReadRepository _repository = null!;

    [SetUp]
    public void SetUp()
    {
        _dbContext = new SqliteDbContext(InMemorySettings);
        _repository = new SqlitePendingLandlordReadRepository(_dbContext);
    }

    [TearDown]
    public void TearDown() => _dbContext.Dispose();

    [Test]
    public async Task ListPendingAsync_ReturnsOnlyUnverifiedLandlordsOldestFirst()
    {
        InsertUser("ll-old", UserRole.Landlord, isVerified: false, BaseTime, phoneNumber: "0912345678");
        InsertUser("ll-new", UserRole.Landlord, isVerified: false, BaseTime.AddDays(1), phoneNumber: null);
        // Same CreatedAtUtc as ll-new: the Id tie-breaker must put ll-new first.
        InsertUser("ll-tie", UserRole.Landlord, isVerified: false, BaseTime.AddDays(1), phoneNumber: "0999999999");

        InsertUser("ll-verified", UserRole.Landlord, isVerified: true, BaseTime.AddDays(-1), phoneNumber: "0911111111");
        InsertUser("student-pending", UserRole.Student, isVerified: false, BaseTime.AddDays(-1), phoneNumber: null);
        InsertUser("admin-pending", UserRole.Admin, isVerified: false, BaseTime.AddDays(-1), phoneNumber: null);

        var page = await _repository.ListPendingAsync(pageNumber: 1, pageSize: 10);

        Assert.Multiple(() =>
        {
            Assert.That(page.TotalCount, Is.EqualTo(3), "only unverified landlords count");
            Assert.That(page.PageNumber, Is.EqualTo(1));
            Assert.That(page.PageSize, Is.EqualTo(10));
            Assert.That(page.Items.Select(item => item.Id),
                Is.EqualTo(new[] { "ll-old", "ll-new", "ll-tie" }));
            Assert.That(page.Items[0].FullName, Is.EqualTo("Chủ Trọ ll-old"));
            Assert.That(page.Items[0].Email, Is.EqualTo("ll-old@example.com"));
            Assert.That(page.Items[0].PhoneNumber, Is.EqualTo("0912345678"));
            Assert.That(page.Items[0].CreatedAtUtc, Is.EqualTo(BaseTime));
            Assert.That(page.Items[1].PhoneNumber, Is.Empty, "NULL PhoneNumber is projected as ''");
        });
    }

    [Test]
    public async Task ListPendingAsync_PagesWithTotalCountAndEmptyPageKeepsTotal()
    {
        InsertUser("ll-1", UserRole.Landlord, isVerified: false, BaseTime.AddMinutes(1));
        InsertUser("ll-2", UserRole.Landlord, isVerified: false, BaseTime.AddMinutes(2));
        InsertUser("ll-3", UserRole.Landlord, isVerified: false, BaseTime.AddMinutes(3));

        var firstPage = await _repository.ListPendingAsync(pageNumber: 1, pageSize: 2);
        var secondPage = await _repository.ListPendingAsync(pageNumber: 2, pageSize: 2);
        var outOfRangePage = await _repository.ListPendingAsync(pageNumber: 3, pageSize: 2);

        Assert.Multiple(() =>
        {
            Assert.That(firstPage.Items.Select(item => item.Id), Is.EqualTo(new[] { "ll-1", "ll-2" }));
            Assert.That(firstPage.TotalCount, Is.EqualTo(3));
            Assert.That(firstPage.PageNumber, Is.EqualTo(1));
            Assert.That(firstPage.PageSize, Is.EqualTo(2));

            Assert.That(secondPage.Items.Select(item => item.Id), Is.EqualTo(new[] { "ll-3" }));
            Assert.That(secondPage.TotalCount, Is.EqualTo(3));

            Assert.That(outOfRangePage.Items, Is.Empty);
            Assert.That(outOfRangePage.TotalCount, Is.EqualTo(3), "an out-of-range page keeps the real total");
            Assert.That(outOfRangePage.PageNumber, Is.EqualTo(3));
        });
    }

    [Test]
    public async Task ListPendingAsync_ZeroPageSize_ReturnsEmptyItemsWithTotalCount()
    {
        InsertUser("ll-1", UserRole.Landlord, isVerified: false, BaseTime);

        var page = await _repository.ListPendingAsync(pageNumber: 1, pageSize: 0);

        Assert.Multiple(() =>
        {
            Assert.That(page.Items, Is.Empty);
            Assert.That(page.TotalCount, Is.EqualTo(1));
            Assert.That(page.PageSize, Is.Zero);
        });
    }

    [Test]
    public async Task ListPendingAsync_ProjectionExposesNoSensitiveColumns()
    {
        // The seeded row carries credentials and an SSO subject; the read model must still only expose
        // the five least-privilege columns (GUARDRAILS 1.5.6).
        InsertUser("ll-with-secrets", UserRole.Landlord, isVerified: false, BaseTime);

        var row = (await _repository.ListPendingAsync(pageNumber: 1, pageSize: 10)).Items.Single();

        Assert.Multiple(() =>
        {
            Assert.That(row.Id, Is.EqualTo("ll-with-secrets"));
            Assert.That(
                typeof(PendingLandlordRow).GetProperties().Select(property => property.Name),
                Is.EquivalentTo(new[] { "Id", "FullName", "Email", "PhoneNumber", "CreatedAtUtc" }));
        });
    }

    [Test]
    public void DependencyInjection_AddSqliteDatastore_RegistersPendingLandlordReadPort()
    {
        var services = new ServiceCollection();
        services.AddSqliteDatastore(InMemorySettings);

        Assert.That(
            services.Single(d => d.ServiceType == typeof(IPendingLandlordReadRepository)).ImplementationType,
            Is.EqualTo(typeof(SqlitePendingLandlordReadRepository)));
    }

    private void InsertUser(
        string id,
        UserRole role,
        bool isVerified,
        DateTime createdAtUtc,
        string? phoneNumber = "0912345678")
    {
        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        using var cmd = lease.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Users (
                Id, Email, NormalizedEmail, FullName, PasswordHash, Role, AuthProvider,
                SsoSubjectId, PhoneNumber, StudentCode, IsVerified, FailedLoginCount,
                LockoutEndUtc, CreatedAtUtc, UpdatedAtUtc
            ) VALUES (
                @id, @email, @normalizedEmail, @fullName, 'hashed-password', @role, 'Local',
                'sso-subject', @phoneNumber, NULL, @isVerified, 0,
                NULL, @now, @now
            );
            """;
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@email", $"{id}@example.com");
        cmd.Parameters.AddWithValue("@normalizedEmail", $"{id}@example.com".ToUpperInvariant());
        cmd.Parameters.AddWithValue("@fullName", $"Chủ Trọ {id}");
        cmd.Parameters.AddWithValue("@role", role.ToString());
        cmd.Parameters.AddWithValue("@phoneNumber", (object?)phoneNumber ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@isVerified", isVerified ? 1 : 0);
        cmd.Parameters.AddWithValue("@now", createdAtUtc.ToString("O", CultureInfo.InvariantCulture));
        cmd.ExecuteNonQuery();
    }
}
