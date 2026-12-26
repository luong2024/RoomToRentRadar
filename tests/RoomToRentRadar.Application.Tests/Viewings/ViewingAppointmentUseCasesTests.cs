using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Application.UseCases.Viewings;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Application.Tests.Viewings;

public class ViewingAppointmentUseCasesTests
{
    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private sealed class FakeRoomReader : IRoomReader
    {
        private readonly Dictionary<string, Room> _rooms = new(StringComparer.OrdinalIgnoreCase);

        public void Seed(Room room) => _rooms[room.Id] = room;

        public Task<Room?> GetByIdAsync(string id, CancellationToken cancellationToken = default) =>
            Task.FromResult(_rooms.TryGetValue(id, out var room) ? room : null);
    }

    private sealed class FakeViewingAppointmentRepository : IViewingAppointmentRepository
    {
        private readonly Dictionary<string, ViewingAppointment> _items = new(StringComparer.Ordinal);
        public int UpdateCallCount { get; private set; }

        public void Seed(ViewingAppointment appointment) => _items[appointment.Id] = appointment;

        public Task<ViewingAppointment?> GetByIdAsync(string appointmentId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_items.TryGetValue(appointmentId, out var item) ? item : null);

        public Task<PagedResult<ViewingAppointment>> GetByTenantIdAsync(
            Guid tenantId,
            ViewingAppointmentStatus? status,
            int page,
            int pageSize,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(QueryPaged(a => a.TenantId == tenantId && (!status.HasValue || a.Status == status.Value), page, pageSize));

        public Task<PagedResult<ViewingAppointment>> GetByLandlordIdAsync(
            Guid landlordId,
            ViewingAppointmentStatus? status,
            int page,
            int pageSize,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(QueryPaged(a => a.LandlordId == landlordId && (!status.HasValue || a.Status == status.Value), page, pageSize));

        public Task<IReadOnlyList<ViewingAppointment>> GetConfirmedForRoomInRangeAsync(
            string roomId,
            DateTimeOffset rangeStartUtc,
            DateTimeOffset rangeEndUtc,
            CancellationToken cancellationToken = default)
        {
            IReadOnlyList<ViewingAppointment> matches = _items.Values
                .Where(a =>
                    string.Equals(a.RoomId, roomId, StringComparison.OrdinalIgnoreCase) &&
                    a.Status == ViewingAppointmentStatus.Confirmed &&
                    a.ScheduledStartUtc < rangeEndUtc &&
                    rangeStartUtc < a.ScheduledEndUtc)
                .ToList();
            return Task.FromResult(matches);
        }

        public Task<ViewingAppointment> AddAsync(ViewingAppointment appointment, CancellationToken cancellationToken = default)
        {
            _items[appointment.Id] = appointment;
            return Task.FromResult(appointment);
        }

        public Task<ViewingAppointment> UpdateAsync(ViewingAppointment appointment, CancellationToken cancellationToken = default)
        {
            UpdateCallCount++;
            _items[appointment.Id] = appointment;
            return Task.FromResult(appointment);
        }

        public Task<ViewingAppointment> ConfirmAtomicallyAsync(ViewingAppointment appointment, CancellationToken cancellationToken = default) =>
            UpdateAsync(appointment, cancellationToken);

        public Task<int> ReassignPendingLandlordForRoomAsync(
            string roomId,
            Guid newLandlordId,
            CancellationToken cancellationToken = default)
        {
            var count = 0;
            foreach (var item in _items.Values.Where(a =>
                         string.Equals(a.RoomId, roomId, StringComparison.OrdinalIgnoreCase) &&
                         a.Status == ViewingAppointmentStatus.Pending &&
                         a.LandlordId != newLandlordId))
            {
                item.SyncLandlordOwner(newLandlordId);
                count++;
            }

            return Task.FromResult(count);
        }

        private PagedResult<ViewingAppointment> QueryPaged(Func<ViewingAppointment, bool> predicate, int page, int pageSize)
        {
            var filtered = _items.Values
                .Where(predicate)
                .OrderByDescending(a => a.ScheduledStartUtc)
                .ThenBy(a => a.Id, StringComparer.Ordinal)
                .ToList();

            var skip = (long)(page - 1) * pageSize;
            var pageItems = skip >= filtered.Count
                ? []
                : filtered.Skip((int)skip).Take(pageSize).ToList();

            return new PagedResult<ViewingAppointment>(
                Items: pageItems,
                Page: page,
                PageSize: pageSize,
                TotalCount: filtered.Count);
        }
    }

    private static readonly DateTimeOffset BaseUtcNow = new(2026, 12, 10, 8, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task RequestViewing_WhenRoomIsDisplayableAndTimeIsFuture_CreatesPendingAppointment()
    {
        var landlordId = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var roomReader = new FakeRoomReader();
        roomReader.Seed(new Room
        {
            Id = "room-1",
            Title = "Sunny Room",
            Status = RoomToRentRadar.Domain.Entities.RoomStatus.Available,
            IsVerified = true,
            LandlordId = landlordId
        });

        var repo = new FakeViewingAppointmentRepository();
        var useCase = new RequestViewingUseCase(roomReader, repo, new FixedTimeProvider(BaseUtcNow));

        var result = await useCase.ExecuteAsync(
            new RequestViewingCommand(tenantId, "room-1", BaseUtcNow.AddHours(2), "Check water pressure"));

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(ViewingAppointmentStatus.Pending));
            Assert.That(result.RoomId, Is.EqualTo("room-1"));
            Assert.That(result.TenantId, Is.EqualTo(tenantId));
            Assert.That(result.LandlordId, Is.EqualTo(landlordId));
        });
    }

    [Test]
    public void RequestViewing_WhenRoomNotFound_ThrowsNotFoundException()
    {
        var roomReader = new FakeRoomReader();
        var repo = new FakeViewingAppointmentRepository();
        var useCase = new RequestViewingUseCase(roomReader, repo, new FixedTimeProvider(BaseUtcNow));

        Assert.ThrowsAsync<NotFoundException>(() =>
            useCase.ExecuteAsync(new RequestViewingCommand(Guid.NewGuid(), "missing", BaseUtcNow.AddHours(2), null)));
    }

    [Test]
    public void RequestViewing_WhenRoomNotAvailable_ThrowsViewingValidationException()
    {
        var roomReader = new FakeRoomReader();
        roomReader.Seed(new Room
        {
            Id = "room-1",
            Title = "Rented Room",
            Status = RoomToRentRadar.Domain.Entities.RoomStatus.Rented,
            IsVerified = true,
            LandlordId = Guid.NewGuid()
        });

        var repo = new FakeViewingAppointmentRepository();
        var useCase = new RequestViewingUseCase(roomReader, repo, new FixedTimeProvider(BaseUtcNow));

        Assert.ThrowsAsync<ViewingValidationException>(() =>
            useCase.ExecuteAsync(new RequestViewingCommand(Guid.NewGuid(), "room-1", BaseUtcNow.AddHours(2), null)));
    }

    [Test]
    public void ConfirmViewing_WhenOverlappingConfirmedSlotExists_ThrowsViewingSlotConflictException()
    {
        var landlordId = Guid.NewGuid();
        var existingConfirmed = ViewingAppointment.Create(
            "room-1", "Sunny Room", Guid.NewGuid(), landlordId, BaseUtcNow.AddHours(4), null, BaseUtcNow);
        existingConfirmed.Confirm(landlordId, BaseUtcNow.AddMinutes(1));

        var pendingRequest = ViewingAppointment.Create(
            "room-1", "Sunny Room", Guid.NewGuid(), landlordId, BaseUtcNow.AddHours(4).AddMinutes(30), null, BaseUtcNow);

        var roomReader = new FakeRoomReader();
        roomReader.Seed(new Room
        {
            Id = "room-1",
            Title = "Sunny Room",
            Status = RoomToRentRadar.Domain.Entities.RoomStatus.Available,
            IsVerified = true,
            LandlordId = landlordId
        });

        var repo = new FakeViewingAppointmentRepository();
        repo.Seed(existingConfirmed);
        repo.Seed(pendingRequest);

        var useCase = new ConfirmViewingUseCase(repo, roomReader, new FixedTimeProvider(BaseUtcNow.AddMinutes(5)));

        Assert.ThrowsAsync<ViewingSlotConflictException>(() =>
            useCase.ExecuteAsync(new ConfirmViewingCommand(landlordId, pendingRequest.Id)));

        Assert.That(repo.UpdateCallCount, Is.EqualTo(0));
    }

    [Test]
    public async Task ConfirmViewing_WhenNoOverlap_UpdatesToConfirmed()
    {
        var landlordId = Guid.NewGuid();
        var pendingRequest = ViewingAppointment.Create(
            "room-1", "Sunny Room", Guid.NewGuid(), landlordId, BaseUtcNow.AddHours(4), null, BaseUtcNow);

        var roomReader = new FakeRoomReader();
        roomReader.Seed(new Room
        {
            Id = "room-1",
            Title = "Sunny Room",
            Status = RoomToRentRadar.Domain.Entities.RoomStatus.Available,
            IsVerified = true,
            LandlordId = landlordId
        });

        var repo = new FakeViewingAppointmentRepository();
        repo.Seed(pendingRequest);

        var useCase = new ConfirmViewingUseCase(repo, roomReader, new FixedTimeProvider(BaseUtcNow.AddMinutes(5)));

        var result = await useCase.ExecuteAsync(new ConfirmViewingCommand(landlordId, pendingRequest.Id));

        Assert.That(result.Status, Is.EqualTo(ViewingAppointmentStatus.Confirmed));
    }

    [Test]
    public async Task DeclineAndCancelViewings_UpdateStatusesCorrectly()
    {
        var landlordId = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var a1 = ViewingAppointment.Create("room-1", "Room 1", tenantId, landlordId, BaseUtcNow.AddHours(3), null, BaseUtcNow);
        var a2 = ViewingAppointment.Create("room-2", "Room 2", tenantId, landlordId, BaseUtcNow.AddHours(5), null, BaseUtcNow);

        var roomReader = new FakeRoomReader();
        roomReader.Seed(new Room
        {
            Id = "room-1",
            Title = "Room 1",
            Status = RoomToRentRadar.Domain.Entities.RoomStatus.Available,
            IsVerified = true,
            LandlordId = landlordId
        });

        var repo = new FakeViewingAppointmentRepository();
        repo.Seed(a1);
        repo.Seed(a2);

        var declineUseCase = new DeclineViewingUseCase(repo, roomReader, new FixedTimeProvider(BaseUtcNow.AddMinutes(5)));
        var cancelUseCase = new CancelViewingUseCase(repo, new FixedTimeProvider(BaseUtcNow.AddMinutes(10)));

        var declined = await declineUseCase.ExecuteAsync(new DeclineViewingCommand(landlordId, a1.Id, "Busy"));
        var cancelled = await cancelUseCase.ExecuteAsync(new CancelViewingCommand(tenantId, a2.Id));

        Assert.Multiple(() =>
        {
            Assert.That(declined.Status, Is.EqualTo(ViewingAppointmentStatus.Declined));
            Assert.That(declined.DeclineReason, Is.EqualTo("Busy"));
            Assert.That(cancelled.Status, Is.EqualTo(ViewingAppointmentStatus.Cancelled));
        });
    }

    [Test]
    public async Task GetTenantAndLandlordViewings_ReturnFullPaginationMetadata()
    {
        var tenantId = Guid.NewGuid();
        var landlordId = Guid.NewGuid();
        var repo = new FakeViewingAppointmentRepository();

        for (var i = 1; i <= 3; i++)
        {
            repo.Seed(ViewingAppointment.Create(
                $"room-{i}", $"Room {i}", tenantId, landlordId, BaseUtcNow.AddHours(i + 1), null, BaseUtcNow));
        }

        var tenantUseCase = new GetTenantViewingsUseCase(repo);
        var landlordUseCase = new GetLandlordViewingsUseCase(repo);

        var tenantPage2 = await tenantUseCase.ExecuteAsync(new GetViewingAppointmentsQuery(tenantId, null, Page: 2, PageSize: 2));
        var landlordPage2 = await landlordUseCase.ExecuteAsync(new GetViewingAppointmentsQuery(landlordId, null, Page: 2, PageSize: 2));

        Assert.Multiple(() =>
        {
            Assert.That(tenantPage2.Items, Has.Count.EqualTo(1));
            Assert.That(tenantPage2.Page, Is.EqualTo(2));
            Assert.That(tenantPage2.PageSize, Is.EqualTo(2));
            Assert.That(tenantPage2.TotalCount, Is.EqualTo(3));

            Assert.That(landlordPage2.Items, Has.Count.EqualTo(1));
            Assert.That(landlordPage2.Page, Is.EqualTo(2));
            Assert.That(landlordPage2.PageSize, Is.EqualTo(2));
            Assert.That(landlordPage2.TotalCount, Is.EqualTo(3));
        });
    }

    [Test]
    public async Task ConfirmAndDecline_AfterRoomOwnershipTransfer_BlocksOldOwnerAndAllowsNewOwner()
    {
        var oldLandlordId = Guid.NewGuid();
        var newLandlordId = Guid.NewGuid();

        var a1 = ViewingAppointment.Create("room-1", "Room 1", Guid.NewGuid(), oldLandlordId, BaseUtcNow.AddHours(3), null, BaseUtcNow);
        var a2 = ViewingAppointment.Create("room-1", "Room 1", Guid.NewGuid(), oldLandlordId, BaseUtcNow.AddHours(5), null, BaseUtcNow);

        var roomReader = new FakeRoomReader();
        roomReader.Seed(new Room
        {
            Id = "room-1",
            Title = "Room 1",
            Status = RoomToRentRadar.Domain.Entities.RoomStatus.Available,
            IsVerified = true,
            LandlordId = newLandlordId
        });

        var repo = new FakeViewingAppointmentRepository();
        repo.Seed(a1);
        repo.Seed(a2);

        var confirmUseCase = new ConfirmViewingUseCase(repo, roomReader, new FixedTimeProvider(BaseUtcNow.AddMinutes(5)));
        var declineUseCase = new DeclineViewingUseCase(repo, roomReader, new FixedTimeProvider(BaseUtcNow.AddMinutes(5)));

        Assert.ThrowsAsync<ViewingAccessForbiddenException>(() =>
            confirmUseCase.ExecuteAsync(new ConfirmViewingCommand(oldLandlordId, a1.Id)));
        Assert.ThrowsAsync<ViewingAccessForbiddenException>(() =>
            declineUseCase.ExecuteAsync(new DeclineViewingCommand(oldLandlordId, a2.Id, "No longer owner")));

        var confirmedByNew = await confirmUseCase.ExecuteAsync(new ConfirmViewingCommand(newLandlordId, a1.Id));
        Assert.Multiple(() =>
        {
            Assert.That(confirmedByNew.Status, Is.EqualTo(ViewingAppointmentStatus.Confirmed));
            Assert.That(confirmedByNew.LandlordId, Is.EqualTo(newLandlordId));
        });
    }

    [Test]
    public async Task RequestViewing_WhenOverlappingConfirmedSlot_ThrowsViewingSlotConflictException()
    {
        var landlordId = Guid.NewGuid();
        var slotStart = BaseUtcNow.AddHours(4);
        var confirmed = ViewingAppointment.Create("room-1", "Room 1", Guid.NewGuid(), landlordId, slotStart, null, BaseUtcNow);
        confirmed.Confirm(landlordId, BaseUtcNow.AddMinutes(1));

        var roomReader = new FakeRoomReader();
        roomReader.Seed(new Room
        {
            Id = "room-1",
            Title = "Room 1",
            Status = RoomToRentRadar.Domain.Entities.RoomStatus.Available,
            IsVerified = true,
            LandlordId = landlordId
        });

        var repo = new FakeViewingAppointmentRepository();
        repo.Seed(confirmed);

        var useCase = new RequestViewingUseCase(roomReader, repo, new FixedTimeProvider(BaseUtcNow.AddMinutes(5)));

        Assert.ThrowsAsync<ViewingSlotConflictException>(() =>
            useCase.ExecuteAsync(new RequestViewingCommand(Guid.NewGuid(), "room-1", slotStart.AddMinutes(30), "Overlap")));
    }

    [Test]
    public async Task CancelViewingByLandlord_ByCurrentOwner_CancelsWithReason()
    {
        var landlordId = Guid.NewGuid();
        var appointment = ViewingAppointment.Create("room-1", "Room 1", Guid.NewGuid(), landlordId, BaseUtcNow.AddHours(5), null, BaseUtcNow);
        appointment.Confirm(landlordId, BaseUtcNow.AddMinutes(1));

        var roomReader = new FakeRoomReader();
        roomReader.Seed(new Room
        {
            Id = "room-1",
            Title = "Room 1",
            Status = RoomToRentRadar.Domain.Entities.RoomStatus.Available,
            IsVerified = true,
            LandlordId = landlordId
        });

        var repo = new FakeViewingAppointmentRepository();
        repo.Seed(appointment);

        var useCase = new CancelViewingByLandlordUseCase(repo, roomReader, new FixedTimeProvider(BaseUtcNow.AddMinutes(10)));
        var result = await useCase.ExecuteAsync(new CancelViewingByLandlordCommand(landlordId, appointment.Id, "Urgent water repair"));

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(ViewingAppointmentStatus.Cancelled));
            Assert.That(result.CancelledByRole, Is.EqualTo(ViewingAppointment.RoleLandlord));
            Assert.That(result.CancellationReason, Is.EqualTo("Urgent water repair"));
        });
    }

    [Test]
    public async Task GetRoomSlots_MarksConfirmedAndPastSlotsUnavailable()
    {
        var landlordId = Guid.NewGuid();
        var roomReader = new FakeRoomReader();
        roomReader.Seed(new Room
        {
            Id = "room-1",
            Title = "Room 1",
            Status = RoomToRentRadar.Domain.Entities.RoomStatus.Available,
            IsVerified = true,
            LandlordId = landlordId
        });

        var targetDate = new DateOnly(2026, 12, 11);
        // 14:00 ICT = 07:00 UTC
        var bookedUtc = new DateTimeOffset(2026, 12, 11, 7, 0, 0, TimeSpan.Zero);
        var confirmed = ViewingAppointment.Create("room-1", "Room 1", Guid.NewGuid(), landlordId, bookedUtc, null, BaseUtcNow);
        confirmed.Confirm(landlordId, BaseUtcNow.AddMinutes(1));

        var repo = new FakeViewingAppointmentRepository();
        repo.Seed(confirmed);

        var useCase = new GetRoomViewingSlotsUseCase(roomReader, repo, new FixedTimeProvider(BaseUtcNow));
        var slots = await useCase.ExecuteAsync(new GetRoomViewingSlotsQuery("room-1", targetDate));

        var bookedSlot = slots.Single(s => s.StartUtc == bookedUtc);
        var openSlot = slots.Single(s => s.StartUtc == bookedUtc.AddHours(1));

        Assert.Multiple(() =>
        {
            Assert.That(slots, Has.Count.EqualTo(12));
            Assert.That(bookedSlot.IsAvailable, Is.False);
            Assert.That(openSlot.IsAvailable, Is.True);
        });
    }

    [Test]
    public void GetViewingById_WithStaleLandlordIdAndMissingOrStudentRole_ThrowsForbidden()
    {
        var oldLandlordId = Guid.NewGuid();
        var newLandlordId = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var appointment = ViewingAppointment.Create("room-1", "Room 1", tenantId, oldLandlordId, BaseUtcNow.AddHours(3), null, BaseUtcNow);

        var roomReader = new FakeRoomReader();
        roomReader.Seed(new Room
        {
            Id = "room-1",
            Title = "Room 1",
            Status = RoomToRentRadar.Domain.Entities.RoomStatus.Available,
            IsVerified = true,
            LandlordId = newLandlordId
        });

        var repo = new FakeViewingAppointmentRepository();
        repo.Seed(appointment);

        var useCase = new GetViewingByIdUseCase(repo, roomReader);

        Assert.ThrowsAsync<ViewingAccessForbiddenException>(() =>
            useCase.ExecuteAsync(new GetViewingByIdQuery(oldLandlordId, string.Empty, appointment.Id)));
        Assert.ThrowsAsync<ViewingAccessForbiddenException>(() =>
            useCase.ExecuteAsync(new GetViewingByIdQuery(oldLandlordId, "STUDENT", appointment.Id)));
    }

    [Test]
    public async Task GetRoomSlots_ForUnpublishedRoom_RejectsNonOwnerAndAllowsOwner()
    {
        var ownerId = Guid.NewGuid();
        var strangerId = Guid.NewGuid();
        var roomReader = new FakeRoomReader();
        roomReader.Seed(new Room
        {
            Id = "room-hidden",
            Title = "Hidden Room",
            Status = RoomToRentRadar.Domain.Entities.RoomStatus.Pending,
            IsVerified = false,
            IsPublished = false,
            LandlordId = ownerId
        });

        var repo = new FakeViewingAppointmentRepository();
        var useCase = new GetRoomViewingSlotsUseCase(roomReader, repo, new FixedTimeProvider(BaseUtcNow));
        var targetDate = new DateOnly(2026, 12, 11);

        Assert.ThrowsAsync<ViewingValidationException>(() =>
            useCase.ExecuteAsync(new GetRoomViewingSlotsQuery("room-hidden", targetDate, strangerId)));

        var ownerSlots = await useCase.ExecuteAsync(new GetRoomViewingSlotsQuery("room-hidden", targetDate, ownerId));
        Assert.That(ownerSlots, Has.Count.EqualTo(12));
    }

    [Test]
    public async Task RequestViewing_ReusingIdempotencyKeyWithDifferentPayload_ThrowsViewingSlotConflictException()
    {
        var landlordId = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var slot1 = BaseUtcNow.AddHours(4);
        var slot2 = BaseUtcNow.AddHours(6);

        var roomReader = new FakeRoomReader();
        roomReader.Seed(new Room
        {
            Id = "room-1",
            Title = "Room 1",
            Status = RoomToRentRadar.Domain.Entities.RoomStatus.Available,
            IsVerified = true,
            LandlordId = landlordId
        });

        var existing = ViewingAppointment.Create("room-1", "Room 1", tenantId, landlordId, slot1, "First note", BaseUtcNow, idempotencyKey: "key-123");
        var repo = new IdempotencyFakeRepo(existing);
        var useCase = new RequestViewingUseCase(roomReader, repo, new FixedTimeProvider(BaseUtcNow.AddMinutes(1)));

        var replay = await useCase.ExecuteAsync(new RequestViewingCommand(tenantId, "room-1", slot1, "First note", "key-123"));
        Assert.That(replay.Id, Is.EqualTo(existing.Id));

        Assert.ThrowsAsync<ViewingSlotConflictException>(() =>
            useCase.ExecuteAsync(new RequestViewingCommand(tenantId, "room-1", slot2, "First note", "key-123")));
        Assert.ThrowsAsync<ViewingSlotConflictException>(() =>
            useCase.ExecuteAsync(new RequestViewingCommand(tenantId, "room-1", slot1, "Changed note", "key-123")));
    }

    private sealed class IdempotencyFakeRepo(ViewingAppointment seed) : IViewingAppointmentRepository
    {
        public Task<ViewingAppointment?> GetByIdAsync(string appointmentId, CancellationToken cancellationToken = default) =>
            Task.FromResult<ViewingAppointment?>(seed.Id == appointmentId ? seed : null);

        public Task<ViewingAppointment?> GetByIdempotencyKeyAsync(Guid tenantId, string roomId, string idempotencyKey, CancellationToken cancellationToken = default) =>
            Task.FromResult<ViewingAppointment?>(
                seed.TenantId == tenantId &&
                string.Equals(seed.RoomId, roomId, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(seed.IdempotencyKey, idempotencyKey, StringComparison.Ordinal)
                    ? seed
                    : null);

        public Task<PagedResult<ViewingAppointment>> GetByTenantIdAsync(Guid tenantId, ViewingAppointmentStatus? status, int page, int pageSize, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<PagedResult<ViewingAppointment>> GetByLandlordIdAsync(Guid landlordId, ViewingAppointmentStatus? status, int page, int pageSize, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<ViewingAppointment>> GetConfirmedForRoomInRangeAsync(string roomId, DateTimeOffset rangeStartUtc, DateTimeOffset rangeEndUtc, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ViewingAppointment>>([]);

        public Task<ViewingAppointment> AddAsync(ViewingAppointment appointment, CancellationToken cancellationToken = default) =>
            throw new AssertionException("AddAsync should not be called on idempotency replay or mismatch.");

        public Task<ViewingAppointment> UpdateAsync(ViewingAppointment appointment, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ViewingAppointment> ConfirmAtomicallyAsync(ViewingAppointment appointment, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<int> ReassignPendingLandlordForRoomAsync(string roomId, Guid newLandlordId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
