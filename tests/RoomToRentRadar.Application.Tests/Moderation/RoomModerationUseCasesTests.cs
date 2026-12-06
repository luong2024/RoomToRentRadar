using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Application.UseCases.Moderation;
using RoomToRentRadar.Application.Validators;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.ValueObjects;
using DetailRoomStatus = RoomToRentRadar.Domain.Entities.RoomStatus;

namespace RoomToRentRadar.Application.Tests.Moderation;

[TestFixture]
public class RoomModerationUseCasesTests
{
    private static readonly Guid ModeratorId = Guid.Parse("11111111-2222-4333-8444-555555555555");
    private static readonly Guid LandlordId = Guid.Parse("66666666-7777-4888-9999-aaaaaaaaaaaa");
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 6, 14, 30, 0, TimeSpan.Zero);

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class FakeModerationRepository : IRoomModerationRepository
    {
        public Dictionary<string, Room> Rooms { get; } = new(StringComparer.Ordinal);
        public IReadOnlyList<Room>? CustomPendingReturn { get; set; }
        public int CustomPendingTotalCount { get; set; }
        public (string? CampusId, int Page, int PageSize, bool Descending)? LastPendingCall { get; private set; }
        public int GetByIdCalls { get; private set; }
        public List<Room> SavedRooms { get; } = [];

        public Task<(IReadOnlyList<Room> Items, int TotalCount)> GetPendingAsync(
            string? campusId,
            int page,
            int pageSize,
            bool descending,
            CancellationToken cancellationToken = default)
        {
            LastPendingCall = (campusId, page, pageSize, descending);
            if (CustomPendingReturn is not null)
            {
                return Task.FromResult((CustomPendingReturn, CustomPendingTotalCount));
            }

            var matching = Rooms.Values
                .Where(r => r.IsPendingModeration && (campusId is null || r.CampusId == campusId))
                .ToList();
            return Task.FromResult<(IReadOnlyList<Room>, int)>((matching, matching.Count));
        }

        public Task<Room?> GetByIdForModerationAsync(string roomId, CancellationToken cancellationToken = default)
        {
            GetByIdCalls++;
            Rooms.TryGetValue(roomId, out var room);
            return Task.FromResult(room);
        }

        public Task SaveModerationAsync(Room room, CancellationToken cancellationToken = default)
        {
            SavedRooms.Add(room);
            Rooms[room.Id] = room;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeCacheInvalidator : IRoomListingCacheInvalidator
    {
        public List<string> InvalidatedCampuses { get; } = [];

        public Task InvalidateCampusAsync(string campusId, CancellationToken cancellationToken = default)
        {
            InvalidatedCampuses.Add(campusId);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeRoomListingRepository : IRoomListingRepository
    {
        public List<RoomListing> PublishedListings { get; } = [];

        public Task AddAsync(RoomListing roomListing, CancellationToken cancellationToken = default)
        {
            PublishedListings.Add(roomListing);
            return Task.CompletedTask;
        }

        public Task DeleteAsync(string roomId, string campusId, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task<PagedResult<RoomListing>> GetAvailableVerifiedRoomsByCampusAsync(
            string campusId,
            GeoLocation campusLocation,
            int page,
            int pageSize,
            string sortBy,
            bool descending,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new PagedResult<RoomListing>([], page, pageSize, 0));
    }

    private sealed class FakeVisibilityWriter(params string[] campuses) : IRoomListingVisibilityWriter
    {
        public List<string> HiddenRoomIds { get; } = [];

        public Task<IReadOnlyList<string>> HideAsync(string roomId, CancellationToken cancellationToken = default)
        {
            HiddenRoomIds.Add(roomId);
            return Task.FromResult<IReadOnlyList<string>>(campuses);
        }
    }

    private sealed class FakeUserReader(Dictionary<Guid, User> users) : IUserReader
    {
        public Task<User?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
        {
            users.TryGetValue(id, out var user);
            return Task.FromResult(user);
        }
    }

    private sealed class FakeUserProfileRepository(Dictionary<Guid, UserProfile> profiles) : IUserProfileRepository
    {
        public Task<UserProfile?> GetByUserIdAsync(Guid userId, CancellationToken cancellationToken = default)
        {
            profiles.TryGetValue(userId, out var profile);
            return Task.FromResult(profile);
        }

        public Task AddAsync(UserProfile profile, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task UpdateAsync(UserProfile profile, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<IReadOnlyList<UserProfile>> GetPendingLandlordsAsync(int skip = 0, int take = 20, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<UserProfile>>([]);
    }

    [TestCase(0, 20, "asc", "page")]
    [TestCase(100_001, 20, "asc", "page")]
    [TestCase(1, 0, "asc", "pageSize")]
    [TestCase(1, 101, "asc", "pageSize")]
    [TestCase(1, 20, "random", "sortOrder")]
    public void RoomModerationValidator_ValidatePendingQuery_EnforcesPagePageSizeAndSortOrderBounds(
        int page,
        int pageSize,
        string sortOrder,
        string expectedErrorField)
    {
        var query = new GetPendingRoomModerationQuery("campus-ictu", page, pageSize, sortOrder);

        var ex = Assert.Throws<ValidationException>(() => RoomModerationValidator.ValidatePendingQuery(query));

        Assert.That(ex!.Errors.ContainsKey(expectedErrorField), Is.True);
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    [TestCase("abcd")]
    [TestCase("too-long")]
    public void RoomModerationValidator_ValidateRejectCommand_RejectsMissingShortAndTooLongReasons(string? reasonCase)
    {
        var reason = reasonCase == "too-long" ? new string('x', 501) : reasonCase;
        var command = new RejectRoomModerationCommand("room-1", ModeratorId, reason);

        var ex = Assert.Throws<RequestValidationException>(() => RoomModerationValidator.ValidateRejectCommand(command));

        Assert.That(ex!.Errors.ContainsKey("reason"), Is.True);
    }

    [Test]
    public async Task GetPendingRoomListingsUseCase_FiltersByCampusPaginatesSortsAndEnrichesLandlordInfo()
    {
        var room1 = new Room
        {
            Id = "room-p1",
            CampusId = "campus-ictu",
            Title = "Phòng trọ chờ duyệt 1",
            Description = "Có gác xép",
            Price = 1_500_000m,
            Deposit = 500_000m,
            Area = 20,
            RoomType = "BoardingRoom",
            Address = "Ngõ 89 Z115",
            ImageUrls = ["https://img.test/1.jpg", "https://img.test/2.jpg"],
            LandlordId = LandlordId,
            Status = DetailRoomStatus.Pending,
            IsVerified = false,
            ModerationStatus = ModerationStatus.Pending,
            CreatedAt = new DateTime(2026, 12, 5, 8, 0, 0, DateTimeKind.Utc)
        };

        var moderationRepo = new FakeModerationRepository
        {
            CustomPendingReturn = [room1],
            CustomPendingTotalCount = 1
        };

        var landlordUser = User.RegisterLocalUser(
            EmailAddress.Create("landlord@ictu.edu.vn"),
            "hashed",
            UserRole.Landlord,
            FixedNow);
        var landlordProfile = UserProfile.CreateDefault(LandlordId, UserRole.Landlord, FixedNow);
        landlordProfile.UpdateBasicInfo("Nguyễn Văn Chủ Trọ", PhoneNumber.Create("0987654321"), null, null, FixedNow);

        var useCase = new GetPendingRoomListingsUseCase(
            moderationRepo,
            new FakeUserReader(new Dictionary<Guid, User> { [LandlordId] = landlordUser }),
            new FakeUserProfileRepository(new Dictionary<Guid, UserProfile> { [LandlordId] = landlordProfile }));

        var result = await useCase.ExecuteAsync(new GetPendingRoomModerationQuery("  campus-ictu  ", 1, 10, "DESC"));

        Assert.Multiple(() =>
        {
            Assert.That(moderationRepo.LastPendingCall, Is.EqualTo(("campus-ictu", 1, 10, true)));
            Assert.That(result.TotalCount, Is.EqualTo(1));
            Assert.That(result.Page, Is.EqualTo(1));
            Assert.That(result.PageSize, Is.EqualTo(10));
            Assert.That(result.Items, Has.Count.EqualTo(1));

            var dto = result.Items[0];
            Assert.That(dto.Id, Is.EqualTo("room-p1"));
            Assert.That(dto.CampusId, Is.EqualTo("campus-ictu"));
            Assert.That(dto.ThumbnailUrl, Is.EqualTo("https://img.test/1.jpg"));
            Assert.That(dto.LandlordId, Is.EqualTo(LandlordId));
            Assert.That(dto.LandlordName, Is.EqualTo("Nguyễn Văn Chủ Trọ"));
            Assert.That(dto.LandlordEmail, Is.EqualTo("landlord@ictu.edu.vn"));
            Assert.That(dto.LandlordPhone, Is.EqualTo("0987654321"));
            Assert.That(dto.ModerationStatus, Is.EqualTo(ModerationStatus.Pending));
        });
    }

    [Test]
    public async Task GetPendingRoomListingsUseCase_ExcludesApprovedRejectedAndNonModeratableRooms()
    {
        var pending = new Room { Id = "r-pending", Status = DetailRoomStatus.Pending, IsVerified = false };
        var approved = new Room { Id = "r-approved", Status = DetailRoomStatus.Available, IsVerified = true, ModerationStatus = ModerationStatus.Approved };
        var rejected = new Room { Id = "r-rejected", Status = DetailRoomStatus.Pending, IsVerified = false, ModerationStatus = ModerationStatus.Rejected, RejectionReason = "Sai địa chỉ" };
        var rented = new Room { Id = "r-rented", Status = DetailRoomStatus.Rented, IsVerified = false };

        var moderationRepo = new FakeModerationRepository
        {
            CustomPendingReturn = [pending, approved, rejected, rented],
            CustomPendingTotalCount = 1
        };

        var useCase = new GetPendingRoomListingsUseCase(moderationRepo);
        var result = await useCase.ExecuteAsync(new GetPendingRoomModerationQuery());

        Assert.That(result.Items.Select(x => x.Id), Is.EqualTo(new[] { "r-pending" }));
    }

    [Test]
    public async Task ApproveRoomListingUseCase_PendingRoom_SavesPublishesProjectionAndInvalidatesCampusCache()
    {
        var room = new Room
        {
            Id = "room-approve-1",
            CampusId = "campus-ictu",
            Title = "Phòng trọ mới xây gần ICTU",
            Description = "Đầy đủ điều hòa nóng lạnh",
            Price = 1_800_000m,
            Area = 22.0,
            Address = "15 Ngõ 89 Đường Z115",
            Latitude = 21.5865,
            Longitude = 105.8080,
            ImageUrls = ["https://img.test/cover.jpg"],
            LandlordId = LandlordId,
            Status = DetailRoomStatus.Pending,
            IsVerified = false,
            ModerationStatus = ModerationStatus.Pending
        };

        var moderationRepo = new FakeModerationRepository();
        moderationRepo.Rooms[room.Id] = room;
        var listingRepo = new FakeRoomListingRepository();
        var cacheInvalidator = new FakeCacheInvalidator();

        var useCase = new ApproveRoomListingUseCase(
            moderationRepo,
            cacheInvalidator,
            listingRepo,
            new FixedTimeProvider(FixedNow));

        var decision = await useCase.ExecuteAsync(new ApproveRoomModerationCommand("  room-approve-1  ", ModeratorId));

        Assert.Multiple(() =>
        {
            Assert.That(decision.RoomId, Is.EqualTo("room-approve-1"));
            Assert.That(decision.ModerationStatus, Is.EqualTo(ModerationStatus.Approved));
            Assert.That(decision.Status, Is.EqualTo("Available"));
            Assert.That(decision.IsVerified, Is.True);
            Assert.That(decision.ModeratedBy, Is.EqualTo(ModeratorId));
            Assert.That(decision.ModeratedAt, Is.EqualTo(FixedNow));
            Assert.That(decision.RejectionReason, Is.Null);

            Assert.That(moderationRepo.SavedRooms, Has.Count.EqualTo(1));
            Assert.That(listingRepo.PublishedListings, Has.Count.EqualTo(1));
            Assert.That(listingRepo.PublishedListings[0].IsDisplayable, Is.True);
            Assert.That(listingRepo.PublishedListings[0].ModeratedBy, Is.EqualTo(ModeratorId));
            Assert.That(cacheInvalidator.InvalidatedCampuses, Is.EqualTo(new[] { "campus-ictu" }));
        });
    }

    [Test]
    public void ApproveRoomListingUseCase_MissingRoom_ThrowsNotFoundException()
    {
        var moderationRepo = new FakeModerationRepository();
        var cacheInvalidator = new FakeCacheInvalidator();
        var useCase = new ApproveRoomListingUseCase(moderationRepo, cacheInvalidator);

        Assert.ThrowsAsync<NotFoundException>(() =>
            useCase.ExecuteAsync(new ApproveRoomModerationCommand("missing", ModeratorId)));
        Assert.That(cacheInvalidator.InvalidatedCampuses, Is.Empty);
    }

    [Test]
    public void ApproveRoomListingUseCase_AlreadyModeratedRoom_ThrowsInvalidTransitionWithoutSavingOrInvalidatingCache()
    {
        var approvedRoom = new Room
        {
            Id = "room-already-approved",
            CampusId = "campus-ictu",
            Status = DetailRoomStatus.Available,
            IsVerified = true,
            ModerationStatus = ModerationStatus.Approved
        };

        var moderationRepo = new FakeModerationRepository();
        moderationRepo.Rooms[approvedRoom.Id] = approvedRoom;
        var cacheInvalidator = new FakeCacheInvalidator();
        var useCase = new ApproveRoomListingUseCase(moderationRepo, cacheInvalidator);

        Assert.ThrowsAsync<InvalidRoomModerationTransitionException>(() =>
            useCase.ExecuteAsync(new ApproveRoomModerationCommand("room-already-approved", ModeratorId)));

        Assert.Multiple(() =>
        {
            Assert.That(moderationRepo.SavedRooms, Is.Empty);
            Assert.That(cacheInvalidator.InvalidatedCampuses, Is.Empty);
        });
    }

    [Test]
    public async Task RejectRoomListingUseCase_PendingRoom_SavesHidesProjectionAndInvalidatesCampusCache()
    {
        var room = new Room
        {
            Id = "room-reject-1",
            CampusId = "campus-ictu",
            Title = "Phòng trọ sai thông tin",
            Status = DetailRoomStatus.Pending,
            IsVerified = false,
            ModerationStatus = ModerationStatus.Pending
        };

        var moderationRepo = new FakeModerationRepository();
        moderationRepo.Rooms[room.Id] = room;
        var visibilityWriter = new FakeVisibilityWriter("campus-ictu", "campus-secondary");
        var cacheInvalidator = new FakeCacheInvalidator();

        var useCase = new RejectRoomListingUseCase(
            moderationRepo,
            cacheInvalidator,
            visibilityWriter,
            new FixedTimeProvider(FixedNow));

        var decision = await useCase.ExecuteAsync(new RejectRoomModerationCommand(
            "room-reject-1",
            ModeratorId,
            "  Hình ảnh tải lên không phải ảnh thật của phòng trọ  "));

        Assert.Multiple(() =>
        {
            Assert.That(decision.RoomId, Is.EqualTo("room-reject-1"));
            Assert.That(decision.ModerationStatus, Is.EqualTo(ModerationStatus.Rejected));
            Assert.That(decision.Status, Is.EqualTo("Pending"));
            Assert.That(decision.IsVerified, Is.False);
            Assert.That(decision.ModeratedBy, Is.EqualTo(ModeratorId));
            Assert.That(decision.ModeratedAt, Is.EqualTo(FixedNow));
            Assert.That(decision.RejectionReason, Is.EqualTo("Hình ảnh tải lên không phải ảnh thật của phòng trọ"));

            Assert.That(moderationRepo.SavedRooms, Has.Count.EqualTo(1));
            Assert.That(visibilityWriter.HiddenRoomIds, Is.EqualTo(new[] { "room-reject-1" }));
            Assert.That(cacheInvalidator.InvalidatedCampuses, Is.EquivalentTo(new[] { "campus-ictu", "campus-secondary" }));
        });
    }

    [Test]
    public void RejectRoomListingUseCase_InvalidReason_ThrowsRequestValidationBeforeLoadingRoom()
    {
        var moderationRepo = new FakeModerationRepository();
        var cacheInvalidator = new FakeCacheInvalidator();
        var useCase = new RejectRoomListingUseCase(moderationRepo, cacheInvalidator);

        var ex = Assert.ThrowsAsync<RequestValidationException>(() =>
            useCase.ExecuteAsync(new RejectRoomModerationCommand("room-1", ModeratorId, "   ")));

        Assert.Multiple(() =>
        {
            Assert.That(ex!.Errors.ContainsKey("reason"), Is.True);
            Assert.That(moderationRepo.GetByIdCalls, Is.Zero);
        });
    }

    [Test]
    public void RejectRoomListingUseCase_MissingRoom_ThrowsNotFoundException()
    {
        var moderationRepo = new FakeModerationRepository();
        var cacheInvalidator = new FakeCacheInvalidator();
        var useCase = new RejectRoomListingUseCase(moderationRepo, cacheInvalidator);

        Assert.ThrowsAsync<NotFoundException>(() =>
            useCase.ExecuteAsync(new RejectRoomModerationCommand("missing", ModeratorId, "Thông tin liên hệ giả mạo")));
    }
}
