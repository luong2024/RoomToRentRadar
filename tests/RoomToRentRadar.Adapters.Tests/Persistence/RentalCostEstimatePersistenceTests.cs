using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Context;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Adapters.Tests.Persistence;

[TestFixture]
public class RentalCostEstimatePersistenceTests
{
    private CosmosDbContext _dbContext = null!;
    private CosmosRentalCostEstimateRepository _repository = null!;

    [SetUp]
    public void SetUp()
    {
        _dbContext = CosmosDbContext.CreateInMemory();
        _repository = new CosmosRentalCostEstimateRepository(_dbContext);
    }

    [TearDown]
    public void TearDown()
    {
        _dbContext.Dispose();
    }

    [Test]
    public async Task CreateGetByIdListAndDelete_RoundTrip_PreservesInputsTotalsAndOrder()
    {
        var tenantId = Guid.NewGuid();
        var t1 = new DateTimeOffset(2026, 12, 23, 8, 0, 0, TimeSpan.Zero);
        var t2 = t1.AddMinutes(5);

        var older = RentalCostEstimate.Create(
            tenantId: tenantId,
            monthlyRent: 2_000_000m,
            electricityCost: 150_000m,
            waterCost: 80_000m,
            securityDeposit: 2_000_000m,
            title: "Older Room",
            roomId: "room-1",
            nowUtc: t1);

        var newer = RentalCostEstimate.Create(
            tenantId: tenantId,
            monthlyRent: 3_000_000m,
            internetCost: 100_000m,
            serviceFee: 50_000m,
            otherMonthlyFee: 20_000m,
            movingFee: 300_000m,
            otherUpfrontFee: 100_000m,
            title: "Newer Room",
            roomId: "room-2",
            nowUtc: t2);

        await _repository.CreateAsync(older);
        await _repository.CreateAsync(newer);

        var fetched = await _repository.GetByIdAsync(tenantId, older.Id);
        Assert.That(fetched, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(fetched!.Id, Is.EqualTo(older.Id));
            Assert.That(fetched.TenantId, Is.EqualTo(tenantId));
            Assert.That(fetched.Title, Is.EqualTo("Older Room"));
            Assert.That(fetched.RoomId, Is.EqualTo("room-1"));
            Assert.That(fetched.MonthlyRent, Is.EqualTo(2_000_000m));
            Assert.That(fetched.ElectricityCost, Is.EqualTo(150_000m));
            Assert.That(fetched.WaterCost, Is.EqualTo(80_000m));
            Assert.That(fetched.InternetCost, Is.EqualTo(0m));
            Assert.That(fetched.SecurityDeposit, Is.EqualTo(2_000_000m));
            Assert.That(fetched.TotalMonthlyCost, Is.EqualTo(2_230_000m));
            Assert.That(fetched.TotalUpfrontCost, Is.EqualTo(2_000_000m));
            Assert.That(fetched.CreatedAt, Is.EqualTo(t1));
            Assert.That(fetched.UpdatedAt, Is.EqualTo(t1));
        });

        var list = await _repository.GetByTenantIdAsync(tenantId);
        Assert.That(list.Select(x => x.Id), Is.EqualTo(new[] { newer.Id, older.Id }));

        var deleted = await _repository.DeleteAsync(tenantId, older.Id);
        var afterDelete = await _repository.GetByIdAsync(tenantId, older.Id);

        Assert.Multiple(() =>
        {
            Assert.That(deleted, Is.True);
            Assert.That(afterDelete, Is.Null);
        });
    }

    [Test]
    public async Task CrossTenantAccess_CannotReadListOrDeleteOtherTenantsEstimate()
    {
        var tenantA = Guid.NewGuid();
        var tenantB = Guid.NewGuid();

        var estimateA = RentalCostEstimate.Create(
            tenantId: tenantA,
            monthlyRent: 2_500_000m,
            securityDeposit: 2_500_000m,
            title: "Tenant A Estimate");

        await _repository.CreateAsync(estimateA);

        var listForB = await _repository.GetByTenantIdAsync(tenantB);
        var readByB = await _repository.GetByIdAsync(tenantB, estimateA.Id);
        var deleteByB = await _repository.DeleteAsync(tenantB, estimateA.Id);
        var stillExistsForA = await _repository.GetByIdAsync(tenantA, estimateA.Id);

        Assert.Multiple(() =>
        {
            Assert.That(listForB, Is.Empty);
            Assert.That(readByB, Is.Null);
            Assert.That(deleteByB, Is.False);
            Assert.That(stillExistsForA, Is.Not.Null);
        });
    }
}
