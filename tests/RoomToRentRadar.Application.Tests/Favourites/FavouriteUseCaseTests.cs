using System.Text.Json;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Application.UseCases.Favourites;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Application.Tests.Favourites;

[TestFixture]
public class FavouriteUseCaseTests
{
    private FakeFavouriteRepository _favouriteRepository = null!;
    private FakeRoomReader _roomRepository = null!;
    private FakeTimeProvider _timeProvider = null!;

    private GetMyFavouritesUseCase _getMyFavouritesUseCase = null!;
    private GetMyFavouriteIdsUseCase _getMyFavouriteIdsUseCase = null!;
    private AddFavouriteUseCase _addFavouriteUseCase = null!;
    private RemoveFavouriteUseCase _removeFavouriteUseCase = null!;
    private SyncFavouritesUseCase _syncFavouritesUseCase = null!;

    [SetUp]
    public void SetUp()
    {
        _favouriteRepository = new FakeFavouriteRepository();
        _roomRepository = new FakeRoomReader();
        _timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 11, 18, 9, 0, 0, TimeSpan.Zero));

        _getMyFavouritesUseCase = new GetMyFavouritesUseCase(_favouriteRepository, _roomRepository);
        _getMyFavouriteIdsUseCase = new GetMyFavouriteIdsUseCase(_favouriteRepository);
        _addFavouriteUseCase = new AddFavouriteUseCase(_favouriteRepository, _roomRepository, _timeProvider);
        _removeFavouriteUseCase = new RemoveFavouriteUseCase(_favouriteRepository);
        _syncFavouritesUseCase = new SyncFavouritesUseCase(_favouriteRepository, _roomRepository, _timeProvider);
    }

    [Test]
    public async Task AddFavourite_WhenRoomIsAvailableAndVerified_ShouldPersistWithCanonicalIdAndReturnAvailableTrue()
    {
        var userId = Guid.NewGuid();
        var room = CreateSampleRoom("Room-ICTU-001", RoomStatus.Available, isVerified: true, thumbnailUrl: "https://example.com/room1.jpg");
        _roomRepository.Seed(room);

        // Pass lowercase input to verify canonical Room.Id is stored
        var result = await _addFavouriteUseCase.ExecuteAsync(userId, "room-ictu-001");

        Assert.Multiple(() =>
        {
            Assert.That(result.RoomId, Is.EqualTo("Room-ICTU-001"));
            Assert.That(result.Id, Is.EqualTo("Room-ICTU-001"));
            Assert.That(result.IsAvailable, Is.True);
            Assert.That(result.IsDeleted, Is.False);
            Assert.That(result.UnavailableMessage, Is.Null);
            Assert.That(result.ThumbnailUrl, Is.EqualTo("https://example.com/room1.jpg"));
            Assert.That(result.FavouritedAtUtc, Is.EqualTo(_timeProvider.GetUtcNow()));
        });

        var stored = await _favouriteRepository.GetByUserAndRoomIdAsync(userId, "ROOM-ICTU-001");
        Assert.That(stored, Is.Not.Null);
        Assert.That(stored!.RoomId, Is.EqualTo("Room-ICTU-001"));
    }

    [Test]
    public async Task AddFavourite_WhenRoomIsAlreadyFavourited_ShouldBeIdempotentAndPreserveOriginalTimestamp()
    {
        var userId = Guid.NewGuid();
        var originalTime = _timeProvider.GetUtcNow();
        var room = CreateSampleRoom("room-ictu-001", RoomStatus.Available, isVerified: true);
        _roomRepository.Seed(room);

        var first = await _addFavouriteUseCase.ExecuteAsync(userId, "room-ictu-001");

        _timeProvider.Advance(TimeSpan.FromMinutes(30));
        var second = await _addFavouriteUseCase.ExecuteAsync(userId, "  ROOM-ICTU-001  ");

        var count = await _favouriteRepository.CountByUserIdAsync(userId);
        Assert.Multiple(() =>
        {
            Assert.That(count, Is.EqualTo(1));
            Assert.That(second.RoomId, Is.EqualTo(first.RoomId));
            Assert.That(second.FavouritedAtUtc, Is.EqualTo(originalTime));
        });
    }

    [TestCase(RoomStatus.Rented)]
    [TestCase(RoomStatus.Pending)]
    [TestCase(RoomStatus.UnderMaintenance)]
    public async Task AddFavourite_WhenRoomIsVerifiedButNotAvailable_ShouldAllowAddingForUndoAndReturnIsAvailableFalse(RoomStatus status)
    {
        var userId = Guid.NewGuid();
        var room = CreateSampleRoom("room-undo-01", status, isVerified: true);
        _roomRepository.Seed(room);

        var result = await _addFavouriteUseCase.ExecuteAsync(userId, "room-undo-01");

        Assert.Multiple(() =>
        {
            Assert.That(result.RoomId, Is.EqualTo("room-undo-01"));
            Assert.That(result.IsAvailable, Is.False);
            Assert.That(result.Status, Is.EqualTo(status.ToString()));
            Assert.That(result.UnavailableMessage, Is.Not.Null.And.Not.Empty);
        });
    }

    [Test]
    public void AddFavourite_WhenRoomDoesNotExist_ShouldThrowNotFoundException()
    {
        var userId = Guid.NewGuid();

        Assert.ThrowsAsync<NotFoundException>(async () =>
            await _addFavouriteUseCase.ExecuteAsync(userId, "non-existent-room"));
    }

    [Test]
    public void AddFavourite_WhenRoomIsUnverified_ShouldThrowRequestValidationException()
    {
        var userId = Guid.NewGuid();
        _roomRepository.Seed(CreateSampleRoom("room-unverified-01", RoomStatus.Available, isVerified: false));

        var ex = Assert.ThrowsAsync<RequestValidationException>(async () =>
            await _addFavouriteUseCase.ExecuteAsync(userId, "room-unverified-01"));

        Assert.That(ex!.Errors.ContainsKey("roomId"), Is.True);
    }

    [TestCase("")]
    [TestCase("   ")]
    [TestCase("room/invalid")]
    [TestCase("room\\invalid")]
    [TestCase("room?invalid")]
    [TestCase("room#invalid")]
    public void AddFavourite_WhenRoomIdIsInvalid_ShouldThrowRequestValidationException(string invalidRoomId)
    {
        var userId = Guid.NewGuid();

        var ex = Assert.ThrowsAsync<RequestValidationException>(async () =>
            await _addFavouriteUseCase.ExecuteAsync(userId, invalidRoomId));

        Assert.That(ex!.Errors.ContainsKey("roomId"), Is.True);
    }

    [Test]
    public async Task AddFavourite_WhenUserReachesMaxFavouritesQuota_ShouldThrowRequestValidationException()
    {
        var userId = Guid.NewGuid();
        for (var i = 1; i <= AddFavouriteUseCase.MaxFavouritesPerUser; i++)
        {
            var id = $"room-{i:D3}";
            _roomRepository.Seed(CreateSampleRoom(id, RoomStatus.Available, isVerified: true));
            await _favouriteRepository.AddIfNotExistsAsync(FavouriteRoom.Create(userId, id, _timeProvider.GetUtcNow()));
        }

        _roomRepository.Seed(CreateSampleRoom("room-overflow", RoomStatus.Available, isVerified: true));

        var ex = Assert.ThrowsAsync<RequestValidationException>(async () =>
            await _addFavouriteUseCase.ExecuteAsync(userId, "room-overflow"));

        Assert.That(ex!.Errors.ContainsKey("favourites"), Is.True);
    }

    [Test]
    public async Task RemoveFavourite_WhenRoomIsNotFavourited_ShouldCompleteIdempotentlyWithoutError()
    {
        var userId = Guid.NewGuid();

        Assert.DoesNotThrowAsync(async () =>
            await _removeFavouriteUseCase.ExecuteAsync(userId, "room-never-favourited"));
    }

    [Test]
    public async Task GetMyFavourites_WhenRoomsBecomeRentedUnverifiedOrDeleted_ShouldReturnFailClosedAvailabilityStates()
    {
        var userId = Guid.NewGuid();

        var availableRoom = CreateSampleRoom("room-1-avail", RoomStatus.Available, isVerified: true);
        var rentedRoom = CreateSampleRoom("room-2-rented", RoomStatus.Rented, isVerified: true);
        var unverifiedRoom = CreateSampleRoom("room-3-unverified", RoomStatus.Available, isVerified: false);

        _roomRepository.Seed(availableRoom);
        _roomRepository.Seed(rentedRoom);
        _roomRepository.Seed(unverifiedRoom);
        // "room-4-deleted" is intentionally NOT seeded in _roomRepository to simulate hard deletion

        await _favouriteRepository.AddIfNotExistsAsync(FavouriteRoom.Create(userId, "room-1-avail", _timeProvider.GetUtcNow().AddMinutes(1)));
        await _favouriteRepository.AddIfNotExistsAsync(FavouriteRoom.Create(userId, "room-2-rented", _timeProvider.GetUtcNow().AddMinutes(2)));
        await _favouriteRepository.AddIfNotExistsAsync(FavouriteRoom.Create(userId, "room-3-unverified", _timeProvider.GetUtcNow().AddMinutes(3)));
        await _favouriteRepository.AddIfNotExistsAsync(FavouriteRoom.Create(userId, "room-4-deleted", _timeProvider.GetUtcNow().AddMinutes(4)));

        var result = await _getMyFavouritesUseCase.ExecuteAsync(userId);

        Assert.That(result.TotalCount, Is.EqualTo(4));
        Assert.Multiple(() =>
        {
            // Ordered by CreatedAtUtc DESC
            Assert.That(result.Items[0].RoomId, Is.EqualTo("room-4-deleted"));
            Assert.That(result.Items[0].IsAvailable, Is.False);
            Assert.That(result.Items[0].IsDeleted, Is.True);
            Assert.That(result.Items[0].Status, Is.EqualTo("Deleted"));
            Assert.That(result.Items[0].UnavailableMessage, Is.Not.Null.And.Not.Empty);

            Assert.That(result.Items[1].RoomId, Is.EqualTo("room-3-unverified"));
            Assert.That(result.Items[1].IsAvailable, Is.False);
            Assert.That(result.Items[1].IsDeleted, Is.False);

            Assert.That(result.Items[2].RoomId, Is.EqualTo("room-2-rented"));
            Assert.That(result.Items[2].IsAvailable, Is.False);
            Assert.That(result.Items[2].Status, Is.EqualTo("Rented"));

            Assert.That(result.Items[3].RoomId, Is.EqualTo("room-1-avail"));
            Assert.That(result.Items[3].IsAvailable, Is.True);
            Assert.That(result.Items[3].UnavailableMessage, Is.Null);
        });
    }

    [Test]
    public async Task GetMyFavourites_HidesCoordinatesAfterRoomReturnsToPending()
    {
        var userId = Guid.NewGuid();
        var room = CreateSampleRoom("room-with-location", RoomStatus.Available, isVerified: true);
        room.Latitude = 21.5944;
        room.Longitude = 105.8482;
        _roomRepository.Seed(room);
        await _addFavouriteUseCase.ExecuteAsync(userId, room.Id);

        var published = (await _getMyFavouritesUseCase.ExecuteAsync(userId)).Items.Single();
        room.Status = RoomStatus.Pending;
        room.IsVerified = false;
        var pending = (await _getMyFavouritesUseCase.ExecuteAsync(userId)).Items.Single();

        Assert.Multiple(() =>
        {
            Assert.That(published.Latitude, Is.EqualTo(21.5944));
            Assert.That(published.Longitude, Is.EqualTo(105.8482));
            Assert.That(pending.IsAvailable, Is.False);
            Assert.That(pending.Latitude, Is.Null);
            Assert.That(pending.Longitude, Is.Null);
        });
    }

    [Test]
    public async Task GetAndSync_WhenEmpty_ShouldSkipRoomLookupAndForwardCancellation()
    {
        var userId = Guid.NewGuid();
        using var cancellation = new CancellationTokenSource();
        var token = cancellation.Token;

        var list = await _getMyFavouritesUseCase.ExecuteAsync(userId, token);
        var sync = await _syncFavouritesUseCase.ExecuteAsync(userId, [], token);

        Assert.Multiple(() =>
        {
            Assert.That(list.Items, Is.Empty);
            Assert.That(list.TotalCount, Is.Zero);
            Assert.That(sync.Favourites, Is.Empty);
            Assert.That(sync.TotalCount, Is.Zero);
            Assert.That(_roomRepository.BatchReads, Is.Empty);
            Assert.That(_favouriteRepository.ListReadTokens, Is.EqualTo(new[] { token, token, token }));
        });
    }

    [Test]
    public async Task GetAndSync_WhenReadingSameFavourites_ShouldReturnEquivalentOrderedProjection()
    {
        var userId = Guid.NewGuid();
        using var cancellation = new CancellationTokenSource();
        var token = cancellation.Token;
        var now = _timeProvider.GetUtcNow();
        var visible = CreateSampleRoom("Room-Z", RoomStatus.Available, isVerified: true);
        visible.Latitude = 21.5;
        visible.Longitude = 105.8;
        var hidden = CreateSampleRoom("room-a", RoomStatus.Pending, isVerified: false);
        hidden.Latitude = 21.6;
        hidden.Longitude = 105.9;
        _roomRepository.Seed(visible);
        _roomRepository.Seed(hidden);
        await _favouriteRepository.AddIfNotExistsAsync(FavouriteRoom.Create(userId, "ROOM-Z", now));
        await _favouriteRepository.AddIfNotExistsAsync(FavouriteRoom.Create(userId, "room-a", now));
        await _favouriteRepository.AddIfNotExistsAsync(FavouriteRoom.Create(userId, "room-missing", now.AddMinutes(1)));

        var list = await _getMyFavouritesUseCase.ExecuteAsync(userId, token);
        var sync = await _syncFavouritesUseCase.ExecuteAsync(userId, [], token);

        Assert.That(list.Items.Select(item => item.RoomId), Is.EqualTo(new[] { "room-missing", "Room-Z", "room-a" }));
        Assert.Multiple(() =>
        {
            Assert.That(JsonSerializer.Serialize(sync.Favourites), Is.EqualTo(JsonSerializer.Serialize(list.Items)));
            Assert.That(sync.TotalCount, Is.EqualTo(list.TotalCount));
            Assert.That(list.Items[0].IsDeleted, Is.True);
            Assert.That(list.Items[0].IsAvailable, Is.False);
            Assert.That(list.Items[2].Latitude, Is.Null);
            Assert.That(list.Items[2].Longitude, Is.Null);
            Assert.That(list.Items[1].Latitude, Is.EqualTo(21.5));
            Assert.That(list.Items[1].Longitude, Is.EqualTo(105.8));
            Assert.That(list.Items[1].Price, Is.EqualTo(visible.Price));
            Assert.That(_favouriteRepository.ListReadTokens, Is.EqualTo(new[] { token, token, token }));
            Assert.That(_roomRepository.BatchReads, Has.Count.EqualTo(2));
        });

        foreach (var read in _roomRepository.BatchReads)
        {
            Assert.That(read.RoomIds, Is.EqualTo(new[] { "room-missing", "ROOM-Z", "room-a" }));
            Assert.That(read.Token, Is.EqualTo(token));
        }
    }

    [Test]
    public async Task SyncFavourites_WhenNullOrEmptyPayload_ShouldReturnExistingFavouritesWithZeroAdded()
    {
        var userId = Guid.NewGuid();
        _roomRepository.Seed(CreateSampleRoom("room-existing", RoomStatus.Available, isVerified: true));
        await _addFavouriteUseCase.ExecuteAsync(userId, "room-existing");

        var nullResult = await _syncFavouritesUseCase.ExecuteAsync(userId, null);
        var emptyResult = await _syncFavouritesUseCase.ExecuteAsync(userId, Array.Empty<string?>());

        Assert.Multiple(() =>
        {
            Assert.That(nullResult.AddedCount, Is.EqualTo(0));
            Assert.That(nullResult.TotalCount, Is.EqualTo(1));
            Assert.That(emptyResult.AddedCount, Is.EqualTo(0));
            Assert.That(emptyResult.TotalCount, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task SyncFavourites_WhenPayloadContainsDuplicatesInvalidAndNonExistentIds_ShouldMergeValidAndSkipInvalid()
    {
        var userId = Guid.NewGuid();
        _roomRepository.Seed(CreateSampleRoom("Room-01", RoomStatus.Available, isVerified: true));
        _roomRepository.Seed(CreateSampleRoom("Room-02", RoomStatus.Rented, isVerified: true));
        _roomRepository.Seed(CreateSampleRoom("Room-Unverified", RoomStatus.Available, isVerified: false));

        var payload = new string?[]
        {
            "room-01",
            "  ROOM-01 ",
            "Room-02",
            "missing-room-99",
            "Room-Unverified",
            "bad/room#id",
            "",
            "   ",
            null
        };

        using var cancellation = new CancellationTokenSource();
        var token = cancellation.Token;
        var result = await _syncFavouritesUseCase.ExecuteAsync(userId, payload, token);

        Assert.Multiple(() =>
        {
            Assert.That(result.AddedCount, Is.EqualTo(2));
            Assert.That(result.TotalCount, Is.EqualTo(2));
            Assert.That(result.Favourites.Select(f => f.RoomId), Is.EquivalentTo(new[] { "Room-01", "Room-02" }));
            Assert.That(result.SkippedRoomIds, Is.EquivalentTo(new[] { "missing-room-99", "Room-Unverified", "bad/room#id" }));
            Assert.That(_favouriteRepository.ListReadTokens, Is.EqualTo(new[] { token, token }));
            Assert.That(_roomRepository.BatchReads.Select(read => read.Token), Is.EqualTo(new[] { token, token }));
            Assert.That(_roomRepository.BatchReads[0].RoomIds,
                Is.EqualTo(new[] { "room-01", "Room-02", "missing-room-99", "Room-Unverified" }));
            Assert.That(_roomRepository.BatchReads[1].RoomIds, Is.EqualTo(new[] { "Room-01", "Room-02" }));
        });
    }

    [Test]
    public void SyncFavourites_WhenBatchExceedsMaxSyncBatchSize_ShouldThrowRequestValidationException()
    {
        var userId = Guid.NewGuid();
        var oversizedBatch = Enumerable.Range(1, SyncFavouritesUseCase.MaxSyncBatchSize + 1)
            .Select(i => (string?)$"room-{i}")
            .ToList();

        var ex = Assert.ThrowsAsync<RequestValidationException>(async () =>
            await _syncFavouritesUseCase.ExecuteAsync(userId, oversizedBatch));

        Assert.That(ex!.Errors.ContainsKey("roomIds"), Is.True);
    }

    private static Room CreateSampleRoom(
        string id,
        RoomStatus status,
        bool isVerified,
        string? thumbnailUrl = null)
    {
        return new Room
        {
            Id = id,
            Title = $"Room {id}",
            Description = "Sample description",
            Price = 2000000m,
            Deposit = 1000000m,
            Area = 22.5,
            Address = "Z115 Street, Thai Nguyen",
            RoomType = "Private",
            Status = status,
            IsVerified = isVerified,
            ThumbnailUrl = thumbnailUrl,
            Amenities = ["Wifi", "Air conditioner"]
        };
    }

    private sealed class FakeTimeProvider : TimeProvider
    {
        private DateTimeOffset _now;

        public FakeTimeProvider(DateTimeOffset initialUtcNow)
        {
            _now = initialUtcNow;
        }

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan delta) => _now = _now.Add(delta);
    }

    private sealed class FakeFavouriteRepository : IFavouriteRepository
    {
        private readonly object _gate = new();
        private readonly Dictionary<string, FavouriteRoom> _store = new(StringComparer.Ordinal);

        public List<CancellationToken> ListReadTokens { get; } = [];

        public Task<FavouriteRoom?> GetByUserAndRoomIdAsync(Guid userId, string roomId, CancellationToken cancellationToken = default)
        {
            lock (_gate)
            {
                var id = FavouriteRoom.BuildId(userId, roomId);
                return Task.FromResult(_store.GetValueOrDefault(id));
            }
        }

        public Task<IReadOnlyList<FavouriteRoom>> GetByUserIdAsync(Guid userId, CancellationToken cancellationToken = default)
        {
            lock (_gate)
            {
                ListReadTokens.Add(cancellationToken);
                return Task.FromResult<IReadOnlyList<FavouriteRoom>>(_store.Values.Where(f => f.UserId == userId).ToList());
            }
        }

        public Task<int> CountByUserIdAsync(Guid userId, CancellationToken cancellationToken = default)
        {
            lock (_gate)
            {
                return Task.FromResult(_store.Values.Count(f => f.UserId == userId));
            }
        }

        public Task<(FavouriteRoom Favourite, bool WasCreated)> AddIfNotExistsAsync(FavouriteRoom favourite, CancellationToken cancellationToken = default)
        {
            lock (_gate)
            {
                var created = _store.TryAdd(favourite.Id, favourite);
                return Task.FromResult((_store[favourite.Id], created));
            }
        }

        public Task<(FavouriteRoom? Favourite, FavouriteAddStatus Status)> TryAddWithQuotaAsync(
            FavouriteRoom favourite,
            int maxQuota,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(favourite);
            ArgumentOutOfRangeException.ThrowIfLessThan(maxQuota, 1);
            cancellationToken.ThrowIfCancellationRequested();

            lock (_gate)
            {
                if (_store.TryGetValue(favourite.Id, out var existing))
                {
                    return Task.FromResult<(FavouriteRoom?, FavouriteAddStatus)>((existing, FavouriteAddStatus.AlreadyExists));
                }

                if (_store.Values.Count(f => f.UserId == favourite.UserId) >= maxQuota)
                {
                    return Task.FromResult<(FavouriteRoom?, FavouriteAddStatus)>((null, FavouriteAddStatus.QuotaExceeded));
                }

                _store.Add(favourite.Id, favourite);
                return Task.FromResult<(FavouriteRoom?, FavouriteAddStatus)>((favourite, FavouriteAddStatus.Created));
            }
        }

        public Task RemoveAsync(Guid userId, string roomId, CancellationToken cancellationToken = default)
        {
            lock (_gate)
            {
                _store.Remove(FavouriteRoom.BuildId(userId, roomId));
                return Task.CompletedTask;
            }
        }
    }

    [Test]
    public async Task RoomReader_DefaultBatch_TrimsAndDeduplicatesIdsAndForwardsCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        var token = cancellation.Token;
        var reader = new PointReadOnlyReader();
        IRoomReader port = reader;

        var empty = await port.GetByIdsAsync([], token);
        Assert.That(empty, Is.Empty);
        Assert.That(reader.Reads, Is.Empty);

        var rooms = await port.GetByIdsAsync([" ", " room-a ", "ROOM-A", "missing"], token);

        Assert.Multiple(() =>
        {
            Assert.That(rooms.Select(room => room.Id), Is.EqualTo(new[] { "Room-A" }));
            Assert.That(reader.Reads, Is.EqualTo(new[] { ("room-a", token), ("missing", token) }));
        });
    }

    [Test]
    public async Task RoomRepository_InheritsRoomReaderContractAndDefaultBatchWithoutRedeclaration()
    {
        using var cancellation = new CancellationTokenSource();
        var token = cancellation.Token;
        var repository = new MinimalPointRoomRepository();
        IRoomRepository repositoryPort = repository;

        var rooms = await repositoryPort.GetByIdsAsync([" room-a ", "ROOM-A", "missing"], token);

        Assert.Multiple(() =>
        {
            Assert.That(typeof(IRoomRepository).GetInterfaces(), Does.Contain(typeof(IRoomReader)));
            Assert.That(typeof(IRoomRepository).GetMethod(nameof(IRoomReader.GetByIdAsync)), Is.Null);
            Assert.That(typeof(IRoomRepository).GetMethod(nameof(IRoomReader.GetByIdsAsync)), Is.Null);
            Assert.That(typeof(FakeRoomReader).GetInterfaces(), Is.EqualTo(new[] { typeof(IRoomReader) }));
            Assert.That(rooms.Select(room => room.Id), Is.EqualTo(new[] { "Room-A" }));
            Assert.That(repository.Reads, Is.EqualTo(new[] { ("room-a", token), ("missing", token) }));
        });
    }

    [Test]
    public async Task AddFavourite_ForwardsCancellationTokenToRoomReader()
    {
        var userId = Guid.NewGuid();
        using var cancellation = new CancellationTokenSource();
        var token = cancellation.Token;
        _roomRepository.Seed(CreateSampleRoom("Room-Token-01", RoomStatus.Available, isVerified: true));

        await _addFavouriteUseCase.ExecuteAsync(userId, "room-token-01", token);
        await _addFavouriteUseCase.ExecuteAsync(userId, "ROOM-TOKEN-01", token);

        Assert.That(_roomRepository.PointReads, Is.EqualTo(new[]
        {
            ("room-token-01", token),
            ("Room-Token-01", token)
        }));
    }

    private sealed class PointReadOnlyReader : IRoomReader
    {
        public List<(string Id, CancellationToken Token)> Reads { get; } = [];

        public Task<Room?> GetByIdAsync(string id, CancellationToken cancellationToken = default)
        {
            Reads.Add((id, cancellationToken));
            return Task.FromResult<Room?>(id.Equals("room-a", StringComparison.OrdinalIgnoreCase)
                ? new Room { Id = "Room-A" }
                : null);
        }
    }

    private sealed class MinimalPointRoomRepository : IRoomRepository
    {
        public List<(string Id, CancellationToken Token)> Reads { get; } = [];

        public Task<Room?> GetByIdAsync(string id, CancellationToken cancellationToken = default)
        {
            Reads.Add((id, cancellationToken));
            return Task.FromResult<Room?>(id.Equals("room-a", StringComparison.OrdinalIgnoreCase)
                ? new Room { Id = "Room-A" }
                : null);
        }

        public Task<IReadOnlyList<Room>> GetSimilarRoomsAsync(string roomId, decimal price, double area, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Room>>([]);

        public Task<(IReadOnlyList<Room> Items, int TotalCount)> SearchAsync(DTOs.SearchRoomsQuery query, CancellationToken ct = default) =>
            Task.FromResult<(IReadOnlyList<Room>, int)>(([], 0));
    }

    private sealed class FakeRoomReader : IRoomReader
    {
        private readonly Dictionary<string, Room> _rooms = new(StringComparer.OrdinalIgnoreCase);

        public List<(string Id, CancellationToken Token)> PointReads { get; } = [];

        public List<(string[] RoomIds, CancellationToken Token)> BatchReads { get; } = [];

        public void Seed(Room room) => _rooms[room.Id] = room;

        public Task<Room?> GetByIdAsync(string id, CancellationToken cancellationToken = default)
        {
            PointReads.Add((id, cancellationToken));
            _rooms.TryGetValue(id.Trim(), out var room);
            return Task.FromResult(room);
        }

        public Task<IReadOnlyList<Room>> GetByIdsAsync(IReadOnlyCollection<string> ids, CancellationToken cancellationToken = default)
        {
            BatchReads.Add((ids.ToArray(), cancellationToken));
            var matched = ids
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Select(id => _rooms.TryGetValue(id.Trim(), out var room) ? room : null)
                .Where(r => r is not null)
                .Cast<Room>()
                .ToList();

            return Task.FromResult<IReadOnlyList<Room>>(matched);
        }

    }
}
