using System.Net;
using Microsoft.Azure.Cosmos;
using Moq;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Context;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Exceptions;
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
            Assert.That(page1.TotalCount, Is.EqualTo(5));
            Assert.That(page1.HasMore, Is.True);
            Assert.That(page1.ContinuationToken, Is.Not.Null.And.Not.Empty);
            Assert.That(page2.Items, Has.Count.EqualTo(2));
            Assert.That(page2.TotalCount, Is.EqualTo(5));
            Assert.That(page2.HasMore, Is.True);
            Assert.That(page3.Items, Has.Count.EqualTo(1));
            Assert.That(page3.TotalCount, Is.EqualTo(5));
            Assert.That(page3.HasMore, Is.False);
            Assert.That(page3.ContinuationToken, Is.Null);
            Assert.That(actual, Is.EqualTo(expected));
        });

        var invalidEx = Assert.ThrowsAsync<RequestValidationException>(() =>
            _repository.GetPageByTenantIdAsync(tenantId, pageSize: 2, continuationToken: "!!!invalid-token!!!"));
        Assert.That(invalidEx!.Errors.ContainsKey("continuationToken"), Is.True);
    }

    [Test]
    public async Task CreateWithQuotaAsync_ConcurrentRequestsAt49Estimates_EnforcesAtomicQuotaAndDeleteFreesSlot()
    {
        var tenantId = Guid.NewGuid();
        Guid? firstCreatedId = null;

        for (var i = 0; i < RentalCostEstimate.MaxEstimatesPerTenant - 1; i++)
        {
            var est = RentalCostEstimate.Create(
                tenantId: tenantId,
                monthlyRent: 1_500_000m + i * 1_000m,
                title: $"Seed {i}");
            await _repository.CreateWithQuotaAsync(est, RentalCostEstimate.MaxEstimatesPerTenant);
            firstCreatedId ??= est.Id;
        }

        // Deterministically align both concurrent creates on the same quota ETag before entering the batch lock.
        var inMemoryContainer = (InMemoryCosmosContainer<RentalCostEstimateDocument>)_dbContext.RentalCostEstimates;
        var arrivedCount = 0;
        var bothArrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        inMemoryContainer.OnBeforeBatchAsync = async _ =>
        {
            var current = Interlocked.Increment(ref arrivedCount);
            if (current <= 2)
            {
                if (current == 2)
                {
                    bothArrived.TrySetResult();
                }

                await bothArrived.Task.WaitAsync(TimeSpan.FromSeconds(5));
            }
        };

        var candidateA = RentalCostEstimate.Create(tenantId: tenantId, monthlyRent: 2_000_000m, title: "Concurrent A");
        var candidateB = RentalCostEstimate.Create(tenantId: tenantId, monthlyRent: 2_100_000m, title: "Concurrent B");

        try
        {
            var outcomes = await Task.WhenAll(
                TryCreateWithQuotaAsync(candidateA),
                TryCreateWithQuotaAsync(candidateB));

            Assert.Multiple(() =>
            {
                Assert.That(outcomes.Count(o => o.Succeeded), Is.EqualTo(1));
                Assert.That(outcomes.Count(o => o.Exception is RentalCostEstimateQuotaExceededException), Is.EqualTo(1));
            });
        }
        finally
        {
            inMemoryContainer.OnBeforeBatchAsync = null;
        }

        var countAfterConcurrent = await _repository.CountByTenantIdAsync(tenantId);
        var allItems = await _repository.GetByTenantIdAsync(tenantId);
        var firstPage = await _repository.GetPageByTenantIdAsync(tenantId, pageSize: 50);

        Assert.Multiple(() =>
        {
            Assert.That(countAfterConcurrent, Is.EqualTo(RentalCostEstimate.MaxEstimatesPerTenant));
            Assert.That(allItems, Has.Count.EqualTo(RentalCostEstimate.MaxEstimatesPerTenant));
            Assert.That(firstPage.Items, Has.Count.EqualTo(RentalCostEstimate.MaxEstimatesPerTenant));
            Assert.That(firstPage.TotalCount, Is.EqualTo(RentalCostEstimate.MaxEstimatesPerTenant));
            Assert.That(firstPage.HasMore, Is.False);
        });

        var deleted = await _repository.DeleteAsync(tenantId, firstCreatedId!.Value);
        var countAfterDelete = await _repository.CountByTenantIdAsync(tenantId);

        Assert.Multiple(() =>
        {
            Assert.That(deleted, Is.True);
            Assert.That(countAfterDelete, Is.EqualTo(RentalCostEstimate.MaxEstimatesPerTenant - 1));
        });

        var replacement = RentalCostEstimate.Create(tenantId: tenantId, monthlyRent: 2_200_000m, title: "Replacement 50th");
        var savedReplacement = await _repository.CreateWithQuotaAsync(replacement, RentalCostEstimate.MaxEstimatesPerTenant);
        var finalCount = await _repository.CountByTenantIdAsync(tenantId);

        Assert.Multiple(() =>
        {
            Assert.That(savedReplacement.Id, Is.EqualTo(replacement.Id));
            Assert.That(finalCount, Is.EqualTo(RentalCostEstimate.MaxEstimatesPerTenant));
        });
    }

    [Test]
    public async Task GetPageByTenantIdAsync_With45EstimatesAndPageSize20_ReturnsTotalCount45OnEveryPage()
    {
        var tenantId = Guid.NewGuid();
        var baseTime = new DateTimeOffset(2026, 12, 23, 10, 0, 0, TimeSpan.Zero);

        for (var i = 0; i < 45; i++)
        {
            var est = RentalCostEstimate.Create(
                tenantId: tenantId,
                monthlyRent: 1_500_000m + i * 1_000m,
                title: $"Est {i}",
                nowUtc: baseTime.AddSeconds(i));
            await _repository.CreateWithQuotaAsync(est, RentalCostEstimate.MaxEstimatesPerTenant);
        }

        var page1 = await _repository.GetPageByTenantIdAsync(tenantId, pageSize: 20);
        var page2 = await _repository.GetPageByTenantIdAsync(tenantId, pageSize: 20, continuationToken: page1.ContinuationToken);
        var page3 = await _repository.GetPageByTenantIdAsync(tenantId, pageSize: 20, continuationToken: page2.ContinuationToken);

        Assert.Multiple(() =>
        {
            Assert.That(page1.Items, Has.Count.EqualTo(20));
            Assert.That(page1.TotalCount, Is.EqualTo(45));
            Assert.That(page1.HasMore, Is.True);

            Assert.That(page2.Items, Has.Count.EqualTo(20));
            Assert.That(page2.TotalCount, Is.EqualTo(45));
            Assert.That(page2.HasMore, Is.True);

            Assert.That(page3.Items, Has.Count.EqualTo(5));
            Assert.That(page3.TotalCount, Is.EqualTo(45));
            Assert.That(page3.HasMore, Is.False);
            Assert.That(page3.ContinuationToken, Is.Null);
        });
    }

    [Test]
    public void GetPageByTenantIdAsync_WhenSuppliedTokenTriggersContinuationBadRequest_ThrowsRequestValidationException()
    {
        var tenantId = Guid.NewGuid();
        var repository = CreateRepositoryWithFaultingQueryPage(
            new CosmosException(
                "The continuation token specified in the request is malformed.",
                HttpStatusCode.BadRequest,
                0,
                Guid.NewGuid().ToString("N"),
                1.0));

        var ex = Assert.ThrowsAsync<RequestValidationException>(() =>
            repository.GetPageByTenantIdAsync(tenantId, pageSize: 20, continuationToken: "malformed-token"));

        Assert.That(ex!.Errors.ContainsKey("continuationToken"), Is.True);
    }

    [Test]
    public void GetPageByTenantIdAsync_WhenNoTokenSuppliedAndCosmosThrowsBadRequest_RethrowsCosmosException()
    {
        var tenantId = Guid.NewGuid();
        var repository = CreateRepositoryWithFaultingQueryPage(
            new CosmosException(
                "The order by query does not have a corresponding composite index that it can be served from.",
                HttpStatusCode.BadRequest,
                0,
                Guid.NewGuid().ToString("N"),
                1.0));

        var ex = Assert.ThrowsAsync<CosmosException>(() =>
            repository.GetPageByTenantIdAsync(tenantId, pageSize: 20, continuationToken: null));

        Assert.That(ex!.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public void GetPageByTenantIdAsync_WhenTokenSuppliedButCosmosBadRequestIsUnrelated_RethrowsCosmosException()
    {
        var tenantId = Guid.NewGuid();
        var repository = CreateRepositoryWithFaultingQueryPage(
            new CosmosException(
                "The order by query does not have a corresponding composite index that it can be served from.",
                HttpStatusCode.BadRequest,
                0,
                Guid.NewGuid().ToString("N"),
                1.0));

        var ex = Assert.ThrowsAsync<CosmosException>(() =>
            repository.GetPageByTenantIdAsync(tenantId, pageSize: 20, continuationToken: "valid-token"));

        Assert.That(ex!.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    private async Task<(bool Succeeded, Exception? Exception)> TryCreateWithQuotaAsync(RentalCostEstimate estimate)
    {
        try
        {
            await _repository.CreateWithQuotaAsync(estimate, RentalCostEstimate.MaxEstimatesPerTenant);
            return (true, null);
        }
        catch (Exception ex)
        {
            return (false, ex);
        }
    }

    private static CosmosRentalCostEstimateRepository CreateRepositoryWithFaultingQueryPage(CosmosException exception)
    {
        var containerMock = new Mock<ICosmosContainer<RentalCostEstimateDocument>>();
        containerMock
            .Setup(c => c.QueryPageAsync(
                It.IsAny<CosmosReadQuery<RentalCostEstimateDocument>>(),
                It.IsAny<int>(),
                It.IsAny<string?>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(exception);

        var providerMock = new Mock<IRentalCostEstimatesContainerProvider>();
        providerMock
            .Setup(p => p.EnsureRentalCostEstimatesContainerAsync(It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        providerMock
            .SetupGet(p => p.RentalCostEstimates)
            .Returns(containerMock.Object);

        return new CosmosRentalCostEstimateRepository(providerMock.Object);
    }
}
