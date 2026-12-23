using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Context;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.ValueObjects;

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

    [Test]
    public async Task CreateAndGetById_AtMaxCostAmountVnd_RoundTripsExactValuesWithoutPrecisionLoss()
    {
        var tenantId = Guid.NewGuid();
        var max = RentalCostBreakdown.MaxCostAmountVnd;
        var estimate = RentalCostEstimate.Create(
            tenantId: tenantId,
            monthlyRent: max,
            electricityCost: max,
            waterCost: max,
            internetCost: max,
            serviceFee: max,
            otherMonthlyFee: max,
            securityDeposit: max,
            movingFee: max,
            otherUpfrontFee: max,
            title: "Boundary Max VND");

        await _repository.CreateAsync(estimate);
        var loaded = await _repository.GetByIdAsync(tenantId, estimate.Id);

        Assert.That(loaded, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(loaded!.MonthlyRent, Is.EqualTo(max));
            Assert.That(loaded.ElectricityCost, Is.EqualTo(max));
            Assert.That(loaded.WaterCost, Is.EqualTo(max));
            Assert.That(loaded.InternetCost, Is.EqualTo(max));
            Assert.That(loaded.ServiceFee, Is.EqualTo(max));
            Assert.That(loaded.OtherMonthlyFee, Is.EqualTo(max));
            Assert.That(loaded.SecurityDeposit, Is.EqualTo(max));
            Assert.That(loaded.MovingFee, Is.EqualTo(max));
            Assert.That(loaded.OtherUpfrontFee, Is.EqualTo(max));
            Assert.That(loaded.TotalMonthlyCost, Is.EqualTo(6_000_000_000m));
            Assert.That(loaded.TotalUpfrontCost, Is.EqualTo(3_000_000_000m));
        });
    }

    [Test]
    public async Task CountAndContinuationTokenPagination_ReturnsOrderedPagesAndRejectsMalformedToken()
    {
        var tenantId = Guid.NewGuid();
        var otherTenantId = Guid.NewGuid();
        var baseTime = new DateTimeOffset(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);

        var createdIds = new List<Guid>();
        for (var i = 0; i < 5; i++)
        {
            var est = RentalCostEstimate.Create(
                tenantId: tenantId,
                monthlyRent: 2_000_000m + i * 100_000m,
                title: $"Est {i}",
                nowUtc: baseTime.AddMinutes(i));
            await _repository.CreateAsync(est);
            createdIds.Add(est.Id);
        }

        await _repository.CreateAsync(RentalCostEstimate.Create(tenantId: otherTenantId, monthlyRent: 5_000_000m));

        var count = await _repository.CountByTenantIdAsync(tenantId);
        var page1 = await _repository.GetPageByTenantIdAsync(tenantId, pageSize: 2);
        var page2 = await _repository.GetPageByTenantIdAsync(tenantId, pageSize: 2, continuationToken: page1.ContinuationToken);
        var page3 = await _repository.GetPageByTenantIdAsync(tenantId, pageSize: 2, continuationToken: page2.ContinuationToken);

        var expected = createdIds.AsEnumerable().Reverse().ToList();
        var actual = page1.Items.Concat(page2.Items).Concat(page3.Items).Select(x => x.Id).ToList();

        Assert.Multiple(() =>
        {
            Assert.That(count, Is.EqualTo(5));
            Assert.That(page1.Items, Has.Count.EqualTo(2));
            Assert.That(page1.HasMore, Is.True);
            Assert.That(page1.ContinuationToken, Is.Not.Null.And.Not.Empty);
            Assert.That(page2.Items, Has.Count.EqualTo(2));
            Assert.That(page2.HasMore, Is.True);
            Assert.That(page3.Items, Has.Count.EqualTo(1));
            Assert.That(page3.HasMore, Is.False);
            Assert.That(page3.ContinuationToken, Is.Null);
            Assert.That(actual, Is.EqualTo(expected));
        });

        var invalidEx = Assert.ThrowsAsync<RequestValidationException>(() =>
            _repository.GetPageByTenantIdAsync(tenantId, pageSize: 2, continuationToken: "!!!invalid-token!!!"));
        Assert.That(invalidEx!.Errors.ContainsKey("continuationToken"), Is.True);
    }
}
