using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Context;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Adapters.Tests.Persistence;

[TestFixture]
public sealed class CosmosInspectionChecklistRepositoryTests
{
    private CosmosDbContext _dbContext = null!;
    private CosmosInspectionChecklistRepository _repository = null!;

    [SetUp]
    public void SetUp()
    {
        _dbContext = CosmosDbContext.CreateInMemory();
        _repository = new CosmosInspectionChecklistRepository(_dbContext);
    }

    [TearDown]
    public void TearDown() => _dbContext.Dispose();

    [Test]
    public async Task SaveThenGetAcrossRepositoryInstances_RestoresAllChecklistState()
    {
        var tenantId = Guid.NewGuid();
        var checklist = InspectionChecklist.CreateDefault(
            tenantId,
            "room-persistence",
            DateTimeOffset.UtcNow);
        checklist.Apply(
            [InspectionChecklistItem.Create("water_supply", true, "Water pressure is stable")],
            DateTimeOffset.UtcNow.AddMinutes(1));

        await _repository.SaveAsync(checklist);

        var reloaded = await new CosmosInspectionChecklistRepository(_dbContext)
            .GetAsync(tenantId, "room-persistence");

        var water = reloaded!.Items.Single(item => item.Code == "water_supply");
        Assert.Multiple(() =>
        {
            Assert.That(reloaded.TenantId, Is.EqualTo(tenantId));
            Assert.That(reloaded.RoomId, Is.EqualTo("room-persistence"));
            Assert.That(water.IsCompleted, Is.True);
            Assert.That(water.Note, Is.EqualTo("Water pressure is stable"));
        });
    }

    [Test]
    public async Task GetForDifferentTenant_DoesNotReturnStoredChecklist()
    {
        var tenantA = Guid.NewGuid();
        var tenantB = Guid.NewGuid();
        var checklist = InspectionChecklist.CreateDefault(
            tenantA,
            "room-isolation",
            DateTimeOffset.UtcNow);

        await _repository.SaveAsync(checklist);

        var result = await _repository.GetAsync(tenantB, "room-isolation");

        Assert.That(result, Is.Null);
    }

    [Test]
    public async Task Save_UsesTenantPartitionAndDeterministicDocumentId()
    {
        var tenantId = Guid.NewGuid();
        var checklist = InspectionChecklist.CreateDefault(
            tenantId,
            "room-partition",
            DateTimeOffset.UtcNow);

        await _repository.SaveAsync(checklist);

        var document = await _dbContext.InspectionChecklists.ReadItemAsync(
            checklist.Id,
            tenantId.ToString("D"));

        Assert.Multiple(() =>
        {
            Assert.That(document, Is.Not.Null);
            Assert.That(document!.Id, Is.EqualTo($"inspection:{tenantId:N}:room-partition"));
            Assert.That(document.TenantId, Is.EqualTo(tenantId));
            Assert.That(document.Items, Has.Count.EqualTo(4));
        });
    }

    [Test]
    public async Task ConcurrentSavesWithSameEtag_RejectStaleWriteWithoutLosingFirstChange()
    {
        var tenantId = Guid.NewGuid();
        var initial = InspectionChecklist.CreateDefault(
            tenantId,
            "room-concurrent-save",
            DateTimeOffset.UtcNow);
        await _repository.SaveAsync(initial);

        var firstSnapshot = await _repository.GetAsync(tenantId, "room-concurrent-save");
        var secondSnapshot = await new CosmosInspectionChecklistRepository(_dbContext)
            .GetAsync(tenantId, "room-concurrent-save");

        firstSnapshot!.Apply(
            [InspectionChecklistItem.Create("locks", true, "Updated by request A")],
            DateTimeOffset.UtcNow.AddMinutes(1));
        secondSnapshot!.Apply(
            [InspectionChecklistItem.Create("lighting", true, "Updated by request B")],
            DateTimeOffset.UtcNow.AddMinutes(1));

        var outcomes = await Task.WhenAll(
            CaptureSaveAsync(_repository, firstSnapshot),
            CaptureSaveAsync(new CosmosInspectionChecklistRepository(_dbContext), secondSnapshot));

        var conflict = outcomes.SingleOrDefault(exception => exception is ConcurrencyConflictException);
        var successfulWrites = outcomes.Count(exception => exception is null);
        var current = await _repository.GetAsync(tenantId, "room-concurrent-save");

        Assert.Multiple(() =>
        {
            Assert.That(successfulWrites, Is.EqualTo(1));
            Assert.That(conflict, Is.TypeOf<ConcurrencyConflictException>());
            Assert.That(current!.Items.Single(item => item.Code == "locks").IsCompleted, Is.True);
            Assert.That(current.Items.Single(item => item.Code == "locks").Note, Is.EqualTo("Updated by request A"));
            Assert.That(current.Items.Single(item => item.Code == "lighting").IsCompleted, Is.False);
            Assert.That(current.Items.Single(item => item.Code == "lighting").Note, Is.Null);
        });
    }

    private static async Task<Exception?> CaptureSaveAsync(
        CosmosInspectionChecklistRepository repository,
        InspectionChecklist checklist)
    {
        try
        {
            await repository.SaveAsync(checklist);
            return null;
        }
        catch (Exception exception)
        {
            return exception;
        }
    }
}
