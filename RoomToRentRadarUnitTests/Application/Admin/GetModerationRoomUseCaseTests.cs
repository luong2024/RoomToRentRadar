using RoomToRentRadar.Application.UseCases.Admin;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadarUnitTests.Application;

namespace RoomToRentRadarUnitTests.Application.Admin;

/// <summary>
/// UC-41 / SCR-ADM-02: the moderation detail returns the full listing plus the landlord block, maps
/// photos through the storage port and treats a missing room or orphan landlord as a 404.
/// </summary>
[TestFixture]
public class GetModerationRoomUseCaseTests
{
    private IRoomRepository _rooms = null!;
    private IRoomPhotoRepository _photos = null!;
    private IUserRepository _users = null!;
    private FakePhotoStorage _storage = null!;
    private GetModerationRoomUseCase _useCase = null!;
    private Room _room = null!;
    private User _landlord = null!;

    [SetUp]
    public void SetUp()
    {
        _rooms = Substitute.For<IRoomRepository>();
        _photos = Substitute.For<IRoomPhotoRepository>();
        _users = Substitute.For<IUserRepository>();
        _storage = new FakePhotoStorage();
        _useCase = new GetModerationRoomUseCase(_rooms, _photos, _users, _storage);

        _room = AdminModerationTestData.NewRoom();
        _landlord = AdminModerationTestData.Landlord();

        _rooms.GetByIdAsync("room-1", Arg.Any<CancellationToken>()).Returns(_room);
        _users.GetByIdAsync("landlord-1", Arg.Any<CancellationToken>()).Returns(_landlord);
        _photos.ListByRoomAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Array.Empty<RoomPhoto>());
    }

    [Test]
    public async Task ExecuteAsync_HappyPath_MapsListingAndLandlord()
    {
        _photos.ListByRoomAsync("room-1", Arg.Any<CancellationToken>())
            .Returns(new[]
            {
                RoomPhoto.Reconstitute(
                    id: "photo-1",
                    roomId: "room-1",
                    uploadedByUserId: "landlord-1",
                    kind: PhotoKind.Standard,
                    contentType: RoomPhoto.JpegContentType,
                    sizeBytes: 204_800,
                    width: 1280,
                    height: 720,
                    originalPath: "rooms/room-1/original.jpg",
                    mediumPath: "rooms/room-1/medium.jpg",
                    thumbPath: "rooms/room-1/thumb.jpg",
                    sortOrder: 0,
                    createdAtUtc: AdminModerationTestData.Now.AddDays(-1))
            });

        var result = await _useCase.ExecuteAsync("room-1");

        Assert.Multiple(() =>
        {
            Assert.That(result.Id, Is.EqualTo("room-1"));
            Assert.That(result.Status, Is.EqualTo(ListingStatus.PendingReview));
            Assert.That(result.Version, Is.EqualTo(2));
            Assert.That(result.Photos, Has.Count.EqualTo(1));
            Assert.That(result.Photos[0].ThumbUrl, Is.EqualTo("https://media.test/rooms/room-1/thumb.jpg"));
            Assert.That(result.Landlord.Id, Is.EqualTo("landlord-1"));
            Assert.That(result.Landlord.FullName, Is.EqualTo("Nguyen Van Chu"));
            Assert.That(result.Landlord.Email, Is.EqualTo("landlord-1@example.com"));
            Assert.That(result.Landlord.PhoneNumber, Is.EqualTo("0912345678"));
            Assert.That(result.Landlord.IsVerified, Is.True);
        });
    }

    [Test]
    public async Task ExecuteAsync_BlankRoomId_ThrowsValidation()
    {
        await Assert.ThatAsync(() => _useCase.ExecuteAsync(" "), Throws.TypeOf<DomainValidationException>());

        await _rooms.DidNotReceiveWithAnyArgs().GetByIdAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_MissingRoom_ThrowsRoomNotFound()
    {
        _rooms.GetByIdAsync("missing", Arg.Any<CancellationToken>()).Returns((Room?)null);

        await Assert.ThatAsync(
            () => _useCase.ExecuteAsync("missing"),
            Throws.TypeOf<EntityNotFoundException>().With.Property("ErrorCode").EqualTo("ROOM_NOT_FOUND"));
    }

    [Test]
    public async Task ExecuteAsync_OrphanLandlord_ThrowsNotFound()
    {
        _users.GetByIdAsync("landlord-1", Arg.Any<CancellationToken>()).Returns((User?)null);

        await Assert.ThatAsync(
            () => _useCase.ExecuteAsync("room-1"),
            Throws.TypeOf<EntityNotFoundException>().With.Property("ErrorCode").EqualTo("NOT_FOUND"));
    }
}
