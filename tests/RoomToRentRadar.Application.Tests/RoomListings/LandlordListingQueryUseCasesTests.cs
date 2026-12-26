namespace RoomToRentRadar.Application.Tests.RoomListings;

using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Application.UseCases.RoomListings;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.ValueObjects;

[TestFixture]
public sealed class LandlordListingQueryUseCasesTests
{
    private static readonly Guid OwnerId = Guid.Parse("5b0a2be8-7c1b-4c6e-9cb8-1d4402821c01");
    private static readonly Guid OtherOwnerId = Guid.Parse("7e515df1-d28a-4e20-87e1-c5a74f0e819a");

    [Test]
    public void GetLandlordListings_EmptyOwnerId_ThrowsRequestValidationException()
    {
        var useCase = new GetLandlordListingsUseCase(new StubLandlordRoomReader([]));

        Assert.ThrowsAsync<RequestValidationException>(() => useCase.ExecuteAsync(Guid.Empty));
    }

    [Test]
    public async Task GetLandlordListings_ReturnsOnlyCallerListingsAcrossStatesOrderedByRecentUpdate()
    {
        var now = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
        var pending = new Room
        {
            Id = "room-pending",
            LandlordId = OwnerId,
            Title = "Pending room",
            Address = "10 Campus Street",
            Price = 2_000_000m,
            Deposit = 1_000_000m,
            Area = 18,
            RoomType = "BoardingRoom",
            ImageUrls = ["a.jpg", "b.jpg", "c.jpg"],
            Status = RoomStatus.Pending,
            IsVerified = false,
            CreatedAt = now.AddHours(-3),
            LastUpdatedDate = now.AddHours(-2)
        };
        var verified = new Room
        {
            Id = "room-verified",
            LandlordId = OwnerId,
            Title = "Verified room",
            Address = "20 Campus Street",
            Price = 3_000_000m,
            Deposit = 3_000_000m,
            Area = 25,
            RoomType = "MiniApartment",
            ImageUrls = ["1.jpg", "2.jpg", "3.jpg", "4.jpg"],
            ThumbnailUrl = "1.jpg",
            Status = RoomStatus.Available,
            IsVerified = true,
            CreatedAt = now.AddHours(-5),
            LastUpdatedDate = now.AddMinutes(-10)
        };
        verified.SetLocation(new GeoLocation(21.585, 105.807));

        var foreign = new Room
        {
            Id = "room-other",
            LandlordId = OtherOwnerId,
            Title = "Foreign room",
            Address = "99 Other Street",
            Price = 2_500_000m,
            Area = 20,
            RoomType = "BoardingRoom",
            Status = RoomStatus.Available,
            IsVerified = true
        };

        var useCase = new GetLandlordListingsUseCase(new StubLandlordRoomReader([pending, verified, foreign]));

        var results = await useCase.ExecuteAsync(OwnerId);

        Assert.Multiple(() =>
        {
            Assert.That(results, Has.Count.EqualTo(2));
            Assert.That(results[0].ListingId, Is.EqualTo("room-verified"));
            Assert.That(results[0].ModerationState, Is.EqualTo("Verified"));
            Assert.That(results[0].IsPubliclyVisible, Is.True);
            Assert.That(results[0].PhotoCount, Is.EqualTo(4));
            Assert.That(results[0].Location, Is.EqualTo(new GeoLocation(21.585, 105.807)));

            Assert.That(results[1].ListingId, Is.EqualTo("room-pending"));
            Assert.That(results[1].ModerationState, Is.EqualTo("PendingReview"));
            Assert.That(results[1].IsPubliclyVisible, Is.False);
            Assert.That(results[1].ThumbnailUrl, Is.EqualTo("a.jpg"));
            Assert.That(results[1].PhotoCount, Is.EqualTo(3));
        });
    }

    [Test]
    public void GetLandlordListingDetail_EmptyOwnerOrMissingOrForeignListing_IsRejected()
    {
        var ownedRoom = new Room
        {
            Id = "room-1",
            LandlordId = OwnerId,
            Title = "Owned room",
            Address = "10 Street",
            Price = 2_000_000m,
            Area = 20,
            RoomType = "BoardingRoom",
            Status = RoomStatus.Pending
        };
        var useCase = new GetLandlordListingDetailUseCase(
            new StubRoomReader([ownedRoom]),
            new ExtendedListingUseCasesTests.StubAdministrativeCatalog());

        Assert.Multiple(() =>
        {
            Assert.ThrowsAsync<RequestValidationException>(() => useCase.ExecuteAsync(Guid.Empty, "room-1"));
            Assert.ThrowsAsync<NotFoundException>(() => useCase.ExecuteAsync(OwnerId, " "));
            Assert.ThrowsAsync<NotFoundException>(() => useCase.ExecuteAsync(OwnerId, "missing"));
            Assert.ThrowsAsync<NotFoundException>(() => useCase.ExecuteAsync(OtherOwnerId, "room-1"));
        });
    }

    [Test]
    public async Task GetLandlordListingDetail_OwnerReadsFullEditableFieldsIncludingPendingStatus()
    {
        var room = new Room
        {
            Id = "room-edit-1",
            LandlordId = OwnerId,
            Title = "Cozy Student Studio",
            Address = "15 Quyet Thang Street",
            Price = 2_800_000m,
            Deposit = 1_400_000m,
            Area = 24.5,
            RoomType = "MiniApartment",
            Description = "Air conditioner and private bathroom",
            ImageUrls = ["https://cdn.test/1.jpg", "https://cdn.test/2.jpg", "https://cdn.test/3.jpg"],
            Status = RoomStatus.Pending,
            IsVerified = false
        };
        room.SetLocation(new GeoLocation(21.586, 105.808));
        var useCase = new GetLandlordListingDetailUseCase(
            new StubRoomReader([room]),
            new ExtendedListingUseCasesTests.StubAdministrativeCatalog());

        var detail = await useCase.ExecuteAsync(OwnerId, " room-edit-1 ");

        Assert.Multiple(() =>
        {
            Assert.That(detail.ListingId, Is.EqualTo("room-edit-1"));
            Assert.That(detail.Title, Is.EqualTo("Cozy Student Studio"));
            Assert.That(detail.Address, Is.EqualTo("15 Quyet Thang Street"));
            Assert.That(detail.MonthlyRentVnd, Is.EqualTo(2_800_000m));
            Assert.That(detail.DepositVnd, Is.EqualTo(1_400_000m));
            Assert.That(detail.AreaM2, Is.EqualTo(24.5));
            Assert.That(detail.RoomType, Is.EqualTo("MiniApartment"));
            Assert.That(detail.Description, Is.EqualTo("Air conditioner and private bathroom"));
            Assert.That(detail.ModerationState, Is.EqualTo("PendingReview"));
            Assert.That(detail.IsPubliclyVisible, Is.False);
            Assert.That(detail.ImageUrls, Has.Count.EqualTo(3));
            Assert.That(detail.Location, Is.EqualTo(new GeoLocation(21.586, 105.808)));
        });
    }

    [Test]
    public async Task GetLandlordListings_WhenListingRemovedByAdmin_ReportsRemovedHiddenAndCanPublishFalse()
    {
        var room = new Room
        {
            Id = "room-removed-by-admin",
            LandlordId = OwnerId,
            Title = "Removed room",
            Address = "10 Campus Street",
            Price = 2_000_000m,
            Deposit = 1_000_000m,
            Area = 20,
            RoomType = "BoardingRoom",
            ImageUrls = ["1.jpg", "2.jpg", "3.jpg"],
            Status = RoomStatus.Available,
            IsPublished = true,
            IsVerified = false
        };
        room.RemoveByAdmin(Guid.NewGuid(), "Tin đăng vi phạm chính sách", DateTimeOffset.UtcNow);

        var useCase = new GetLandlordListingsUseCase(new StubLandlordRoomReader([room]));
        var results = await useCase.ExecuteAsync(OwnerId);

        Assert.Multiple(() =>
        {
            Assert.That(results, Has.Count.EqualTo(1));
            Assert.That(results[0].ListingId, Is.EqualTo("room-removed-by-admin"));
            Assert.That(results[0].ModerationState, Is.EqualTo("Removed"));
            Assert.That(results[0].IsPubliclyVisible, Is.False);
            Assert.That(results[0].IsVerified, Is.False);
            Assert.That(results[0].CanPublish, Is.False);
        });
    }

    private sealed class StubLandlordRoomReader(IReadOnlyList<Room> rooms) : ILandlordRoomReader
    {
        public Task<IReadOnlyList<Room>> GetByLandlordIdAsync(Guid landlordId, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (landlordId == Guid.Empty)
            {
                return Task.FromResult<IReadOnlyList<Room>>(Array.Empty<Room>());
            }

            return Task.FromResult<IReadOnlyList<Room>>(rooms.Where(r => r.LandlordId == landlordId).ToList());
        }
    }

    private sealed class StubRoomReader(IReadOnlyList<Room> rooms) : IRoomReader
    {
        public Task<Room?> GetByIdAsync(string id, CancellationToken cancellationToken = default) =>
            Task.FromResult(rooms.FirstOrDefault(r => string.Equals(r.Id, id, StringComparison.Ordinal)));

        public Task<IReadOnlyList<Room>> GetByIdsAsync(IReadOnlyCollection<string> ids, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Room>>(rooms.Where(r => ids.Contains(r.Id)).ToList());
    }
}
