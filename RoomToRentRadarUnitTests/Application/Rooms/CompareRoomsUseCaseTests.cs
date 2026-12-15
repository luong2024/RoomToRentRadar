using RoomToRentRadar.Application.UseCases.Rooms;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.Services;
using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadarUnitTests.Compare.Fixtures;

namespace RoomToRentRadarUnitTests.Application.Rooms;

/// <summary>
/// US10 / T10.1 — <see cref="CompareRoomsUseCase"/> rules:
/// BR-CPR-02, BR-LST-03, BR-LST-04a, BR-LST-08, BR-SRCH-03, BR-CMP-01..03, UC-13 A2.
/// </summary>
[TestFixture]
public class CompareRoomsUseCaseTests
{
    private static readonly Campus Ictu = new(
        "ICTU", "Trường Đại học Công nghệ Thông tin và Truyền thông", "ICTU", 21.5851, 105.8066, isDefault: true, sortOrder: 1);
    private static readonly Campus Tnus = new(
        "TNUS", "Trường Đại học Khoa học", "TNUS", 21.5887, 105.8098, isDefault: false, sortOrder: 2);

    private IRoomRepository _roomRepository = null!;
    private IRoomPhotoRepository _photoRepository = null!;
    private IPhotoStoragePort _photoStorage = null!;
    private ICampusRepository _campusRepository = null!;
    private IUserRepository _userRepository = null!;
    private ICurrentUserContextPort _currentUserContext = null!;
    private CompareRoomsUseCase _sut = null!;

    [SetUp]
    public void SetUp()
    {
        _roomRepository = Substitute.For<IRoomRepository>();
        _photoRepository = Substitute.For<IRoomPhotoRepository>();
        _photoStorage = Substitute.For<IPhotoStoragePort>();
        _campusRepository = Substitute.For<ICampusRepository>();
        _userRepository = Substitute.For<IUserRepository>();
        _currentUserContext = Substitute.For<ICurrentUserContextPort>();

        _campusRepository.GetDefaultCampusAsync(Arg.Any<CancellationToken>()).Returns(Ictu);
        _campusRepository.GetByIdAsync("ICTU", Arg.Any<CancellationToken>()).Returns(Ictu);
        _campusRepository.GetByIdAsync("TNUS", Arg.Any<CancellationToken>()).Returns(Tnus);
        _campusRepository.GetByIdAsync(Arg.Is<string>(id => id != "ICTU" && id != "TNUS"), Arg.Any<CancellationToken>())
            .Returns((Campus?)null);

        _photoRepository.ListByRoomAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Array.Empty<RoomPhoto>());
        _photoStorage.GetPublicUrl(Arg.Any<string>())
            .Returns(call => $"https://media.test/{call.Arg<string>()}");

        _sut = new CompareRoomsUseCase(
            _roomRepository,
            _photoRepository,
            _photoStorage,
            _campusRepository,
            _userRepository,
            _currentUserContext);
    }

    private static Room CreateRoom(
        string id,
        string title,
        long rentVnd,
        long depositVnd,
        double areaM2,
        double lat,
        double lng,
        ListingStatus status = ListingStatus.Available,
        string landlordId = "landlord-1",
        IReadOnlyList<Amenity>? amenities = null,
        IReadOnlyList<RoomSafetyFeatureEntry>? safetyFeatures = null,
        string? waterUnit = nameof(WaterPriceUnit.PerCubicMeter),
        long? electricityPriceVndPerKwh = 3_500L,
        long? waterPriceVnd = 15_000L,
        long? internetFeeVnd = 100_000L,
        long? parkingFeeVnd = 50_000L,
        string? otherFeesNote = null)
    {
        return Room.Reconstitute(
            id: id,
            landlordId: landlordId,
            title: title,
            roomType: RoomType.BoardingRoom,
            monthlyRentVnd: rentVnd,
            depositVnd: depositVnd,
            areaM2: areaM2,
            addressLine: "123 Z115",
            ward: "Tân Thịnh",
            district: "TP. Thái Nguyên",
            latitude: lat,
            longitude: lng,
            status: status,
            createdAtUtc: new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc),
            lastUpdatedAtUtc: new DateTime(2026, 11, 10, 12, 0, 0, DateTimeKind.Utc),
            version: 1,
            electricityPriceVndPerKwh: electricityPriceVndPerKwh,
            waterPriceVnd: waterPriceVnd,
            waterPriceUnit: waterUnit,
            internetFeeVnd: internetFeeVnd,
            parkingFeeVnd: parkingFeeVnd,
            otherFeesNote: otherFeesNote,
            isSafetyVerified: true,
            verifiedAtUtc: new DateTime(2026, 11, 2, 0, 0, 0, DateTimeKind.Utc),
            publishedAtUtc: new DateTime(2026, 11, 2, 0, 0, 0, DateTimeKind.Utc),
            amenities: amenities ?? [Amenity.Wifi, Amenity.AirConditioner],
            safetyFeatures: safetyFeatures ??
            [
                new RoomSafetyFeatureEntry(SafetyFeature.Cctv, IsConfirmed: true),
                new RoomSafetyFeatureEntry(SafetyFeature.SecureEntrance, IsConfirmed: true)
            ]);
    }

    private static RoomPhoto Photo(string id, string roomId, int sortOrder) => RoomPhoto.Reconstitute(
        id: id,
        roomId: roomId,
        uploadedByUserId: "landlord-1",
        kind: PhotoKind.Standard,
        contentType: RoomPhoto.JpegContentType,
        sizeBytes: 1200,
        width: 1280,
        height: 853,
        originalPath: $"rooms/{roomId}/{id}-orig.jpg",
        mediumPath: $"rooms/{roomId}/{id}-med.jpg",
        thumbPath: $"rooms/{roomId}/{id}-thumb.jpg",
        sortOrder: sortOrder,
        createdAtUtc: new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc),
        attachedAtUtc: new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc));

    [Test]
    public async Task ExecuteAsync_TwoRooms_PreservesOrderAndMapsAllCompareFields()
    {
        var r1 = CreateRoom("r1", "Phòng trọ sạch sẽ gần ICTU A", 2_000_000, 2_000_000, 22, 21.5875, 105.8080);
        var r2 = CreateRoom("r2", "Phòng trọ khép kín gần ICTU B", 1_600_000, 1_600_000, 18, 21.5860, 105.8070);
        _roomRepository.GetByIdAsync("r1", Arg.Any<CancellationToken>()).Returns(r1);
        _roomRepository.GetByIdAsync("r2", Arg.Any<CancellationToken>()).Returns(r2);
        _photoRepository.ListByRoomAsync("r2", Arg.Any<CancellationToken>())
            .Returns(new[] { Photo("p-second", "r2", 1), Photo("p-cover", "r2", 0) });

        var result = await _sut.ExecuteAsync(["r2", "r1"]);

        Assert.Multiple(() =>
        {
            Assert.That(result.CampusId, Is.EqualTo("ICTU"));
            Assert.That(result.Rooms.Select(r => r.Id), Is.EqualTo(new[] { "r2", "r1" }));
            Assert.That(result.Rooms[0].CoverThumbUrl, Is.EqualTo("https://media.test/rooms/r2/p-cover-thumb.jpg"));
            Assert.That(result.Rooms[1].CoverThumbUrl, Is.Null);
            Assert.That(result.Rooms[0].MonthlyRentVnd, Is.EqualTo(1_600_000));
            Assert.That(result.Rooms[0].EstimatedMonthlyTotalVnd, Is.EqualTo(
                MonthlyCostCalculator.EstimateMonthlyTotalVnd(1_600_000, 3_500, 15_000, WaterPriceUnit.PerCubicMeter, 100_000, 50_000)));
            Assert.That(result.Rooms[0].DistanceKm, Is.EqualTo(
                HaversineDistanceCalculator.CalculateDistanceKm(21.5860, 105.8070, Ictu.Latitude, Ictu.Longitude)));
            Assert.That(result.Rooms[0].SafetyScore, Is.EqualTo(2));
            Assert.That(result.Rooms[0].IsSafetyVerified, Is.True);
            Assert.That(result.Rooms[0].Amenities, Is.EqualTo(new[] { Amenity.Wifi, Amenity.AirConditioner }));
        });

        // BR-CPR-04: r2 = rent 1,600,000 / deposit 1,600,000 / area 18 m², full utility pricing.
        var r2Metrics = result.Rooms[0].ValueMetrics;
        Assert.That(r2Metrics, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(r2Metrics!.RentPerM2Vnd, Is.EqualTo(88_889));
            Assert.That(r2Metrics.EstimatedMonthlyCostPerM2Vnd, Is.EqualTo(120_000));
            Assert.That(r2Metrics.EstimatedMoveInCostVnd, Is.EqualTo(3_200_000));
            Assert.That(r2Metrics.MonthlyCostBreakdown.MonthlyRentVnd, Is.EqualTo(1_600_000));
            Assert.That(r2Metrics.MonthlyCostBreakdown.ElectricityPriceVndPerKwh, Is.EqualTo(3_500));
            Assert.That(r2Metrics.MonthlyCostBreakdown.AssumedElectricityKwh, Is.EqualTo(100));
            Assert.That(r2Metrics.MonthlyCostBreakdown.EstimatedElectricityVnd, Is.EqualTo(350_000));
            Assert.That(r2Metrics.MonthlyCostBreakdown.WaterPriceVnd, Is.EqualTo(15_000));
            Assert.That(r2Metrics.MonthlyCostBreakdown.WaterPriceUnit, Is.EqualTo(WaterPriceUnit.PerCubicMeter));
            Assert.That(r2Metrics.MonthlyCostBreakdown.AssumedWaterCubicMeters, Is.EqualTo(4));
            Assert.That(r2Metrics.MonthlyCostBreakdown.EstimatedWaterVnd, Is.EqualTo(60_000));
            Assert.That(r2Metrics.MonthlyCostBreakdown.InternetFeeVnd, Is.EqualTo(100_000));
            Assert.That(r2Metrics.MonthlyCostBreakdown.ParkingFeeVnd, Is.EqualTo(50_000));
            Assert.That(r2Metrics.MonthlyCostBreakdown.OtherFeesNote, Is.Null);
            Assert.That(r2Metrics.MonthlyCostBreakdown.HasOtherFeesNote, Is.False);
            Assert.That(r2Metrics.MonthlyCostBreakdown.IsUtilityPricingComplete, Is.True);
            Assert.That(r2Metrics.MonthlyCostBreakdown.EstimatedMonthlyTotalVnd, Is.EqualTo(2_160_000));
            Assert.That(result.Rooms[0].EstimatedMonthlyTotalVnd, Is.EqualTo(r2Metrics.MonthlyCostBreakdown.EstimatedMonthlyTotalVnd));
        });
    }

    [Test]
    public async Task ExecuteAsync_UndeclaredUtilitiesAndIncludedWater_MapsNullVsZeroBreakdown()
    {
        // BR-CPR-04: null = undeclared fee, 0 = Included/free; whitespace-only notes and notes are trimmed.
        var undeclared = CreateRoom(
            "r-undeclared", "Phòng trọ chưa công bố phí dịch vụ", 1_000_000, 0, 20, 21.5851, 105.8066,
            electricityPriceVndPerKwh: null,
            waterPriceVnd: null,
            internetFeeVnd: null,
            parkingFeeVnd: null,
            otherFeesNote: "   ");
        var includedWater = CreateRoom(
            "r-included", "Phòng trọ bao nước gần ICTU", 2_000_000, 0, 25, 21.5860, 105.8070,
            waterUnit: nameof(WaterPriceUnit.Included),
            electricityPriceVndPerKwh: null,
            waterPriceVnd: 100_000,
            internetFeeVnd: null,
            parkingFeeVnd: null,
            otherFeesNote: "  Phí rác 20k  ");
        _roomRepository.GetByIdAsync("r-undeclared", Arg.Any<CancellationToken>()).Returns(undeclared);
        _roomRepository.GetByIdAsync("r-included", Arg.Any<CancellationToken>()).Returns(includedWater);

        var result = await _sut.ExecuteAsync(["r-undeclared", "r-included"]);

        var undeclaredMetrics = result.Rooms[0].ValueMetrics;
        var includedMetrics = result.Rooms[1].ValueMetrics;
        Assert.That(undeclaredMetrics, Is.Not.Null);
        Assert.That(includedMetrics, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(undeclaredMetrics!.RentPerM2Vnd, Is.EqualTo(50_000));
            Assert.That(undeclaredMetrics.EstimatedMonthlyCostPerM2Vnd, Is.EqualTo(50_000));
            Assert.That(undeclaredMetrics.EstimatedMoveInCostVnd, Is.EqualTo(1_000_000));
            Assert.That(undeclaredMetrics.MonthlyCostBreakdown.EstimatedElectricityVnd, Is.Null);
            Assert.That(undeclaredMetrics.MonthlyCostBreakdown.EstimatedWaterVnd, Is.Null);
            Assert.That(undeclaredMetrics.MonthlyCostBreakdown.InternetFeeVnd, Is.Null);
            Assert.That(undeclaredMetrics.MonthlyCostBreakdown.ParkingFeeVnd, Is.Null);
            Assert.That(undeclaredMetrics.MonthlyCostBreakdown.OtherFeesNote, Is.Null);
            Assert.That(undeclaredMetrics.MonthlyCostBreakdown.HasOtherFeesNote, Is.False);
            Assert.That(undeclaredMetrics.MonthlyCostBreakdown.IsUtilityPricingComplete, Is.False);
            Assert.That(undeclaredMetrics.MonthlyCostBreakdown.EstimatedMonthlyTotalVnd, Is.EqualTo(1_000_000));
            Assert.That(result.Rooms[0].EstimatedMonthlyTotalVnd, Is.EqualTo(1_000_000));

            Assert.That(includedMetrics!.RentPerM2Vnd, Is.EqualTo(80_000));
            Assert.That(includedMetrics.EstimatedMonthlyCostPerM2Vnd, Is.EqualTo(80_000));
            Assert.That(includedMetrics.EstimatedMoveInCostVnd, Is.EqualTo(2_000_000));
            Assert.That(includedMetrics.MonthlyCostBreakdown.WaterPriceVnd, Is.EqualTo(100_000));
            Assert.That(includedMetrics.MonthlyCostBreakdown.WaterPriceUnit, Is.EqualTo(WaterPriceUnit.Included));
            Assert.That(includedMetrics.MonthlyCostBreakdown.EstimatedWaterVnd, Is.EqualTo(0));
            Assert.That(includedMetrics.MonthlyCostBreakdown.EstimatedElectricityVnd, Is.Null);
            Assert.That(includedMetrics.MonthlyCostBreakdown.OtherFeesNote, Is.EqualTo("Phí rác 20k"));
            Assert.That(includedMetrics.MonthlyCostBreakdown.HasOtherFeesNote, Is.True);
            Assert.That(includedMetrics.MonthlyCostBreakdown.IsUtilityPricingComplete, Is.False);
            Assert.That(includedMetrics.MonthlyCostBreakdown.EstimatedMonthlyTotalVnd, Is.EqualTo(2_000_000));
            Assert.That(result.Rooms[1].EstimatedMonthlyTotalVnd, Is.EqualTo(2_000_000));
        });
    }

    [Test]
    public async Task ExecuteAsync_ThreeRoomsMixedUtilityCompleteness_PreservesOrderAndMatchesOracle()
    {
        // BR-CPR-04: complete utilities, incomplete utilities, and Included water with a null price in one request.
        var fullGolden = CreateRoom(
            "r-value-full-golden", "Phòng đầy đủ phí dịch vụ gần ICTU", 2_500_000, 1_000_000, 25, 21.5875, 105.8080,
            electricityPriceVndPerKwh: 3_000,
            waterPriceVnd: 20_000,
            waterUnit: nameof(WaterPriceUnit.PerCubicMeter),
            internetFeeVnd: 100_000,
            parkingFeeVnd: 50_000);
        var incompleteNote = CreateRoom(
            "r-value-incomplete-note", "Phòng chưa công bố điện mạng", 2_000_000, 0, 20, 21.5860, 105.8070,
            electricityPriceVndPerKwh: null,
            waterPriceVnd: 30_000,
            waterUnit: nameof(WaterPriceUnit.PerPerson),
            internetFeeVnd: null,
            parkingFeeVnd: 0,
            otherFeesNote: "Phí rác theo hợp đồng");
        var perPersonRound = CreateRoom(
            "r-value-perperson-round", "Phòng bao nước gần cổng ICTU", 1_000_005, 500_000, 10, 21.5851, 105.8066,
            electricityPriceVndPerKwh: 0,
            waterPriceVnd: null,
            waterUnit: nameof(WaterPriceUnit.Included),
            internetFeeVnd: 0,
            parkingFeeVnd: 0);

        _roomRepository.GetByIdAsync(fullGolden.Id, Arg.Any<CancellationToken>()).Returns(fullGolden);
        _roomRepository.GetByIdAsync(incompleteNote.Id, Arg.Any<CancellationToken>()).Returns(incompleteNote);
        _roomRepository.GetByIdAsync(perPersonRound.Id, Arg.Any<CancellationToken>()).Returns(perPersonRound);

        var requestedOrder = new[] { perPersonRound.Id, fullGolden.Id, incompleteNote.Id };
        var result = await _sut.ExecuteAsync(requestedOrder);

        Assert.That(result.Rooms.Select(r => r.Id), Is.EqualTo(requestedOrder));

        var sourceById = new Dictionary<string, Room>
        {
            [fullGolden.Id] = fullGolden,
            [incompleteNote.Id] = incompleteNote,
            [perPersonRound.Id] = perPersonRound
        };

        foreach (var actual in result.Rooms)
        {
            var source = sourceById[actual.Id];
            var expected = CompareOracle.CalculateValueMetrics(
                source.MonthlyRentVnd,
                source.DepositVnd,
                source.AreaM2,
                source.ElectricityPriceVndPerKwh,
                source.WaterPriceVnd,
                Enum.Parse<WaterPriceUnit>(source.WaterPriceUnit!, ignoreCase: true),
                source.InternetFeeVnd,
                source.ParkingFeeVnd,
                source.OtherFeesNote);

            Assert.Multiple(() =>
            {
                Assert.That(actual.ValueMetrics, Is.EqualTo(expected), $"{actual.Id} value metrics");
                Assert.That(actual.EstimatedMonthlyTotalVnd,
                    Is.EqualTo(actual.ValueMetrics!.MonthlyCostBreakdown.EstimatedMonthlyTotalVnd));
            });
        }
    }

    [Test]
    public async Task ExecuteAsync_ThreeRoomsWithExplicitCampus_ResolvesCampusAndDistances()
    {
        var r1 = CreateRoom("r1", "Phòng trọ thoáng mát gần cổng 1", 1_500_000, 1_500_000, 20, 21.5851, 105.8066);
        var r2 = CreateRoom("r2", "Phòng trọ khép kín gần cổng 2", 2_000_000, 2_000_000, 25, 21.5887, 105.8098);
        var r3 = CreateRoom("r3", "Phòng trọ ban công gần cổng 3", 2_500_000, 2_500_000, 30, 21.5900, 105.8120);
        _roomRepository.GetByIdAsync("r1", Arg.Any<CancellationToken>()).Returns(r1);
        _roomRepository.GetByIdAsync("r2", Arg.Any<CancellationToken>()).Returns(r2);
        _roomRepository.GetByIdAsync("r3", Arg.Any<CancellationToken>()).Returns(r3);

        var result = await _sut.ExecuteAsync(["r1", "r2", "r3"], campusId: "TNUS");

        Assert.Multiple(() =>
        {
            Assert.That(result.CampusId, Is.EqualTo("TNUS"));
            Assert.That(result.Rooms, Has.Count.EqualTo(3));
            Assert.That(result.Rooms[1].DistanceKm, Is.EqualTo(0.0));
        });
    }

    [Test]
    public async Task ExecuteAsync_UnavailableRentedAndUnpublishedRooms_IncludedWithStatus()
    {
        var available = CreateRoom("r1", "Phòng còn trống gần cổng ICTU", 2_000_000, 2_000_000, 22, 21.5851, 105.8066, ListingStatus.Available);
        var rented = CreateRoom("r2", "Phòng đã cho thuê đường Z115", 1_800_000, 1_800_000, 20, 21.5860, 105.8070, ListingStatus.Rented);
        var unpublished = CreateRoom("r3", "Phòng tạm ẩn tin đường Z115", 2_200_000, 2_200_000, 24, 21.5870, 105.8080, ListingStatus.Unpublished);
        _roomRepository.GetByIdAsync("r1", Arg.Any<CancellationToken>()).Returns(available);
        _roomRepository.GetByIdAsync("r2", Arg.Any<CancellationToken>()).Returns(rented);
        _roomRepository.GetByIdAsync("r3", Arg.Any<CancellationToken>()).Returns(unpublished);

        var result = await _sut.ExecuteAsync(["r1", "r2", "r3"]);

        Assert.That(result.Rooms.Select(r => r.Status), Is.EqualTo(
            new[] { ListingStatus.Available, ListingStatus.Rented, ListingStatus.Unpublished }));
    }

    [TestCaseSource(nameof(InvalidIdLists))]
    public async Task ExecuteAsync_InvalidIdCountOrDuplicates_ThrowsValidationFailed(string[] ids)
    {
        var ex = Assert.ThrowsAsync<DomainValidationException>(async () => await _sut.ExecuteAsync(ids));

        Assert.That(ex!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
        await _roomRepository.DidNotReceiveWithAnyArgs().GetByIdAsync(default!, default);
    }

    private static IEnumerable<TestCaseData> InvalidIdLists()
    {
        yield return new TestCaseData(new object[] { Array.Empty<string>() }).SetName("Empty");
        yield return new TestCaseData(new object[] { new[] { "r1" } }).SetName("OnlyOneRoom");
        yield return new TestCaseData(new object[] { new[] { "r1", "r2", "r3", "r4" } }).SetName("FourRooms");
        yield return new TestCaseData(new object[] { new[] { "r1", " " } }).SetName("BlankId");
        yield return new TestCaseData(new object[] { new[] { "r1", "r1" } }).SetName("DuplicateId");
        yield return new TestCaseData(new object[] { new[] { "r1", " r1 " } }).SetName("DuplicateIdAfterTrim");
    }

    [Test]
    public async Task ExecuteAsync_UnknownCampus_ThrowsCampusNotFound()
    {
        var ex = Assert.ThrowsAsync<DomainValidationException>(
            async () => await _sut.ExecuteAsync(["r1", "r2"], campusId: "UNKNOWN"));

        Assert.That(ex!.ErrorCode, Is.EqualTo(ProblemCodes.CampusNotFound));
    }

    [Test]
    public async Task ExecuteAsync_MissingRoom_ThrowsRoomNotFound()
    {
        _roomRepository.GetByIdAsync("r1", Arg.Any<CancellationToken>())
            .Returns(CreateRoom("r1", "Phòng trọ đầy đủ tiện nghi ICTU", 2_000_000, 2_000_000, 20, 21.5851, 105.8066));
        _roomRepository.GetByIdAsync("missing", Arg.Any<CancellationToken>())
            .Returns((Room?)null);

        var ex = Assert.ThrowsAsync<EntityNotFoundException>(
            async () => await _sut.ExecuteAsync(["r1", "missing"]));

        Assert.That(ex!.ErrorCode, Is.EqualTo(ProblemCodes.RoomNotFound));
    }

    [TestCase(ListingStatus.PendingReview)]
    [TestCase(ListingStatus.Rejected)]
    [TestCase(ListingStatus.Suspended)]
    public async Task ExecuteAsync_HiddenRoomForAnonymousCaller_ThrowsRoomNotFound(ListingStatus hiddenStatus)
    {
        _roomRepository.GetByIdAsync("r1", Arg.Any<CancellationToken>())
            .Returns(CreateRoom("r1", "Phòng trọ đầy đủ tiện nghi ICTU", 2_000_000, 2_000_000, 20, 21.5851, 105.8066));
        _roomRepository.GetByIdAsync("r-hidden", Arg.Any<CancellationToken>())
            .Returns(CreateRoom("r-hidden", "Phòng đang chờ duyệt đường Z115", 1_500_000, 1_500_000, 18, 21.5851, 105.8066, status: hiddenStatus));

        var ex = Assert.ThrowsAsync<EntityNotFoundException>(
            async () => await _sut.ExecuteAsync(["r1", "r-hidden"]));

        Assert.That(ex!.ErrorCode, Is.EqualTo(ProblemCodes.RoomNotFound));
        await _photoRepository.DidNotReceive().ListByRoomAsync("r-hidden", Arg.Any<CancellationToken>());
    }
}
