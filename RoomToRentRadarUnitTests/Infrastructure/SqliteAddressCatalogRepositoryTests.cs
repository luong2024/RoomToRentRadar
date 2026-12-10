using RoomToRentRadar.Datastore.Sqlite.Configurations;
using RoomToRentRadar.Datastore.Sqlite.Context;
using RoomToRentRadar.Datastore.Sqlite.Repositories;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadarUnitTests.Infrastructure;

/// <summary>
/// T08.8 / BR-ADDR-01..04: read-only repository over the seeded address catalog
/// (<c>docs/erd.md</c> §4.1b, migration 0016).
/// </summary>
[TestFixture]
public class SqliteAddressCatalogRepositoryTests
{
    private static readonly SqliteSettings InMemorySettings = new() { ConnectionString = "Data Source=:memory:" };

    [Test]
    public async Task ListProvinces_Returns34ActiveOrdered()
    {
        using var dbContext = new SqliteDbContext(InMemorySettings);
        IAddressCatalogRepository repository = new SqliteAddressCatalogRepository(dbContext);

        var provinces = await repository.ListProvincesAsync();

        Assert.Multiple(() =>
        {
            Assert.That(provinces, Has.Count.EqualTo(34));
            Assert.That(provinces.All(p => p.IsActive), Is.True);
            Assert.That(provinces.Select(p => p.SortOrder), Is.Ordered);
            Assert.That(provinces[0].Id, Is.EqualTo("01"));
            Assert.That(provinces[^1].Id, Is.EqualTo("96"));
        });
    }

    [Test]
    public async Task ListProvinces_OnlyListingSupported_ReturnsOnlyThaiNguyen()
    {
        using var dbContext = new SqliteDbContext(InMemorySettings);
        IAddressCatalogRepository repository = new SqliteAddressCatalogRepository(dbContext);

        var provinces = await repository.ListProvincesAsync(onlyListingSupported: true);

        Assert.That(provinces, Has.Count.EqualTo(1));
        Assert.Multiple(() =>
        {
            Assert.That(provinces[0].Id, Is.EqualTo("19"));
            Assert.That(provinces[0].IsListingSupported, Is.True);
            Assert.That(provinces[0].NameVi, Is.EqualTo("Tỉnh Thái Nguyên"));
        });
    }

    [Test]
    public async Task GetProvinceById_19_ReturnsThaiNguyen()
    {
        using var dbContext = new SqliteDbContext(InMemorySettings);
        IAddressCatalogRepository repository = new SqliteAddressCatalogRepository(dbContext);

        var province = await repository.GetProvinceByIdAsync("19");

        Assert.That(province, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(province!.NameVi, Is.EqualTo("Tỉnh Thái Nguyên"));
            Assert.That(province.ShortNameVi, Is.EqualTo("Thái Nguyên"));
            Assert.That(province.IsListingSupported, Is.True);
            Assert.That(province.IsActive, Is.True);
        });
    }

    [Test]
    public async Task GetProvinceById_MissingId_ReturnsNull()
    {
        using var dbContext = new SqliteDbContext(InMemorySettings);
        IAddressCatalogRepository repository = new SqliteAddressCatalogRepository(dbContext);

        Assert.That(await repository.GetProvinceByIdAsync("99"), Is.Null);
    }

    [Test]
    public async Task ListWardsByProvince_19_Returns92Ordered()
    {
        using var dbContext = new SqliteDbContext(InMemorySettings);
        IAddressCatalogRepository repository = new SqliteAddressCatalogRepository(dbContext);

        var wards = await repository.ListWardsByProvinceAsync("19");

        Assert.Multiple(() =>
        {
            Assert.That(wards, Has.Count.EqualTo(92));
            Assert.That(wards[0].Id, Is.EqualTo("01840"));
            Assert.That(wards[0].SortOrder, Is.EqualTo(1));
            Assert.That(wards[^1].Id, Is.EqualTo("05953"));
            Assert.That(wards[^1].SortOrder, Is.EqualTo(92));
            Assert.That(wards.Select(w => w.SortOrder), Is.Ordered);
            Assert.That(wards.Count(w => w.UnitType == "Ward"), Is.EqualTo(15));
            Assert.That(wards.Count(w => w.UnitType == "Commune"), Is.EqualTo(77));
        });
    }

    [Test]
    public async Task GetWardById_05455_ReturnsQuyetThang()
    {
        using var dbContext = new SqliteDbContext(InMemorySettings);
        IAddressCatalogRepository repository = new SqliteAddressCatalogRepository(dbContext);

        var ward = await repository.GetWardByIdAsync("05455");

        Assert.That(ward, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(ward!.NameVi, Is.EqualTo("Phường Quyết Thắng"));
            Assert.That(ward.ProvinceId, Is.EqualTo("19"));
            Assert.That(ward.UnitType, Is.EqualTo("Ward"));
        });
    }

    [Test]
    public async Task ListHamletsByWard_05455_Returns3()
    {
        using var dbContext = new SqliteDbContext(InMemorySettings);
        IAddressCatalogRepository repository = new SqliteAddressCatalogRepository(dbContext);

        var hamlets = await repository.ListHamletsByWardAsync("05455");

        Assert.That(hamlets, Has.Count.EqualTo(3));
        Assert.That(hamlets.Select(h => h.SortOrder), Is.Ordered);
    }

    [Test]
    public async Task ListHamletsByWard_KindStreet_ReturnsOnlyStreets()
    {
        using var dbContext = new SqliteDbContext(InMemorySettings);
        IAddressCatalogRepository repository = new SqliteAddressCatalogRepository(dbContext);

        var streets = await repository.ListHamletsByWardAsync("05455", AddressSubdivisionKind.Street);

        Assert.Multiple(() =>
        {
            Assert.That(streets, Has.Count.EqualTo(2));
            Assert.That(streets.All(h => h.Kind == AddressSubdivisionKind.Street), Is.True);
        });
    }

    [Test]
    public async Task GetHamletById_Z115_ReturnsStreet()
    {
        using var dbContext = new SqliteDbContext(InMemorySettings);
        IAddressCatalogRepository repository = new SqliteAddressCatalogRepository(dbContext);

        var hamlet = await repository.GetHamletByIdAsync("05455-STR-Z115");

        Assert.That(hamlet, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(hamlet!.NameVi, Is.EqualTo("Đường Z115"));
            Assert.That(hamlet.Kind, Is.EqualTo(AddressSubdivisionKind.Street));
            Assert.That(hamlet.WardId, Is.EqualTo("05455"));
        });
    }

    [Test]
    public async Task ListHamletsByWard_UnknownWard_ReturnsEmpty()
    {
        using var dbContext = new SqliteDbContext(InMemorySettings);
        IAddressCatalogRepository repository = new SqliteAddressCatalogRepository(dbContext);

        Assert.That(await repository.ListHamletsByWardAsync("99999"), Is.Empty);
    }

    [Test]
    public async Task GetCatalogVersion_ReturnsVersionSourceAndCounts()
    {
        using var dbContext = new SqliteDbContext(InMemorySettings);
        IAddressCatalogRepository repository = new SqliteAddressCatalogRepository(dbContext);

        var version = await repository.GetCatalogVersionAsync();

        Assert.Multiple(() =>
        {
            Assert.That(version.Version, Is.EqualTo("2025.07-QD19-v1"));
            Assert.That(version.EffectiveDate, Is.EqualTo(new DateOnly(2025, 7, 1)));
            Assert.That(version.Source, Does.Contain("19/2025"));
            Assert.That(version.ProvinceCount, Is.EqualTo(34));
            Assert.That(version.WardCount, Is.EqualTo(92));
            Assert.That(version.HamletCount, Is.EqualTo(13));
        });
    }
}
