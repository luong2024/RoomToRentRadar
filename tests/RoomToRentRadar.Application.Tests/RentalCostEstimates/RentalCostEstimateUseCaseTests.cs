using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Application.UseCases.RentalCostEstimates;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Application.Tests.RentalCostEstimates;

[TestFixture]
public class RentalCostEstimateUseCaseTests
{
    private FakeRentalCostEstimateRepository _repository = null!;
    private MutableTimeProvider _timeProvider = null!;

    private CalculateRentalCostUseCase _calculateUseCase = null!;
    private CreateRentalCostEstimateUseCase _createUseCase = null!;
    private GetMyRentalCostEstimatesUseCase _getMyUseCase = null!;
    private GetRentalCostEstimateByIdUseCase _getByIdUseCase = null!;
    private DeleteRentalCostEstimateUseCase _deleteUseCase = null!;

    [SetUp]
    public void SetUp()
    {
        _repository = new FakeRentalCostEstimateRepository();
        _timeProvider = new MutableTimeProvider(new DateTimeOffset(2026, 12, 23, 8, 0, 0, TimeSpan.Zero));

        _calculateUseCase = new CalculateRentalCostUseCase();
        _createUseCase = new CreateRentalCostEstimateUseCase(_repository, _timeProvider);
        _getMyUseCase = new GetMyRentalCostEstimatesUseCase(_repository);
        _getByIdUseCase = new GetRentalCostEstimateByIdUseCase(_repository);
        _deleteUseCase = new DeleteRentalCostEstimateUseCase(_repository);
    }

    [Test]
    public void Calculate_WithOmittedOptionalCosts_NormalizesToZeroAndSeparatesTotals()
    {
        var result = _calculateUseCase.Execute(new RentalCostCalculationCommand(
            MonthlyRent: 2_000_000m,
            ElectricityCost: 200_000m,
            SecurityDeposit: 4_000_000m));

        Assert.Multiple(() =>
        {
            Assert.That(result.MonthlyRent, Is.EqualTo(2_000_000m));
            Assert.That(result.ElectricityCost, Is.EqualTo(200_000m));
            Assert.That(result.WaterCost, Is.EqualTo(0m));
            Assert.That(result.InternetCost, Is.EqualTo(0m));
            Assert.That(result.ServiceFee, Is.EqualTo(0m));
            Assert.That(result.OtherMonthlyFee, Is.EqualTo(0m));
            Assert.That(result.SecurityDeposit, Is.EqualTo(4_000_000m));
            Assert.That(result.MovingFee, Is.EqualTo(0m));
            Assert.That(result.OtherUpfrontFee, Is.EqualTo(0m));
            Assert.That(result.TotalMonthlyCost, Is.EqualTo(2_200_000m));
            Assert.That(result.TotalUpfrontCost, Is.EqualTo(4_000_000m));
            Assert.That(_repository.Items, Is.Empty);
        });
    }

    [Test]
    public void Calculate_WithNullCommand_ThrowsRequestValidationException()
    {
        var ex = Assert.Throws<RequestValidationException>(() => _calculateUseCase.Execute(null!));
        Assert.That(ex!.Errors.ContainsKey("request"), Is.True);
    }

    [Test]
    public async Task Create_PersistsNormalizedInputsAndTotalsScopedToTenant()
    {
        var tenantId = Guid.NewGuid();
        var created = await _createUseCase.ExecuteAsync(
            tenantId,
            new CreateRentalCostEstimateCommand(
                MonthlyRent: 3_000_000m,
                ElectricityCost: 300_000m,
                WaterCost: 100_000m,
                SecurityDeposit: 3_000_000m,
                MovingFee: 250_000m,
                Title: "  Room Near Campus  ",
                RoomId: "  room-99  "));

        Assert.Multiple(() =>
        {
            Assert.That(created.Id, Is.Not.EqualTo(Guid.Empty));
            Assert.That(created.TenantId, Is.EqualTo(tenantId));
            Assert.That(created.Title, Is.EqualTo("Room Near Campus"));
            Assert.That(created.RoomId, Is.EqualTo("room-99"));
            Assert.That(created.InternetCost, Is.EqualTo(0m));
            Assert.That(created.ServiceFee, Is.EqualTo(0m));
            Assert.That(created.OtherMonthlyFee, Is.EqualTo(0m));
            Assert.That(created.OtherUpfrontFee, Is.EqualTo(0m));
            Assert.That(created.TotalMonthlyCost, Is.EqualTo(3_400_000m));
            Assert.That(created.TotalUpfrontCost, Is.EqualTo(3_250_000m));
            Assert.That(created.CreatedAt, Is.EqualTo(_timeProvider.GetUtcNow()));
            Assert.That(created.UpdatedAt, Is.EqualTo(_timeProvider.GetUtcNow()));
            Assert.That(_repository.Items, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task GetMyEstimates_ReturnsOnlyTenantItemsOrderedByCreatedAtDescending()
    {
        var tenantA = Guid.NewGuid();
        var tenantB = Guid.NewGuid();

        var first = await _createUseCase.ExecuteAsync(
            tenantA,
            new CreateRentalCostEstimateCommand(MonthlyRent: 1_500_000m, Title: "First"));

        _timeProvider.Advance(TimeSpan.FromMinutes(10));
        await _createUseCase.ExecuteAsync(
            tenantB,
            new CreateRentalCostEstimateCommand(MonthlyRent: 9_000_000m, Title: "Other Tenant"));

        _timeProvider.Advance(TimeSpan.FromMinutes(10));
        var second = await _createUseCase.ExecuteAsync(
            tenantA,
            new CreateRentalCostEstimateCommand(MonthlyRent: 2_500_000m, Title: "Second"));

        var list = await _getMyUseCase.ExecuteAsync(tenantA);

        Assert.Multiple(() =>
        {
            Assert.That(list.TotalCount, Is.EqualTo(2));
            Assert.That(list.Items.Select(i => i.Id), Is.EqualTo(new[] { second.Id, first.Id }));
        });
    }

    [Test]
    public async Task GetByIdAndDelete_EnforcesTenantOwnershipIsolation()
    {
        var ownerId = Guid.NewGuid();
        var otherTenantId = Guid.NewGuid();

        var created = await _createUseCase.ExecuteAsync(
            ownerId,
            new CreateRentalCostEstimateCommand(MonthlyRent: 2_200_000m, SecurityDeposit: 2_200_000m));

        Assert.ThrowsAsync<RentalCostEstimateNotFoundException>(() =>
            _getByIdUseCase.ExecuteAsync(otherTenantId, created.Id.ToString("D")));

        Assert.ThrowsAsync<RentalCostEstimateNotFoundException>(() =>
            _deleteUseCase.ExecuteAsync(otherTenantId, created.Id.ToString("D")));

        var fetched = await _getByIdUseCase.ExecuteAsync(ownerId, created.Id.ToString("D"));
        Assert.That(fetched.Id, Is.EqualTo(created.Id));

        await _deleteUseCase.ExecuteAsync(ownerId, created.Id.ToString("D"));
        Assert.ThrowsAsync<RentalCostEstimateNotFoundException>(() =>
            _getByIdUseCase.ExecuteAsync(ownerId, created.Id.ToString("D")));
    }

    [Test]
    public void GetByIdAndDelete_WhenEstimateIdIsMalformed_ThrowsNotFound()
    {
        var tenantId = Guid.NewGuid();

        Assert.Multiple(() =>
        {
            Assert.ThrowsAsync<RentalCostEstimateNotFoundException>(() =>
                _getByIdUseCase.ExecuteAsync(tenantId, "not-a-guid"));
            Assert.ThrowsAsync<RentalCostEstimateNotFoundException>(() =>
                _deleteUseCase.ExecuteAsync(tenantId, "not-a-guid"));
        });
    }

    [Test]
    public async Task Create_WhenTenantReachesMaxQuota_ThrowsRentalCostEstimateQuotaExceededException()
    {
        var tenantId = Guid.NewGuid();
        for (var i = 0; i < RentalCostEstimate.MaxEstimatesPerTenant; i++)
        {
            await _createUseCase.ExecuteAsync(
                tenantId,
                new CreateRentalCostEstimateCommand(MonthlyRent: 1_500_000m + i, Title: $"Estimate {i}"));
        }

        Assert.ThrowsAsync<RentalCostEstimateQuotaExceededException>(() =>
            _createUseCase.ExecuteAsync(
                tenantId,
                new CreateRentalCostEstimateCommand(MonthlyRent: 2_000_000m, Title: "Overflow")));
    }

    [Test]
    public async Task GetMyEstimates_WithPaginationAndContinuationToken_TraversesAllPagesInOrder()
    {
        var tenantId = Guid.NewGuid();
        var createdIds = new List<Guid>();
        for (var i = 0; i < 5; i++)
        {
            var created = await _createUseCase.ExecuteAsync(
                tenantId,
                new CreateRentalCostEstimateCommand(MonthlyRent: 1_000_000m + i * 100_000m, Title: $"Item {i}"));
            createdIds.Add(created.Id);
            _timeProvider.Advance(TimeSpan.FromMinutes(1));
        }

        var page1 = await _getMyUseCase.ExecuteAsync(tenantId, pageSize: 2);
        var page2 = await _getMyUseCase.ExecuteAsync(tenantId, pageSize: 2, continuationToken: page1.ContinuationToken);
        var page3 = await _getMyUseCase.ExecuteAsync(tenantId, pageSize: 2, continuationToken: page2.ContinuationToken);

        var expectedOrder = createdIds.AsEnumerable().Reverse().ToList();
        var actualOrder = page1.Items.Concat(page2.Items).Concat(page3.Items).Select(x => x.Id).ToList();

        Assert.Multiple(() =>
        {
            Assert.That(page1.Items, Has.Count.EqualTo(2));
            Assert.That(page1.TotalCount, Is.EqualTo(5));
            Assert.That(page1.HasMore, Is.True);
            Assert.That(page1.ContinuationToken, Is.Not.Null.And.Not.Empty);

            Assert.That(page2.Items, Has.Count.EqualTo(2));
            Assert.That(page2.TotalCount, Is.EqualTo(5));
            Assert.That(page2.HasMore, Is.True);
            Assert.That(page2.ContinuationToken, Is.Not.Null.And.Not.Empty);

            Assert.That(page3.Items, Has.Count.EqualTo(1));
            Assert.That(page3.TotalCount, Is.EqualTo(5));
            Assert.That(page3.HasMore, Is.False);
            Assert.That(page3.ContinuationToken, Is.Null);

            Assert.That(actualOrder, Is.EqualTo(expectedOrder));
        });
    }

    [Test]
    public async Task Create_ConcurrentRequestsAt49Estimates_AllowsOnlyOneAndDeleteFreesSlot()
    {
        var tenantId = Guid.NewGuid();
        Guid? firstCreatedId = null;

        for (var i = 0; i < RentalCostEstimate.MaxEstimatesPerTenant - 1; i++)
        {
            var created = await _createUseCase.ExecuteAsync(
                tenantId,
                new CreateRentalCostEstimateCommand(MonthlyRent: 1_500_000m + i, Title: $"Seed {i}"));
            firstCreatedId ??= created.Id;
        }

        var tasks = new[]
        {
            Task.Run(() => _createUseCase.ExecuteAsync(
                tenantId,
                new CreateRentalCostEstimateCommand(MonthlyRent: 2_000_000m, Title: "Concurrent A"))),
            Task.Run(() => _createUseCase.ExecuteAsync(
                tenantId,
                new CreateRentalCostEstimateCommand(MonthlyRent: 2_100_000m, Title: "Concurrent B")))
        };

        var outcomes = await Task.WhenAll(tasks.Select(async t =>
        {
            try
            {
                var dto = await t;
                return (Succeeded: true, Exception: (Exception?)null, Dto: (RentalCostEstimateDto?)dto);
            }
            catch (Exception ex)
            {
                return (Succeeded: false, Exception: (Exception?)ex, Dto: (RentalCostEstimateDto?)null);
            }
        }));

        Assert.Multiple(() =>
        {
            Assert.That(outcomes.Count(o => o.Succeeded), Is.EqualTo(1));
            Assert.That(outcomes.Count(o => o.Exception is RentalCostEstimateQuotaExceededException), Is.EqualTo(1));
            Assert.That(_repository.Items.Count(e => e.TenantId == tenantId), Is.EqualTo(RentalCostEstimate.MaxEstimatesPerTenant));
        });

        await _deleteUseCase.ExecuteAsync(tenantId, firstCreatedId!.Value.ToString("D"));

        var replacement = await _createUseCase.ExecuteAsync(
            tenantId,
            new CreateRentalCostEstimateCommand(MonthlyRent: 2_200_000m, Title: "Replacement 50th"));

        Assert.Multiple(() =>
        {
            Assert.That(replacement.Id, Is.Not.EqualTo(Guid.Empty));
            Assert.That(_repository.Items.Count(e => e.TenantId == tenantId), Is.EqualTo(RentalCostEstimate.MaxEstimatesPerTenant));
        });
    }

    [Test]
    public async Task GetMyEstimates_With45EstimatesAndPageSize20_ReturnsTotalCount45OnEveryPage()
    {
        var tenantId = Guid.NewGuid();
        for (var i = 0; i < 45; i++)
        {
            await _createUseCase.ExecuteAsync(
                tenantId,
                new CreateRentalCostEstimateCommand(MonthlyRent: 1_500_000m + i * 1_000m, Title: $"Item {i}"));
            _timeProvider.Advance(TimeSpan.FromSeconds(1));
        }

        var page1 = await _getMyUseCase.ExecuteAsync(tenantId, pageSize: 20);
        var page2 = await _getMyUseCase.ExecuteAsync(tenantId, pageSize: 20, continuationToken: page1.ContinuationToken);
        var page3 = await _getMyUseCase.ExecuteAsync(tenantId, pageSize: 20, continuationToken: page2.ContinuationToken);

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

    [TestCase(0)]
    [TestCase(-5)]
    [TestCase(51)]
    public void GetMyEstimates_WhenPageSizeOutOfRange_ThrowsRequestValidationException(int invalidPageSize)
    {
        var ex = Assert.ThrowsAsync<RequestValidationException>(() =>
            _getMyUseCase.ExecuteAsync(Guid.NewGuid(), pageSize: invalidPageSize));

        Assert.That(ex!.Errors.ContainsKey("pageSize"), Is.True);
    }

    private sealed class MutableTimeProvider(DateTimeOffset initialUtc) : TimeProvider
    {
        private DateTimeOffset _currentUtc = initialUtc;
        public override DateTimeOffset GetUtcNow() => _currentUtc;
        public void Advance(TimeSpan delta) => _currentUtc = _currentUtc.Add(delta);
    }

    private sealed class FakeRentalCostEstimateRepository : IRentalCostEstimateRepository
    {
        private readonly object _syncRoot = new();

        public List<RentalCostEstimate> Items { get; } = [];

        public Task<RentalCostEstimate> CreateAsync(RentalCostEstimate estimate, CancellationToken cancellationToken = default)
        {
            lock (_syncRoot)
            {
                Items.Add(estimate);
                return Task.FromResult(estimate);
            }
        }

        public Task<RentalCostEstimate> CreateWithQuotaAsync(
            RentalCostEstimate estimate,
            int maxEstimatesPerTenant,
            CancellationToken cancellationToken = default)
        {
            lock (_syncRoot)
            {
                if (Items.Count(e => e.TenantId == estimate.TenantId) >= maxEstimatesPerTenant)
                {
                    throw new RentalCostEstimateQuotaExceededException(maxEstimatesPerTenant);
                }

                Items.Add(estimate);
                return Task.FromResult(estimate);
            }
        }

        public Task<int> CountByTenantIdAsync(Guid tenantId, CancellationToken cancellationToken = default)
        {
            lock (_syncRoot)
            {
                return Task.FromResult(Items.Count(e => e.TenantId == tenantId));
            }
        }

        public Task<IReadOnlyList<RentalCostEstimate>> GetByTenantIdAsync(Guid tenantId, CancellationToken cancellationToken = default)
        {
            lock (_syncRoot)
            {
                IReadOnlyList<RentalCostEstimate> result = Items
                    .Where(e => e.TenantId == tenantId)
                    .OrderByDescending(e => e.CreatedAt)
                    .ThenBy(e => e.Id)
                    .ToList();
                return Task.FromResult(result);
            }
        }

        public Task<RentalCostEstimatePage> GetPageByTenantIdAsync(
            Guid tenantId,
            int pageSize,
            string? continuationToken = null,
            CancellationToken cancellationToken = default)
        {
            List<RentalCostEstimate> ordered;
            lock (_syncRoot)
            {
                ordered = Items
                    .Where(e => e.TenantId == tenantId)
                    .OrderByDescending(e => e.CreatedAt)
                    .ThenBy(e => e.Id)
                    .ToList();
            }

            var offset = 0;
            if (!string.IsNullOrWhiteSpace(continuationToken))
            {
                if (!int.TryParse(continuationToken, out offset) || offset < 0 || offset > ordered.Count)
                {
                    throw new RequestValidationException("continuationToken", "continuationToken is invalid or malformed.");
                }
            }

            var pageItems = ordered.Skip(offset).Take(pageSize).ToList();
            var nextOffset = offset + pageItems.Count;
            var hasMore = nextOffset < ordered.Count;
            var nextToken = hasMore ? nextOffset.ToString() : null;

            return Task.FromResult(new RentalCostEstimatePage(pageItems, ordered.Count, nextToken, hasMore));
        }

        public Task<RentalCostEstimate?> GetByIdAsync(Guid tenantId, Guid estimateId, CancellationToken cancellationToken = default)
        {
            lock (_syncRoot)
            {
                var match = Items.FirstOrDefault(e => e.TenantId == tenantId && e.Id == estimateId);
                return Task.FromResult(match);
            }
        }

        public Task<bool> DeleteAsync(Guid tenantId, Guid estimateId, CancellationToken cancellationToken = default)
        {
            lock (_syncRoot)
            {
                var removed = Items.RemoveAll(e => e.TenantId == tenantId && e.Id == estimateId) > 0;
                return Task.FromResult(removed);
            }
        }
    }
}
