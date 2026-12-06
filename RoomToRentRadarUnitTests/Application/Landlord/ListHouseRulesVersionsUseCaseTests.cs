using RoomToRentRadar.Application.UseCases.Landlord;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadarUnitTests.Application.Landlord;

/// <summary>
/// UC-34 / US11 AC3 / BR-HR-02: <c>listHouseRulesVersions</c> returns all immutable house-rules
/// versions for an owned room ordered newest first.
/// </summary>
[TestFixture]
public class ListHouseRulesVersionsUseCaseTests
{
    private static readonly DateTime BaseTime = new(2026, 12, 5, 8, 0, 0, DateTimeKind.Utc);

    private IRoomRepository _rooms = null!;
    private ListHouseRulesVersionsUseCase _useCase = null!;
    private Room _room = null!;

    [SetUp]
    public void SetUp()
    {
        _rooms = Substitute.For<IRoomRepository>();
        _useCase = new ListHouseRulesVersionsUseCase(_rooms);
        _room = AppTestData.NewRoom("room-1", status: ListingStatus.Available, version: 1);
        _rooms.GetOwnedByIdAsync("room-1", "landlord-1", Arg.Any<CancellationToken>()).Returns(_room);
    }

    [Test]
    public async Task ExecuteAsync_MultipleVersions_ReturnsNewestFirst()
    {
        _room.AddHouseRuleVersion(
            GuestPolicy.Allowed,
            CookingPolicy.Allowed,
            parkingAvailable: true,
            petsAllowed: false,
            smokingAllowed: false,
            createdByUserId: "landlord-1",
            otherRules: "v1",
            utcNow: BaseTime);

        _room.AddHouseRuleVersion(
            GuestPolicy.DaytimeOnly,
            CookingPolicy.SharedKitchenOnly,
            parkingAvailable: true,
            petsAllowed: false,
            smokingAllowed: false,
            createdByUserId: "landlord-1",
            otherRules: "v2",
            utcNow: BaseTime.AddHours(1));

        _room.AddHouseRuleVersion(
            GuestPolicy.NotAllowed,
            CookingPolicy.NotAllowed,
            parkingAvailable: false,
            petsAllowed: false,
            smokingAllowed: false,
            createdByUserId: "landlord-1",
            otherRules: "v3",
            utcNow: BaseTime.AddHours(2));

        var result = await _useCase.ExecuteAsync("landlord-1", "room-1");

        Assert.Multiple(() =>
        {
            Assert.That(result, Has.Count.EqualTo(3));
            Assert.That(result.Select(r => r.VersionNumber), Is.EqualTo(new[] { 3, 2, 1 }));
            Assert.That(result[0].OtherRules, Is.EqualTo("v3"));
            Assert.That(result[2].OtherRules, Is.EqualTo("v1"));
        });
    }

    [Test]
    public async Task ExecuteAsync_NoHouseRules_ReturnsEmptyList()
    {
        var result = await _useCase.ExecuteAsync("landlord-1", "room-1");

        Assert.That(result, Is.Empty);
    }

    [Test]
    public async Task ExecuteAsync_MissingOrForeignRoom_ThrowsEntityNotFound_AntiIdor()
    {
        _rooms.GetOwnedByIdAsync("room-1", "other-landlord", Arg.Any<CancellationToken>())
            .Returns((Room?)null);

        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync("other-landlord", "room-1"),
            Throws.TypeOf<EntityNotFoundException>()
                .With.Property(nameof(EntityNotFoundException.ErrorCode)).EqualTo(ProblemCodes.RoomNotFound));
    }

    [TestCase("", "room-1")]
    [TestCase("   ", "room-1")]
    [TestCase("landlord-1", "")]
    [TestCase("landlord-1", "   ")]
    public async Task ExecuteAsync_BlankIdentifiers_ThrowsDomainValidationException(string landlordId, string roomId)
    {
        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(landlordId, roomId),
            Throws.TypeOf<DomainValidationException>());
    }
}
