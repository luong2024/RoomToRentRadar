using RoomToRentRadar.Application.UseCases.Landlord;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Landlord;
using RoomToRentRadar.Ports.Contracts.Requests.Listings;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadarUnitTests.Application.Landlord;

/// <summary>
/// UC-34 / US11 AC3 / BR-HR-01..02: <c>updateHouseRules</c> creates an immutable versioned snapshot
/// scoped to the room's owner (anti-IDOR) and enforces domain &amp; concurrency invariants.
/// </summary>
[TestFixture]
public class UpdateHouseRulesUseCaseTests
{
    private static readonly DateTime FixedNow = new(2026, 12, 5, 10, 0, 0, DateTimeKind.Utc);

    private IRoomRepository _rooms = null!;
    private InlineUnitOfWork _unitOfWork = null!;
    private IClock _clock = null!;
    private UpdateHouseRulesUseCase _useCase = null!;
    private Room _room = null!;

    [SetUp]
    public void SetUp()
    {
        _rooms = Substitute.For<IRoomRepository>();
        _unitOfWork = new InlineUnitOfWork();
        _clock = Substitute.For<IClock>();
        _clock.UtcNow.Returns(FixedNow);
        _useCase = new UpdateHouseRulesUseCase(_rooms, _unitOfWork, _clock);

        _room = AppTestData.NewRoom("room-1", status: ListingStatus.Available, version: 1);
        _rooms.GetOwnedByIdAsync("room-1", "landlord-1", Arg.Any<CancellationToken>()).Returns(_room);
        _rooms.UpdateAsync(Arg.Any<Room>(), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
    }

    private static UpdateHouseRulesRequest ValidRequest(
        string? quietHoursStart = "22:00",
        string? quietHoursEnd = "06:00",
        string? curfewTime = "23:30",
        GuestPolicy guestPolicy = GuestPolicy.DaytimeOnly,
        string? guestPolicyNote = "No overnight guests without notice",
        CookingPolicy cookingPolicy = CookingPolicy.SharedKitchenOnly,
        bool parkingAvailable = true,
        string? parkingRules = "Park inside ground-floor yard",
        bool petsAllowed = false,
        bool smokingAllowed = false,
        string? otherRules = "Keep common hallway clean") =>
        new(
            QuietHoursStart: quietHoursStart,
            QuietHoursEnd: quietHoursEnd,
            CurfewTime: curfewTime,
            GuestPolicy: guestPolicy,
            GuestPolicyNote: guestPolicyNote,
            CookingPolicy: cookingPolicy,
            ParkingAvailable: parkingAvailable,
            ParkingRules: parkingRules,
            PetsAllowed: petsAllowed,
            SmokingAllowed: smokingAllowed,
            OtherRules: otherRules);

    [Test]
    public async Task ExecuteAsync_FirstHouseRules_CreatesVersion1AndPersists()
    {
        var result = await _useCase.ExecuteAsync(
            new UpdateHouseRulesCommand("landlord-1", "room-1", ValidRequest()));

        Assert.Multiple(() =>
        {
            Assert.That(result.VersionNumber, Is.EqualTo(1));
            Assert.That(result.UpdatedAtUtc, Is.EqualTo(FixedNow));
            Assert.That(result.QuietHoursStart, Is.EqualTo("22:00"));
            Assert.That(result.QuietHoursEnd, Is.EqualTo("06:00"));
            Assert.That(result.CurfewTime, Is.EqualTo("23:30"));
            Assert.That(result.GuestPolicy, Is.EqualTo(GuestPolicy.DaytimeOnly));
            Assert.That(result.GuestPolicyNote, Is.EqualTo("No overnight guests without notice"));
            Assert.That(result.CookingPolicy, Is.EqualTo(CookingPolicy.SharedKitchenOnly));
            Assert.That(result.ParkingAvailable, Is.True);
            Assert.That(result.ParkingRules, Is.EqualTo("Park inside ground-floor yard"));
            Assert.That(result.PetsAllowed, Is.False);
            Assert.That(result.SmokingAllowed, Is.False);
            Assert.That(result.OtherRules, Is.EqualTo("Keep common hallway clean"));
            Assert.That(_room.HouseRuleHistory, Has.Count.EqualTo(1));
            Assert.That(_unitOfWork.Executions, Is.EqualTo(1));
        });

        await _rooms.Received(1).UpdateAsync(_room, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ExecuteAsync_ExistingVersion1_IncrementsToVersion2AndKeepsHistory()
    {
        _room.AddHouseRuleVersion(
            GuestPolicy.Allowed,
            CookingPolicy.Allowed,
            parkingAvailable: false,
            petsAllowed: true,
            smokingAllowed: false,
            createdByUserId: "landlord-1",
            utcNow: FixedNow.AddDays(-1));

        var result = await _useCase.ExecuteAsync(
            new UpdateHouseRulesCommand("landlord-1", "room-1", ValidRequest()));

        Assert.Multiple(() =>
        {
            Assert.That(result.VersionNumber, Is.EqualTo(2));
            Assert.That(_room.HouseRuleHistory, Has.Count.EqualTo(2));
            Assert.That(_room.CurrentHouseRules!.VersionNumber, Is.EqualTo(2));
        });
    }

    [Test]
    public async Task ExecuteAsync_MissingOrForeignRoom_ThrowsEntityNotFound_AntiIdor()
    {
        _rooms.GetOwnedByIdAsync("room-1", "other-landlord", Arg.Any<CancellationToken>())
            .Returns((Room?)null);

        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(
                new UpdateHouseRulesCommand("other-landlord", "room-1", ValidRequest())),
            Throws.TypeOf<EntityNotFoundException>()
                .With.Property(nameof(EntityNotFoundException.ErrorCode)).EqualTo(ProblemCodes.RoomNotFound));
        await _rooms.DidNotReceive().UpdateAsync(Arg.Any<Room>(), Arg.Any<CancellationToken>());
    }

    [TestCase("", "room-1")]
    [TestCase("   ", "room-1")]
    [TestCase("landlord-1", "")]
    [TestCase("landlord-1", "   ")]
    public async Task ExecuteAsync_BlankIdentifiers_ThrowsDomainValidationException(string landlordId, string roomId)
    {
        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(new UpdateHouseRulesCommand(landlordId, roomId, ValidRequest())),
            Throws.TypeOf<DomainValidationException>());
    }

    [Test]
    public async Task ExecuteAsync_NullRules_ThrowsDomainValidationException()
    {
        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(new UpdateHouseRulesCommand("landlord-1", "room-1", null!)),
            Throws.TypeOf<DomainValidationException>());
    }

    [TestCase("25:00")]
    [TestCase("12:60")]
    [TestCase("invalid")]
    public async Task ExecuteAsync_InvalidTimeFormat_ThrowsDomainValidationException(string badTime)
    {
        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(
                new UpdateHouseRulesCommand("landlord-1", "room-1", ValidRequest(quietHoursStart: badTime))),
            Throws.TypeOf<DomainValidationException>());

        await _rooms.DidNotReceive().UpdateAsync(Arg.Any<Room>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ExecuteAsync_OverlongTextFields_ThrowsDomainValidationException()
    {
        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(
                new UpdateHouseRulesCommand(
                    "landlord-1",
                    "room-1",
                    ValidRequest(guestPolicyNote: new string('a', 201)))),
            Throws.TypeOf<DomainValidationException>());

        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(
                new UpdateHouseRulesCommand(
                    "landlord-1",
                    "room-1",
                    ValidRequest(parkingRules: new string('b', 301)))),
            Throws.TypeOf<DomainValidationException>());

        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(
                new UpdateHouseRulesCommand(
                    "landlord-1",
                    "room-1",
                    ValidRequest(otherRules: new string('c', 1001)))),
            Throws.TypeOf<DomainValidationException>());
    }

    [Test]
    public async Task ExecuteAsync_UnrecognizedEnumValue_ThrowsDomainValidationException()
    {
        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(
                new UpdateHouseRulesCommand(
                    "landlord-1",
                    "room-1",
                    ValidRequest(guestPolicy: (GuestPolicy)999))),
            Throws.TypeOf<DomainValidationException>());
    }

    [Test]
    public async Task ExecuteAsync_RepositoryConcurrencyConflict_PropagatesConcurrencyConflictException()
    {
        _rooms.UpdateAsync(Arg.Any<Room>(), Arg.Any<CancellationToken>())
            .Returns<Task>(_ => throw new ConcurrencyConflictException("Version mismatch"));

        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(
                new UpdateHouseRulesCommand("landlord-1", "room-1", ValidRequest())),
            Throws.TypeOf<ConcurrencyConflictException>());
    }
}
