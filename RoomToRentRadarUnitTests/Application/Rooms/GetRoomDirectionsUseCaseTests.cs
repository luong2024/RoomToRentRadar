using NSubstitute;
using RoomToRentRadar.Application.UseCases.Rooms;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.Services;
using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Rooms;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadarUnitTests.Application.Rooms;

/// <summary>
/// US05 / T05.4 / UC-18 / BR-DIR-01..03 / BR-LOC-02: directions calculation,
/// mode/coordinate validation, room visibility, 50 km distance guard, and fallback.
/// </summary>
[TestFixture]
public class GetRoomDirectionsUseCaseTests
{
    private static readonly DateTime FixedNow = new(2026, 11, 25, 8, 0, 0, DateTimeKind.Utc);

    private IRoomRepository _roomRepository = null!;
    private ICurrentUserContextPort _currentUserContext = null!;
    private IDirectionsPort _directionsPort = null!;
    private GetRoomDirectionsUseCase _sut = null!;

    [SetUp]
    public void SetUp()
    {
        _roomRepository = Substitute.For<IRoomRepository>();
        _currentUserContext = Substitute.For<ICurrentUserContextPort>();
        _directionsPort = Substitute.For<IDirectionsPort>();

        _currentUserContext.IsAuthenticated.Returns(true);
        _currentUserContext.UserId.Returns("student-1");
        _currentUserContext.Role.Returns("Student");

        _sut = new GetRoomDirectionsUseCase(_roomRepository, _currentUserContext, _directionsPort);
    }

    [TestCase(TravelMode.Motorbike)]
    [TestCase(TravelMode.Walking)]
    public async Task ExecuteAsync_ValidRequest_CallsDirectionsPortAndMapsResult(TravelMode mode)
    {
        var room = SampleRoom();
        _roomRepository.GetByIdAsync("room-1", Arg.Any<CancellationToken>()).Returns(room);
        var origin = new GeoPointDto(21.5851, 105.8066);
        var expectedStraight = (int)Math.Round(
            HaversineDistanceCalculator.CalculateDistanceKm(origin.Latitude, origin.Longitude, room.Latitude, room.Longitude) * 1000.0,
            MidpointRounding.AwayFromZero);

        _directionsPort.GetDirectionsAsync(
                origin.Latitude, origin.Longitude, room.Latitude, room.Longitude, mode, Arg.Any<CancellationToken>())
            .Returns(new DirectionsPortResult(
                DistanceMeters: 1841,
                DurationSeconds: 235,
                Path: [new GeoPoint(21.5851, 105.8066), new GeoPoint(21.5898, 105.8145)],
                Steps:
                [
                    new DirectionsPortStep(ManeuverType.Depart, null, 118, 21, 0, 1, null),
                    new DirectionsPortStep(ManeuverType.EnterRoundabout, "Đường Z115", 112, 5, 0, 1, 3),
                    new DirectionsPortStep(ManeuverType.Arrive, null, 0, 0, 1, 1, null)
                ]));

        var result = await _sut.ExecuteAsync("room-1", new DirectionsRequest(origin, mode));

        Assert.Multiple(() =>
        {
            Assert.That(result.Mode, Is.EqualTo(mode));
            Assert.That(result.IsFallback, Is.False);
            Assert.That(result.StraightLineMeters, Is.EqualTo(expectedStraight));
            Assert.That(result.DistanceMeters, Is.EqualTo(1841));
            Assert.That(result.DurationSeconds, Is.EqualTo(235));
            Assert.That(result.Path, Has.Count.EqualTo(2));
            Assert.That(result.Steps, Has.Count.EqualTo(3));
            Assert.That(result.Steps[1].Maneuver, Is.EqualTo(ManeuverType.EnterRoundabout));
            Assert.That(result.Steps[1].StreetName, Is.EqualTo("Đường Z115"));
            Assert.That(result.Steps[1].RoundaboutExit, Is.EqualTo(3));
        });
    }

    [Test]
    public async Task ExecuteAsync_BusMode_ThrowsValidationWithoutCoordinates()
    {
        var request = new DirectionsRequest(new GeoPointDto(21.5851, 105.8066), TravelMode.Bus);

        var ex = await AssertThrowsAsync<DomainValidationException>(
            () => _sut.ExecuteAsync("room-1", request));

        Assert.Multiple(() =>
        {
            Assert.That(ex.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
            Assert.That(ex.Message, Does.Not.Contain("21.5851"));
            Assert.That(ex.Message, Does.Not.Contain("105.8066"));
        });
    }

    [TestCase(91.0, 105.8)]
    [TestCase(-91.0, 105.8)]
    [TestCase(21.5, 181.0)]
    [TestCase(21.5, -181.0)]
    [TestCase(double.NaN, 105.8)]
    [TestCase(21.5, double.PositiveInfinity)]
    public async Task ExecuteAsync_InvalidCoordinates_ThrowsValidationWithoutEchoingCoordinates(double lat, double lng)
    {
        var request = new DirectionsRequest(new GeoPointDto(lat, lng), TravelMode.Motorbike);

        var ex = await AssertThrowsAsync<DomainValidationException>(
            () => _sut.ExecuteAsync("room-1", request));

        Assert.Multiple(() =>
        {
            Assert.That(ex.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
            Assert.That(ex.Message, Does.Not.Contain("91"));
            Assert.That(ex.Message, Does.Not.Contain("181"));
            Assert.That(ex.Message, Does.Not.Contain("105.8"));
            Assert.That(ex.Message, Does.Not.Contain("21.5"));
        });
    }

    [Test]
    public async Task ExecuteAsync_MissingRoom_ThrowsRoomNotFound()
    {
        _roomRepository.GetByIdAsync("missing", Arg.Any<CancellationToken>()).Returns((Room?)null);

        var ex = await AssertThrowsAsync<EntityNotFoundException>(
            () => _sut.ExecuteAsync("missing", new DirectionsRequest(new GeoPointDto(21.5851, 105.8066), TravelMode.Motorbike)));

        Assert.That(ex.ErrorCode, Is.EqualTo(ProblemCodes.RoomNotFound));
    }

    [TestCase(ListingStatus.PendingReview)]
    [TestCase(ListingStatus.Rejected)]
    [TestCase(ListingStatus.Suspended)]
    public async Task ExecuteAsync_NonPublicRoomForNonOwner_ThrowsRoomNotFound(ListingStatus status)
    {
        var room = SampleRoom(status: status);
        _roomRepository.GetByIdAsync("room-1", Arg.Any<CancellationToken>()).Returns(room);

        var ex = await AssertThrowsAsync<EntityNotFoundException>(
            () => _sut.ExecuteAsync("room-1", new DirectionsRequest(new GeoPointDto(21.5851, 105.8066), TravelMode.Motorbike)));

        Assert.That(ex.ErrorCode, Is.EqualTo(ProblemCodes.RoomNotFound));
    }

    [Test]
    public async Task ExecuteAsync_DistanceOver50Km_SkipsRoutingPortAndReturnsFallback()
    {
        // BR-DIR-03: Hanoi (~21.0285, 105.8542) to Thai Nguyen (~21.59, 105.81) is > 60 km.
        var room = SampleRoom();
        _roomRepository.GetByIdAsync("room-1", Arg.Any<CancellationToken>()).Returns(room);
        var farOrigin = new GeoPointDto(21.0285, 105.8542);

        var result = await _sut.ExecuteAsync("room-1", new DirectionsRequest(farOrigin, TravelMode.Motorbike));

        await _directionsPort.DidNotReceiveWithAnyArgs().GetDirectionsAsync(default, default, default, default, default, default);
        Assert.Multiple(() =>
        {
            Assert.That(result.IsFallback, Is.True);
            Assert.That(result.StraightLineMeters, Is.GreaterThan(50_000));
            Assert.That(result.DistanceMeters, Is.EqualTo(0));
            Assert.That(result.DurationSeconds, Is.EqualTo(0));
            Assert.That(result.Path, Is.Empty);
            Assert.That(result.Steps, Is.Empty);
        });
    }

    [Test]
    public async Task ExecuteAsync_RoutingPortReturnsNull_ReturnsStraightLineFallback()
    {
        var room = SampleRoom();
        _roomRepository.GetByIdAsync("room-1", Arg.Any<CancellationToken>()).Returns(room);
        _directionsPort.GetDirectionsAsync(
                Arg.Any<double>(), Arg.Any<double>(), Arg.Any<double>(), Arg.Any<double>(),
                TravelMode.Walking, Arg.Any<CancellationToken>())
            .Returns((DirectionsPortResult?)null);

        var result = await _sut.ExecuteAsync("room-1", new DirectionsRequest(new GeoPointDto(21.5851, 105.8066), TravelMode.Walking));

        Assert.Multiple(() =>
        {
            Assert.That(result.Mode, Is.EqualTo(TravelMode.Walking));
            Assert.That(result.IsFallback, Is.True);
            Assert.That(result.StraightLineMeters, Is.GreaterThan(0));
            Assert.That(result.DistanceMeters, Is.EqualTo(0));
            Assert.That(result.DurationSeconds, Is.EqualTo(0));
            Assert.That(result.Path, Is.Empty);
            Assert.That(result.Steps, Is.Empty);
        });
    }

    private static Room SampleRoom(ListingStatus status = ListingStatus.Available, string landlordId = "landlord-1") =>
        Room.Reconstitute(
            id: "room-1",
            landlordId: landlordId,
            title: "Phòng trọ gần ICTU",
            roomType: RoomType.BoardingRoom,
            monthlyRentVnd: 2_000_000L,
            depositVnd: 2_000_000L,
            areaM2: 20.0,
            addressLine: "Ngõ 5 Z115",
            ward: "Quyết Thắng",
            district: "TP. Thái Nguyên",
            latitude: 21.5898,
            longitude: 105.8145,
            status: status,
            createdAtUtc: FixedNow,
            lastUpdatedAtUtc: FixedNow,
            version: 1);

    // Awaited form of Assert.ThrowsAsync (NUnit 4 returns the exception instead of a task); exact type only.
    private static async Task<TException> AssertThrowsAsync<TException>(Func<Task> action)
        where TException : Exception
    {
        try
        {
            await action();
        }
        catch (TException ex) when (ex.GetType() == typeof(TException))
        {
            return ex;
        }

        Assert.Fail($"Expected {typeof(TException).Name} to be thrown.");
        return null!;
    }
}
