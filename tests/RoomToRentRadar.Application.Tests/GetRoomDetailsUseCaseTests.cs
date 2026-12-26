using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Application.UseCases;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.ValueObjects;
using ModerationStatus = RoomToRentRadar.Domain.Enums.ModerationStatus;
using RoomStatus = RoomToRentRadar.Domain.Entities.RoomStatus;

namespace RoomToRentRadar.Application.Tests;

public class GetRoomDetailsUseCaseTests
{
    [TestCase(false)]
    [TestCase(true)]
    public async Task ExecuteAsync_WhenMaskingHouseRuleIdentifiers_PreservesExtendedRules(bool persisted)
    {
        var landlordId = Guid.NewGuid();
        var policy = HouseRulesPolicy.Create("22:00 - 06:00", "Visitors allowed", "Cooking allowed", "One bike",
            accessHoursType: AccessHoursType.Curfew, curfewTime: new TimeOnly(23, 0),
            livesWithLandlord: false, allowsPets: false, allowsCooking: true,
            visitorPolicy: VisitorPolicy.Conditional, visitorConditions: "Before 21:00",
            tenantGenderPreference: TenantGenderPreference.Female,
            minimumLeaseMonths: 6, paymentCycleMonths: 3, hasRentalContract: true);
        var room = new Room
        {
            Id = "extended-rules-room", LandlordId = landlordId, Status = RoomStatus.Available,
            RentalRules = policy.ToRentalRules(), LastUpdatedDate = new DateTime(2026, 12, 20, 0, 0, 0, DateTimeKind.Unspecified)
        };
        _roomRepository.Add(room);
        if (persisted)
        {
            var (rules, revision) = RoomHouseRules.CreateInitial(room.Id, landlordId, policy, landlordId,
                isAdmin: false, changeNote: "Initial", utcNow: DateTimeOffset.UtcNow);
            await _houseRulesRepository.SaveAsync(rules, revision);
        }

        var hidden = await _useCase.ExecuteAsync(room.Id, isUserAuthenticated: true);
        room.IsPublished = true;
        var visible = await _useCase.ExecuteAsync(room.Id, isUserAuthenticated: false);

        Assert.Multiple(() =>
        {
            Assert.That(hidden.StructuredHouseRules!.LandlordId, Is.Null);
            Assert.That(hidden.StructuredHouseRules.UpdatedByUserId, Is.Null);
            Assert.That(visible.StructuredHouseRules!.LandlordId, Is.EqualTo(landlordId));
            Assert.That(visible.StructuredHouseRules.UpdatedByUserId, Is.EqualTo(landlordId));
            foreach (var dto in new[] { hidden.StructuredHouseRules, visible.StructuredHouseRules })
            {
                Assert.That(dto.IsLegacyFallback, Is.EqualTo(!persisted));
                Assert.That(dto.AccessHoursType, Is.EqualTo(AccessHoursType.Curfew));
                Assert.That(dto.CurfewTime, Is.EqualTo("23:00"));
                Assert.That(dto.LivesWithLandlord, Is.False);
                Assert.That(dto.AllowsPets, Is.False);
                Assert.That(dto.AllowsCooking, Is.True);
                Assert.That(dto.VisitorPolicy, Is.EqualTo(VisitorPolicy.Conditional));
                Assert.That(dto.VisitorConditions, Is.EqualTo("Before 21:00"));
                Assert.That(dto.TenantGenderPreference, Is.EqualTo(TenantGenderPreference.Female));
                Assert.That(dto.MinimumLeaseMonths, Is.EqualTo(6));
                Assert.That(dto.PaymentCycleMonths, Is.EqualTo(3));
                Assert.That(dto.HasRentalContract, Is.True);
            }
            if (!persisted)
            {
                Assert.That(hidden.StructuredHouseRules.UpdatedAtUtc!.Value.Offset, Is.EqualTo(TimeSpan.Zero));
            }
        });
    }

    private FakeRoomRepository _roomRepository = null!;
    private FakeHouseRulesRepository _houseRulesRepository = null!;
    private GetRoomDetailsUseCase _useCase = null!;

    [SetUp]
    public void SetUp()
    {
        _roomRepository = new FakeRoomRepository();
        _houseRulesRepository = new FakeHouseRulesRepository();
        _useCase = new GetRoomDetailsUseCase(_roomRepository, _houseRulesRepository);
    }

    [Test]
    public async Task ExecuteAsync_WhenRoomNotFound_ShouldThrowNotFoundException()
    {
        Assert.ThrowsAsync<NotFoundException>(async () =>
            await _useCase.ExecuteAsync("non-existent", isUserAuthenticated: true));
    }

    [TestCase(RoomStatus.Available, true, false, true)]
    [TestCase(RoomStatus.Available, false, true, true)]
    [TestCase(RoomStatus.Available, false, false, false)]
    [TestCase(RoomStatus.Rented, true, true, false)]
    public async Task ExecuteAsync_CoordinatesAreVisibleForDisplayableRooms(
        RoomStatus status,
        bool verified,
        bool published,
        bool expectedVisible)
    {
        _roomRepository.Add(new Room
        {
            Id = "coordinate-room",
            Status = status,
            IsVerified = verified,
            IsPublished = published,
            Latitude = 21.5,
            Longitude = 105.8
        });

        var result = await _useCase.ExecuteAsync("coordinate-room", isUserAuthenticated: false);

        Assert.Multiple(() =>
        {
            Assert.That(result.Latitude, Is.EqualTo(expectedVisible ? 21.5 : null));
            Assert.That(result.Longitude, Is.EqualTo(expectedVisible ? 105.8 : null));
        });
    }

    [Test]
    public async Task ExecuteAsync_WhenRoomIsAvailableAndUserAuthenticated_ShouldReturnActualPhoneAndExtendedDetails()
    {
        var landlordId = Guid.NewGuid();
        var room = new Room
        {
            Id = "room-01",
            Title = "Phòng trọ đẹp",
            Price = 2000000m,
            Deposit = 2000000m,
            Area = 20,
            Address = "123 Đường Láng",
            Status = RoomStatus.Available,
            IsPublished = true,
            IsVerified = false,
            LandlordId = landlordId,
            AvailableRoomCount = 2,
            MaxOccupants = 3,
            AvailableFrom = new DateOnly(2026, 12, 25),
            Amenities = [AmenityCatalog.Codes.Wifi, AmenityCatalog.Codes.WaterHeater],
            RentalFees = RentalFees.Create(
                electricityFee: UtilityFee.Create(UtilityFeeKind.Electricity, 3800m, FeeBillingType.PerKwh, "electricityFee")),
            ContactInformation = ContactInformation.Create("Chủ Trọ A", "0987654321", "0987654321", LandlordType.Broker)
        };
        room.UpdateContactInformation(room.ContactInformation);
        _roomRepository.Add(room);

        var result = await _useCase.ExecuteAsync("room-01", isUserAuthenticated: true);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsAvailable, Is.True);
            Assert.That(result.IsPublished, Is.True);
            Assert.That(result.IsVerified, Is.False);
            Assert.That(result.UnavailableMessage, Is.Null);
            Assert.That(result.Address, Is.EqualTo("123 Đường Láng"));
            Assert.That(result.LandlordId, Is.EqualTo(landlordId));
            Assert.That(result.LandlordPhone, Is.EqualTo("0987654321"));
            Assert.That(result.ContactInformation!.ContactName, Is.EqualTo("Chủ Trọ A"));
            Assert.That(result.ContactInformation.ContactPhone, Is.EqualTo("0987654321"));
            Assert.That(result.ContactInformation.ContactZalo, Is.EqualTo("0987654321"));
            Assert.That(result.ContactInformation.LandlordType, Is.EqualTo("Broker"));
            Assert.That(result.AvailableRoomCount, Is.EqualTo(2));
            Assert.That(result.MaxOccupants, Is.EqualTo(3));
            Assert.That(result.AvailableFrom, Is.EqualTo("2026-12-25"));
            Assert.That(result.RentalFees!.ElectricityFee!.Amount, Is.EqualTo(3800m));
            Assert.That(result.Amenities, Is.EqualTo(new[] { "wifi", "water_heater" }));
            Assert.That(result.SimilarRooms, Is.Empty);
        });
    }

    [Test]
    public async Task ExecuteAsync_WhenRoomIsAvailableAndUserAnonymous_ShouldMaskLandlordPhoneAndZalo()
    {
        var room = new Room
        {
            Id = "room-02",
            Title = "Phòng trọ giá tốt",
            Price = 1800000m,
            Area = 18,
            Address = "456 Cầu Giấy",
            Status = RoomStatus.Available,
            IsVerified = true,
            ContactInformation = ContactInformation.Create("Chủ Trọ B", "0987654321", "0987654321", LandlordType.Owner)
        };
        room.UpdateContactInformation(room.ContactInformation);
        _roomRepository.Add(room);

        var result = await _useCase.ExecuteAsync("room-02", isUserAuthenticated: false);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsAvailable, Is.True);
            Assert.That(result.Address, Is.EqualTo("456 Cầu Giấy"));
            Assert.That(result.LandlordPhone, Is.EqualTo("*** (Yêu cầu xác thực để xem)"));
            Assert.That(result.ContactInformation!.ContactName, Is.EqualTo("Chủ Trọ B"));
            Assert.That(result.ContactInformation.ContactPhone, Is.EqualTo("*** (Yêu cầu xác thực để xem)"));
            Assert.That(result.ContactInformation.ContactZalo, Is.Null);
        });
    }

    [Test]
    public async Task ExecuteAsync_WhenRoomIsUnavailable_ShouldMaskSensitiveDataAndReturnSimilarRooms()
    {
        var unavailableRoom = new Room
        {
            Id = "room-03",
            Title = "Phòng trọ đã thuê",
            Price = 2000000m,
            Area = 22,
            Address = "789 Kim Mã",
            ThumbnailUrl = "https://cdn.example.test/unavailable-thumbnail.jpg",
            ImageUrls = ["https://cdn.example.test/unavailable-image.jpg"],
            LandlordPhone = "0987654321",
            Status = RoomStatus.Rented,
            IsVerified = true
        };
        _roomRepository.Add(unavailableRoom);

        var similarRoom = new Room
        {
            Id = "room-04",
            Title = "Phòng tương tự",
            Price = 2100000m,
            Area = 20,
            ThumbnailUrl = "https://cdn.example.test/room-04.jpg",
            Address = "790 Kim Mã",
            Status = RoomStatus.Available,
            IsPublished = true,
            IsVerified = false
        };
        _roomRepository.Add(similarRoom);

        var result = await _useCase.ExecuteAsync("room-03", isUserAuthenticated: true);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsAvailable, Is.False);
            Assert.That(result.UnavailableMessage, Is.EqualTo("Phòng này hiện không khả dụng."));
            Assert.That(result.Address, Is.Empty);
            Assert.That(result.LandlordPhone, Is.Empty);
            Assert.That(result.ThumbnailUrl, Is.Null);
            Assert.That(result.ImageUrls, Is.Empty);
            Assert.That(result.SimilarRooms, Has.Count.EqualTo(1));
            Assert.That(result.SimilarRooms[0].Id, Is.EqualTo("room-04"));
            Assert.That(result.SimilarRooms[0].ThumbnailUrl, Is.EqualTo("https://cdn.example.test/room-04.jpg"));
        });
    }

    [Test]
    public async Task ExecuteAsync_WhenRoomHasAvailableStatusButIsNotDisplayable_ShouldMaskSensitiveDataAndReturnSimilarRooms()
    {
        var unpublishedDraft = new Room
        {
            Id = "room-unpublished-available",
            Title = "Phòng nháp chưa publish",
            Price = 2000000m,
            Area = 22,
            Address = "88 Đường Z115",
            AdministrativeAddress = AdministrativeAddress.Create("19", "01840", "88 Đường Z115"),
            ThumbnailUrl = "https://cdn.example.test/draft-thumb.jpg",
            ImageUrls = ["https://cdn.example.test/draft-1.jpg"],
            Latitude = 21.5855,
            Longitude = 105.8075,
            LandlordId = Guid.NewGuid(),
            Status = RoomStatus.Available,
            IsVerified = false,
            IsPublished = false,
            ContactInformation = ContactInformation.Create("Chủ Trọ Nháp", "0911222333", "0911222333", LandlordType.Owner)
        };
        unpublishedDraft.UpdateContactInformation(unpublishedDraft.ContactInformation);
        _roomRepository.Add(unpublishedDraft);

        var displayableSimilar = new Room
        {
            Id = "room-public-similar",
            Title = "Phòng đang hiển thị công khai",
            Price = 2050000m,
            Area = 21,
            Address = "90 Đường Z115",
            Status = RoomStatus.Available,
            IsPublished = true
        };
        _roomRepository.Add(displayableSimilar);

        var result = await _useCase.ExecuteAsync("room-unpublished-available", isUserAuthenticated: true);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsAvailable, Is.False);
            Assert.That(result.UnavailableMessage, Is.EqualTo("Phòng này hiện không khả dụng."));
            Assert.That(result.Address, Is.Empty);
            Assert.That(result.AdministrativeAddress, Is.Null);
            Assert.That(result.Latitude, Is.Null);
            Assert.That(result.Longitude, Is.Null);
            Assert.That(result.LandlordId, Is.Null);
            Assert.That(result.StructuredHouseRules!.LandlordId, Is.Null);
            Assert.That(result.StructuredHouseRules.UpdatedByUserId, Is.Null);
            Assert.That(result.LandlordPhone, Is.Empty);
            Assert.That(result.ContactInformation, Is.Null);
            Assert.That(result.ThumbnailUrl, Is.Null);
            Assert.That(result.ImageUrls, Is.Empty);
            Assert.That(result.Images, Is.Empty);
            Assert.That(result.SimilarRooms, Has.Count.EqualTo(1));
            Assert.That(result.SimilarRooms[0].Id, Is.EqualTo("room-public-similar"));
        });
    }

    [Test]
    public async Task ExecuteAsync_WhenNonDisplayableRoomHasPersistedHouseRules_ShouldMaskNestedLandlordIdentifiers()
    {
        var landlordId = Guid.NewGuid();
        var room = new Room
        {
            Id = "room-nonpublic-rules",
            Title = "Phòng nháp có nội quy",
            Price = 2200000m,
            Area = 24,
            Status = RoomStatus.Available,
            IsVerified = false,
            IsPublished = false,
            LandlordId = landlordId
        };
        _roomRepository.Add(room);

        var policy = HouseRulesPolicy.Create("22:00 - 06:00", "Không khách qua đêm", "Nấu bếp từ", "Miễn phí 1 xe", ["Giữ vệ sinh"]);
        var (rules, revision) = RoomHouseRules.CreateInitial(
            room.Id,
            landlordId,
            policy,
            landlordId,
            isAdmin: false,
            changeNote: "Initial rules",
            utcNow: DateTimeOffset.UtcNow);
        await _houseRulesRepository.SaveAsync(rules, revision);

        var hiddenDto = await _useCase.ExecuteAsync(room.Id, isUserAuthenticated: true);

        room.IsPublished = true;
        var publicDto = await _useCase.ExecuteAsync(room.Id, isUserAuthenticated: true);

        Assert.Multiple(() =>
        {
            Assert.That(hiddenDto.IsAvailable, Is.False);
            Assert.That(hiddenDto.LandlordId, Is.Null);
            Assert.That(hiddenDto.StructuredHouseRules, Is.Not.Null);
            Assert.That(hiddenDto.StructuredHouseRules!.LandlordId, Is.Null);
            Assert.That(hiddenDto.StructuredHouseRules.UpdatedByUserId, Is.Null);

            Assert.That(publicDto.IsAvailable, Is.True);
            Assert.That(publicDto.LandlordId, Is.EqualTo(landlordId));
            Assert.That(publicDto.StructuredHouseRules!.LandlordId, Is.EqualTo(landlordId));
            Assert.That(publicDto.StructuredHouseRules.UpdatedByUserId, Is.EqualTo(landlordId));
        });
    }

    [TestCase(RoomStatus.Available, true, true)]
    [TestCase(RoomStatus.Available, false, false)]
    [TestCase(RoomStatus.Pending, true, false)]
    [TestCase(RoomStatus.Rented, true, false)]
    public async Task Details_CoordinatesFollowPublicVisibility(RoomStatus status, bool isVerified, bool expectCoordinates)
    {
        _roomRepository.Add(new Room
        {
            Id = "room-with-location", Status = status, IsVerified = isVerified, Latitude = 21.5944, Longitude = 105.8482
        });

        var details = await _useCase.ExecuteAsync("room-with-location", isUserAuthenticated: true);
        Assert.Multiple(() =>
        {
            Assert.That(details.Latitude, Is.EqualTo(expectCoordinates ? 21.5944 : (double?)null));
            Assert.That(details.Longitude, Is.EqualTo(expectCoordinates ? 105.8482 : (double?)null));
        });
    }

    [Test]
    public void ExecuteAsync_WhenRoomIsRemoved_ShouldThrowNotFoundException()
    {
        var removedRoom = new Room
        {
            Id = "room-removed-01",
            Title = "Phòng đã bị admin gỡ",
            Price = 1500000m,
            Area = 18,
            Address = "Đường Z115",
            Status = RoomStatus.Pending,
            IsVerified = false,
            ModerationStatus = ModerationStatus.Removed,
            RemovalReason = "Tin đăng vi phạm"
        };
        _roomRepository.Add(removedRoom);

        Assert.ThrowsAsync<NotFoundException>(async () =>
            await _useCase.ExecuteAsync("room-removed-01", isUserAuthenticated: true));
    }

    private sealed class FakeRoomRepository : IRoomRepository
    {
        private readonly List<Room> _rooms = [];

        public void Add(Room room) => _rooms.Add(room);

        public Task<Room?> GetByIdAsync(string id, CancellationToken cancellationToken = default)
        {
            var match = _rooms.FirstOrDefault(r => r.Id == id);
            return Task.FromResult(match);
        }

        public Task<IReadOnlyList<Room>> GetSimilarRoomsAsync(string roomId, decimal price, double area, CancellationToken cancellationToken = default)
        {
            var results = _rooms
                .Where(r => r.Id != roomId && r.Status == RoomStatus.Available)
                .ToList();
            return Task.FromResult<IReadOnlyList<Room>>(results);
        }

        public Task<(IReadOnlyList<Room> Items, int TotalCount)> SearchAsync(
            RoomToRentRadar.Application.DTOs.SearchRoomsQuery query,
            CancellationToken ct = default)
        {
            return Task.FromResult<(IReadOnlyList<Room> Items, int TotalCount)>((_rooms.AsReadOnly(), _rooms.Count));
        }
    }

    private sealed class FakeHouseRulesRepository : IHouseRulesRepository
    {
        private readonly Dictionary<string, RoomHouseRules> _rulesByRoomId = new(StringComparer.Ordinal);

        public Task<RoomHouseRules?> GetByRoomIdAsync(string roomId, CancellationToken cancellationToken = default)
        {
            _rulesByRoomId.TryGetValue(roomId, out var rules);
            return Task.FromResult(rules);
        }

        public Task<IReadOnlyList<HouseRulesRevision>> GetRevisionsByRoomIdAsync(string roomId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<HouseRulesRevision>>([]);

        public Task SaveAsync(RoomHouseRules houseRules, HouseRulesRevision newRevision, CancellationToken cancellationToken = default)
        {
            _rulesByRoomId[houseRules.RoomId] = houseRules;
            return Task.CompletedTask;
        }
    }
}
