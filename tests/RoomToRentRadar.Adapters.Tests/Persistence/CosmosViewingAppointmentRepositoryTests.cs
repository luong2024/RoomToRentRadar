using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Context;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Adapters.Tests.Persistence;

public class CosmosViewingAppointmentRepositoryTests
{
    private static readonly DateTimeOffset BaseUtcNow = new(2026, 12, 10, 8, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task AddAndGetById_PersistsAndSyncsConcurrencyToken()
    {
        using var dbContext = CosmosDbContext.CreateInMemory();
        var repository = new CosmosViewingAppointmentRepository(dbContext, TimeProvider.System);

        var appointment = ViewingAppointment.Create(
            "room-1",
            "Room 1",
            Guid.NewGuid(),
            Guid.NewGuid(),
            BaseUtcNow.AddHours(3),
            "Afternoon visit",
            BaseUtcNow);

        var saved = await repository.AddAsync(appointment);
        var loaded = await repository.GetByIdAsync(saved.Id);

        Assert.Multiple(() =>
        {
            Assert.That(saved.ConcurrencyToken, Is.Not.Null.And.Not.Empty);
            Assert.That(loaded, Is.Not.Null);
            Assert.That(loaded!.Id, Is.EqualTo(saved.Id));
            Assert.That(loaded.RoomId, Is.EqualTo("room-1"));
            Assert.That(loaded.Note, Is.EqualTo("Afternoon visit"));
            Assert.That(loaded.ConcurrencyToken, Is.EqualTo(saved.ConcurrencyToken));
        });
    }

    [Test]
    public async Task GetConfirmedForRoomInRange_ReturnsOnlyConfirmedOverlapsForTargetRoom()
    {
        using var dbContext = CosmosDbContext.CreateInMemory();
        var repository = new CosmosViewingAppointmentRepository(dbContext, TimeProvider.System);
        var landlordId = Guid.NewGuid();

        var confirmedSlot = ViewingAppointment.Create(
            "room-1", "Room 1", Guid.NewGuid(), landlordId, BaseUtcNow.AddHours(4), null, BaseUtcNow);
        confirmedSlot.Confirm(landlordId, BaseUtcNow.AddMinutes(1));

        var pendingSameTime = ViewingAppointment.Create(
            "room-1", "Room 1", Guid.NewGuid(), landlordId, BaseUtcNow.AddHours(4), null, BaseUtcNow);

        var confirmedOtherRoom = ViewingAppointment.Create(
            "room-2", "Room 2", Guid.NewGuid(), landlordId, BaseUtcNow.AddHours(4), null, BaseUtcNow);
        confirmedOtherRoom.Confirm(landlordId, BaseUtcNow.AddMinutes(1));

        await repository.AddAsync(pendingSameTime);
        await repository.AddAsync(confirmedSlot);
        await repository.AddAsync(confirmedOtherRoom);

        var overlaps = await repository.GetConfirmedForRoomInRangeAsync(
            "room-1",
            BaseUtcNow.AddHours(4).AddMinutes(30),
            BaseUtcNow.AddHours(5).AddMinutes(30));

        var adjacent = await repository.GetConfirmedForRoomInRangeAsync(
            "room-1",
            BaseUtcNow.AddHours(5),
            BaseUtcNow.AddHours(6));

        Assert.Multiple(() =>
        {
            Assert.That(overlaps, Has.Count.EqualTo(1));
            Assert.That(overlaps[0].Id, Is.EqualTo(confirmedSlot.Id));
            Assert.That(adjacent, Is.Empty);
        });
    }

    [Test]
    public async Task UpdateAsync_WithStaleConcurrencyToken_ThrowsViewingSlotConflictException()
    {
        using var dbContext = CosmosDbContext.CreateInMemory();
        var repository = new CosmosViewingAppointmentRepository(dbContext, TimeProvider.System);
        var landlordId = Guid.NewGuid();

        var appointment = ViewingAppointment.Create(
            "room-1", "Room 1", Guid.NewGuid(), landlordId, BaseUtcNow.AddHours(4), null, BaseUtcNow);
        await repository.AddAsync(appointment);

        var copy1 = await repository.GetByIdAsync(appointment.Id);
        var copy2 = await repository.GetByIdAsync(appointment.Id);

        copy1!.Confirm(landlordId, BaseUtcNow.AddMinutes(5));
        await repository.UpdateAsync(copy1);

        copy2!.Decline(landlordId, "Too late", BaseUtcNow.AddMinutes(6));
        Assert.ThrowsAsync<ViewingSlotConflictException>(() => repository.UpdateAsync(copy2));
    }

    [Test]
    public async Task GetByTenantAndLandlord_PaginatesAndFiltersCorrectly()
    {
        using var dbContext = CosmosDbContext.CreateInMemory();
        var repository = new CosmosViewingAppointmentRepository(dbContext, TimeProvider.System);
        var tenantId = Guid.NewGuid();
        var landlordId = Guid.NewGuid();

        for (var i = 1; i <= 3; i++)
        {
            var item = ViewingAppointment.Create(
                $"room-{i}", $"Room {i}", tenantId, landlordId, BaseUtcNow.AddHours(i + 1), null, BaseUtcNow);
            if (i == 1)
            {
                item.Confirm(landlordId, BaseUtcNow.AddMinutes(1));
            }

            await repository.AddAsync(item);
        }

        var page2 = await repository.GetByTenantIdAsync(tenantId, null, page: 2, pageSize: 2);
        var confirmedOnly = await repository.GetByLandlordIdAsync(landlordId, ViewingAppointmentStatus.Confirmed, page: 1, pageSize: 10);

        Assert.Multiple(() =>
        {
            Assert.That(page2.Items, Has.Count.EqualTo(1));
            Assert.That(page2.Page, Is.EqualTo(2));
            Assert.That(page2.PageSize, Is.EqualTo(2));
            Assert.That(page2.TotalCount, Is.EqualTo(3));

            Assert.That(confirmedOnly.Items, Has.Count.EqualTo(1));
            Assert.That(confirmedOnly.TotalCount, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task ConfirmAtomicallyAsync_ConcurrentOverlappingConfirmations_WithBatchBarrier_AllowsOnlyOne()
    {
        using var dbContext = CosmosDbContext.CreateInMemory();
        var inMemoryContainer = (InMemoryCosmosContainer<ViewingAppointmentDocument>)dbContext.ViewingAppointments;
        var repository = new CosmosViewingAppointmentRepository(dbContext, TimeProvider.System);
        var landlordId = Guid.NewGuid();

        var first = ViewingAppointment.Create(
            "room-race", "Room Race", Guid.NewGuid(), landlordId, BaseUtcNow.AddHours(4), null, BaseUtcNow);
        var second = ViewingAppointment.Create(
            "room-race", "Room Race", Guid.NewGuid(), landlordId, BaseUtcNow.AddHours(4).AddMinutes(30), null, BaseUtcNow);

        await repository.AddAsync(first);
        await repository.AddAsync(second);

        first.Confirm(landlordId, BaseUtcNow.AddMinutes(1));
        second.Confirm(landlordId, BaseUtcNow.AddMinutes(1));

        var bothReachedBatch = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = 0;
        inMemoryContainer.OnBeforeBatchAsync = async _ =>
        {
            if (Interlocked.Increment(ref entered) == 2)
            {
                bothReachedBatch.TrySetResult();
            }

            await bothReachedBatch.Task.WaitAsync(TimeSpan.FromSeconds(5));
        };

        var results = await Task.WhenAll(
            TryConfirmAsync(repository, first),
            TryConfirmAsync(repository, second));

        Assert.Multiple(() =>
        {
            Assert.That(entered, Is.EqualTo(2));
            Assert.That(results.Count(r => r), Is.EqualTo(1));
            Assert.That(results.Count(r => !r), Is.EqualTo(1));
        });

        var page = await repository.GetByLandlordIdAsync(landlordId, null, 1, 10);
        Assert.That(page.TotalCount, Is.EqualTo(2));
    }

    [Test]
    public async Task ConfirmAtomicallyAsync_ConcurrentNonOverlappingConfirmations_WithBatchBarrier_BothSucceed()
    {
        using var dbContext = CosmosDbContext.CreateInMemory();
        var inMemoryContainer = (InMemoryCosmosContainer<ViewingAppointmentDocument>)dbContext.ViewingAppointments;
        var repository = new CosmosViewingAppointmentRepository(dbContext, TimeProvider.System);
        var landlordId = Guid.NewGuid();

        var morningSlot = ViewingAppointment.Create(
            "room-non-overlap", "Room Non-Overlap", Guid.NewGuid(), landlordId, BaseUtcNow.AddHours(2), null, BaseUtcNow);
        var afternoonSlot = ViewingAppointment.Create(
            "room-non-overlap", "Room Non-Overlap", Guid.NewGuid(), landlordId, BaseUtcNow.AddHours(5), null, BaseUtcNow);

        await repository.AddAsync(morningSlot);
        await repository.AddAsync(afternoonSlot);

        morningSlot.Confirm(landlordId, BaseUtcNow.AddMinutes(1));
        afternoonSlot.Confirm(landlordId, BaseUtcNow.AddMinutes(1));

        var bothReachedBatch = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = 0;
        inMemoryContainer.OnBeforeBatchAsync = async _ =>
        {
            if (Interlocked.Increment(ref entered) == 2)
            {
                bothReachedBatch.TrySetResult();
            }

            await bothReachedBatch.Task.WaitAsync(TimeSpan.FromSeconds(5));
        };

        var results = await Task.WhenAll(
            TryConfirmAsync(repository, morningSlot),
            TryConfirmAsync(repository, afternoonSlot));

        Assert.Multiple(() =>
        {
            Assert.That(entered, Is.GreaterThanOrEqualTo(2));
            Assert.That(results.All(r => r), Is.True);
        });
    }

    [Test]
    public async Task ReassignPendingLandlordForRoomAsync_WhenOnePendingAppointmentChangesConcurrently_ContinuesAndReassignsOthers()
    {
        using var dbContext = CosmosDbContext.CreateInMemory();
        var repository = new CosmosViewingAppointmentRepository(dbContext, TimeProvider.System);
        var oldLandlord = Guid.NewGuid();
        var newLandlord = Guid.NewGuid();

        var a1 = ViewingAppointment.Create("room-transfer", "Room Transfer", Guid.NewGuid(), oldLandlord, BaseUtcNow.AddHours(2), null, BaseUtcNow);
        var a2 = ViewingAppointment.Create("room-transfer", "Room Transfer", Guid.NewGuid(), oldLandlord, BaseUtcNow.AddHours(4), null, BaseUtcNow);

        await repository.AddAsync(a1);
        await repository.AddAsync(a2);

        // Concurrently cancel a1 before reassignment runs, while a2 remains Pending.
        a1.Cancel(a1.TenantId, BaseUtcNow.AddMinutes(1));
        await repository.UpdateAsync(a1);

        var reassignedCount = await repository.ReassignPendingLandlordForRoomAsync("room-transfer", newLandlord);

        var updatedA2 = await repository.GetByIdAsync(a2.Id);
        Assert.Multiple(() =>
        {
            Assert.That(reassignedCount, Is.EqualTo(1));
            Assert.That(updatedA2, Is.Not.Null);
            Assert.That(updatedA2!.LandlordId, Is.EqualTo(newLandlord));
        });
    }

    [Test]
    public async Task AddAsync_ConcurrentOverlappingRequestsWithDifferentIdempotencyKeys_AllowsOnlyOne()
    {
        using var dbContext = CosmosDbContext.CreateInMemory();
        var inMemoryContainer = (InMemoryCosmosContainer<ViewingAppointmentDocument>)dbContext.ViewingAppointments;
        var repository = new CosmosViewingAppointmentRepository(dbContext, TimeProvider.System);
        var tenantId = Guid.NewGuid();
        var landlordId = Guid.NewGuid();

        var first = ViewingAppointment.Create(
            "room-add-race", "Room Race", tenantId, landlordId, BaseUtcNow.AddHours(4), "First", BaseUtcNow, idempotencyKey: "key-A");
        var second = ViewingAppointment.Create(
            "room-add-race", "Room Race", tenantId, landlordId, BaseUtcNow.AddHours(4).AddMinutes(30), "Second", BaseUtcNow, idempotencyKey: "key-B");

        var bothReachedBatch = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = 0;
        inMemoryContainer.OnBeforeBatchAsync = async _ =>
        {
            if (Interlocked.Increment(ref entered) == 2)
            {
                bothReachedBatch.TrySetResult();
            }

            await bothReachedBatch.Task.WaitAsync(TimeSpan.FromSeconds(5));
        };

        var results = await Task.WhenAll(
            TryAddAsync(repository, first),
            TryAddAsync(repository, second));

        Assert.Multiple(() =>
        {
            Assert.That(results.Count(r => r), Is.EqualTo(1));
            Assert.That(results.Count(r => !r), Is.EqualTo(1));
        });
    }

    [Test]
    public async Task AddAsync_ReusingSameIdempotencyKeyWithDifferentPayload_ThrowsViewingSlotConflictException()
    {
        using var dbContext = CosmosDbContext.CreateInMemory();
        var repository = new CosmosViewingAppointmentRepository(dbContext, TimeProvider.System);
        var tenantId = Guid.NewGuid();
        var landlordId = Guid.NewGuid();

        var first = ViewingAppointment.Create(
            "room-idem", "Room Idem", tenantId, landlordId, BaseUtcNow.AddHours(3), "Morning slot", BaseUtcNow, idempotencyKey: "idem-1");
        await repository.AddAsync(first);

        var mismatched = ViewingAppointment.Create(
            "room-idem", "Room Idem", tenantId, landlordId, BaseUtcNow.AddHours(6), "Morning slot", BaseUtcNow, idempotencyKey: "idem-1");

        Assert.ThrowsAsync<ViewingSlotConflictException>(() => repository.AddAsync(mismatched));
    }

    private static async Task<bool> TryAddAsync(CosmosViewingAppointmentRepository repository, ViewingAppointment appointment)
    {
        try
        {
            await repository.AddAsync(appointment);
            return true;
        }
        catch (ViewingSlotConflictException)
        {
            return false;
        }
    }

    private static async Task<bool> TryConfirmAsync(CosmosViewingAppointmentRepository repository, ViewingAppointment appointment)
    {
        try
        {
            await repository.ConfirmAtomicallyAsync(appointment);
            return true;
        }
        catch (ViewingSlotConflictException)
        {
            return false;
        }
    }
}
