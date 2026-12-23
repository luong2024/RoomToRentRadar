using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Application.UseCases.InspectionChecklists;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Application.Tests.InspectionChecklists;

[TestFixture]
public sealed class InspectionChecklistUseCasesTests
{
    private FakeRoomReader _roomReader = null!;
    private FakeInspectionChecklistRepository _repository = null!;
    private GetInspectionChecklistUseCase _getUseCase = null!;
    private SaveInspectionChecklistUseCase _saveUseCase = null!;

    [SetUp]
    public void SetUp()
    {
        _roomReader = new FakeRoomReader();
        _repository = new FakeInspectionChecklistRepository();
        _getUseCase = new GetInspectionChecklistUseCase(
            _roomReader,
            _repository,
            TimeProvider.System);
        _saveUseCase = new SaveInspectionChecklistUseCase(
            _roomReader,
            _repository,
            TimeProvider.System);
    }

    [Test]
    public async Task Get_WhenChecklistDoesNotExist_ReturnsDefaultUncheckedItems()
    {
        var tenantId = Guid.NewGuid();
        _roomReader.Seed(new Room { Id = "room-default" });

        var result = await _getUseCase.ExecuteAsync(
            new GetInspectionChecklistQuery(tenantId, "room-default"));

        Assert.Multiple(() =>
        {
            Assert.That(result.RoomId, Is.EqualTo("room-default"));
            Assert.That(result.Items.Select(item => item.Code), Is.EqualTo(new[]
            {
                "locks", "lighting", "water_supply", "ventilation"
            }));
            Assert.That(result.Items.All(item => !item.IsCompleted), Is.True);
            Assert.That(result.Items.All(item => item.Note is null), Is.True);
        });
    }

    [Test]
    public async Task Save_ValidPayload_PersistsCompletionAndNote()
    {
        var tenantId = Guid.NewGuid();
        _roomReader.Seed(new Room { Id = "room-save" });

        var result = await _saveUseCase.ExecuteAsync(
            new SaveInspectionChecklistCommand(
                tenantId,
                "room-save",
                [new SaveInspectionChecklistItemCommand("locks", true, "Works well")]));

        var locks = result.Items.Single(item => item.Code == "locks");
        Assert.Multiple(() =>
        {
            Assert.That(locks.IsCompleted, Is.True);
            Assert.That(locks.Note, Is.EqualTo("Works well"));
            Assert.That(_repository.StoredCount, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task Save_EmptyNote_ClearsPersistedNote()
    {
        var tenantId = Guid.NewGuid();
        _roomReader.Seed(new Room { Id = "room-clear-note" });

        await _saveUseCase.ExecuteAsync(
            new SaveInspectionChecklistCommand(
                tenantId,
                "room-clear-note",
                [new SaveInspectionChecklistItemCommand("lighting", true, "Bulb is dim")]));

        var result = await _saveUseCase.ExecuteAsync(
            new SaveInspectionChecklistCommand(
                tenantId,
                "room-clear-note",
                [new SaveInspectionChecklistItemCommand("lighting", true, "  ")]));

        Assert.That(result.Items.Single(item => item.Code == "lighting").Note, Is.Null);
    }

    [Test]
    public async Task Save_PartialUpdate_PreservesOmittedItems()
    {
        var tenantId = Guid.NewGuid();
        _roomReader.Seed(new Room { Id = "room-partial-update" });

        await _saveUseCase.ExecuteAsync(
            new SaveInspectionChecklistCommand(
                tenantId,
                "room-partial-update",
                [
                    new SaveInspectionChecklistItemCommand("locks", true, "Works well"),
                    new SaveInspectionChecklistItemCommand("lighting", true, "Bulb replaced")
                ]));

        var result = await _saveUseCase.ExecuteAsync(
            new SaveInspectionChecklistCommand(
                tenantId,
                "room-partial-update",
                [new SaveInspectionChecklistItemCommand("water_supply", true, "Good pressure")]));

        Assert.Multiple(() =>
        {
            Assert.That(result.Items.Single(item => item.Code == "locks").IsCompleted, Is.True);
            Assert.That(result.Items.Single(item => item.Code == "locks").Note, Is.EqualTo("Works well"));
            Assert.That(result.Items.Single(item => item.Code == "lighting").IsCompleted, Is.True);
            Assert.That(result.Items.Single(item => item.Code == "lighting").Note, Is.EqualTo("Bulb replaced"));
            Assert.That(result.Items.Single(item => item.Code == "water_supply").IsCompleted, Is.True);
            Assert.That(result.Items.Single(item => item.Code == "water_supply").Note, Is.EqualTo("Good pressure"));
        });
    }

    [Test]
    public void Save_UnknownItemCode_ThrowsChecklistDomainException()
    {
        var tenantId = Guid.NewGuid();
        _roomReader.Seed(new Room { Id = "room-invalid-item" });

        Assert.ThrowsAsync<InspectionChecklistDomainException>(() => _saveUseCase.ExecuteAsync(
            new SaveInspectionChecklistCommand(
                tenantId,
                "room-invalid-item",
                [new SaveInspectionChecklistItemCommand("electrical_safety", false, null)])));
    }

    [Test]
    public void Save_NoteExceedsMaximumLength_ThrowsChecklistDomainException()
    {
        var tenantId = Guid.NewGuid();
        _roomReader.Seed(new Room { Id = "room-long-note" });

        Assert.ThrowsAsync<InspectionChecklistDomainException>(() => _saveUseCase.ExecuteAsync(
            new SaveInspectionChecklistCommand(
                tenantId,
                "room-long-note",
                [new SaveInspectionChecklistItemCommand(
                    "locks",
                    false,
                    new string('x', InspectionChecklist.MaxNoteLength + 1))])));
    }

    [Test]
    public void Get_WhenRoomDoesNotExist_ThrowsNotFoundException()
    {
        Assert.ThrowsAsync<NotFoundException>(() => _getUseCase.ExecuteAsync(
            new GetInspectionChecklistQuery(Guid.NewGuid(), "missing-room")));
    }

    [Test]
    public void Save_WhenItemsAreMissing_ThrowsRequestValidationException()
    {
        _roomReader.Seed(new Room { Id = "room-missing-items" });

        Assert.ThrowsAsync<RequestValidationException>(() => _saveUseCase.ExecuteAsync(
            new SaveInspectionChecklistCommand(Guid.NewGuid(), "room-missing-items", null)));
    }

    private sealed class FakeRoomReader : IRoomReader
    {
        private readonly Dictionary<string, Room> _rooms = new(StringComparer.OrdinalIgnoreCase);

        public void Seed(Room room) => _rooms[room.Id] = room;

        public Task<Room?> GetByIdAsync(string id, CancellationToken cancellationToken = default) =>
            Task.FromResult(_rooms.TryGetValue(id, out var room) ? room : null);
    }

    private sealed class FakeInspectionChecklistRepository : IInspectionChecklistRepository
    {
        private readonly Dictionary<string, InspectionChecklist> _storage = new(StringComparer.Ordinal);

        public int StoredCount => _storage.Count;

        public Task<InspectionChecklist?> GetAsync(
            Guid tenantId,
            string roomId,
            CancellationToken cancellationToken = default)
        {
            var id = InspectionChecklist.BuildId(tenantId, roomId);
            return Task.FromResult(_storage.TryGetValue(id, out var checklist) ? checklist : null);
        }

        public Task<InspectionChecklist> SaveAsync(
            InspectionChecklist checklist,
            CancellationToken cancellationToken = default)
        {
            _storage[checklist.Id] = checklist;
            return Task.FromResult(checklist);
        }
    }
}
