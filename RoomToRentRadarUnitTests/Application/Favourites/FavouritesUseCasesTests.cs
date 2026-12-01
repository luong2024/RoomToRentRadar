using NSubstitute;
using RoomToRentRadar.Application.UseCases.Favourites;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadarUnitTests.Application.Favourites;

/// <summary>
/// US06 / T06.1: unit tests for <see cref="AddFavouriteUseCase"/>,
/// <see cref="RemoveFavouriteUseCase"/>, and <see cref="ListMyFavouritesUseCase"/>.
/// </summary>
[TestFixture]
public class FavouritesUseCasesTests
{
    private static readonly DateTime FixedNow = new(2026, 11, 30, 8, 0, 0, DateTimeKind.Utc);
    private static readonly Campus DefaultCampus = new("ICTU", "ĐH CNTT & TT", "ICTU", 21.5851, 105.8066, true, 0);
    private static readonly Campus TumpCampus = new("TUMP", "ĐH Y Dược", "TUMP", 21.5920, 105.8330, false, 1);

    private IRoomRepository _roomRepository = null!;
    private IFavouriteRepository _favouriteRepository = null!;
    private ICampusRepository _campusRepository = null!;
    private IUserRepository _userRepository = null!;
    private ICurrentUserContextPort _currentUserContext = null!;
    private IClock _clock = null!;
    private IPhotoStoragePort _photoStorage = null!;

    [SetUp]
    public void SetUp()
    {
        _roomRepository = Substitute.For<IRoomRepository>();
        _favouriteRepository = Substitute.For<IFavouriteRepository>();
        _campusRepository = Substitute.For<ICampusRepository>();
        _userRepository = Substitute.For<IUserRepository>();
        _currentUserContext = Substitute.For<ICurrentUserContextPort>();
        _clock = Substitute.For<IClock>();
        _photoStorage = new FakePhotoStorage();

        _clock.UtcNow.Returns(FixedNow);
        _currentUserContext.IsAuthenticated.Returns(true);
        _currentUserContext.UserId.Returns("student-1");
        _currentUserContext.Role.Returns(nameof(UserRole.Student));
    }

    private AddFavouriteUseCase CreateAddUseCase() =>
        new(_roomRepository, _favouriteRepository, _currentUserContext, _clock);

    private RemoveFavouriteUseCase CreateRemoveUseCase() =>
        new(_favouriteRepository);

    private ListMyFavouritesUseCase CreateListUseCase() =>
        new(_favouriteRepository, _campusRepository, _userRepository, _photoStorage);

    // ----------------------------------------------------------------- AddFavouriteUseCase

    [TestCase(ListingStatus.Available)]
    [TestCase(ListingStatus.Rented)]
    [TestCase(ListingStatus.Unpublished)]
    public async Task AddFavourite_PublicRoom_SavesIdempotentlyWithMaxLimit200(ListingStatus status)
    {
        var room = AppTestData.NewRoom(id: "room-1", status: status);
        _roomRepository.GetByIdAsync("room-1", Arg.Any<CancellationToken>()).Returns(room);
        _favouriteRepository
            .AddIdempotentAsync(Arg.Any<Favourite>(), Favourite.MaxFavouritesPerUser, Arg.Any<CancellationToken>())
            .Returns(FavouriteAddOutcome.Added);

        await CreateAddUseCase().ExecuteAsync("  student-1  ", "  room-1  ");

        await _favouriteRepository.Received(1).AddIdempotentAsync(
            Arg.Is<Favourite>(f =>
                f.UserId == "student-1" &&
                f.RoomId == "room-1" &&
                f.CreatedAtUtc == FixedNow),
            200,
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task AddFavourite_AlreadySaved_CompletesIdempotently()
    {
        var room = AppTestData.NewRoom(id: "room-1", status: ListingStatus.Available);
        _roomRepository.GetByIdAsync("room-1", Arg.Any<CancellationToken>()).Returns(room);
        _favouriteRepository
            .AddIdempotentAsync(Arg.Any<Favourite>(), Favourite.MaxFavouritesPerUser, Arg.Any<CancellationToken>())
            .Returns(FavouriteAddOutcome.AlreadyExists);

        await CreateAddUseCase().ExecuteAsync("student-1", "room-1");

        await _favouriteRepository.Received(1).AddIdempotentAsync(
            Arg.Any<Favourite>(), Favourite.MaxFavouritesPerUser, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task AddFavourite_MissingRoom_ThrowsEntityNotFoundWithRoomNotFoundCode()
    {
        _roomRepository.GetByIdAsync("missing-room", Arg.Any<CancellationToken>()).Returns((Room?)null);

        var ex = Assert.ThrowsAsync<EntityNotFoundException>(
            async () => await CreateAddUseCase().ExecuteAsync("student-1", "missing-room"));

        Assert.That(ex!.ErrorCode, Is.EqualTo(ProblemCodes.RoomNotFound));
        await _favouriteRepository.DidNotReceiveWithAnyArgs()
            .AddIdempotentAsync(default!, default, default);
    }

    [Test]
    public async Task AddFavourite_BlankRoomId_ThrowsEntityNotFoundWithRoomNotFoundCode()
    {
        var ex = Assert.ThrowsAsync<EntityNotFoundException>(
            async () => await CreateAddUseCase().ExecuteAsync("student-1", "   "));

        Assert.That(ex!.ErrorCode, Is.EqualTo(ProblemCodes.RoomNotFound));
        await _favouriteRepository.DidNotReceiveWithAnyArgs()
            .AddIdempotentAsync(default!, default, default);
    }

    [TestCase(ListingStatus.PendingReview)]
    [TestCase(ListingStatus.Rejected)]
    [TestCase(ListingStatus.Suspended)]
    public async Task AddFavourite_HiddenRoomForNonOwner_ThrowsEntityNotFoundAntiIdor(ListingStatus status)
    {
        var hiddenRoom = AppTestData.NewRoom(id: "room-hidden", landlordId: "landlord-other", status: status);
        _roomRepository.GetByIdAsync("room-hidden", Arg.Any<CancellationToken>()).Returns(hiddenRoom);

        var ex = Assert.ThrowsAsync<EntityNotFoundException>(
            async () => await CreateAddUseCase().ExecuteAsync("student-1", "room-hidden"));

        Assert.That(ex!.ErrorCode, Is.EqualTo(ProblemCodes.RoomNotFound));
        await _favouriteRepository.DidNotReceiveWithAnyArgs()
            .AddIdempotentAsync(default!, default, default);
    }

    [Test]
    public async Task AddFavourite_ExceedsLimit200_ThrowsLimitExceededException()
    {
        var room = AppTestData.NewRoom(id: "room-201", status: ListingStatus.Available);
        _roomRepository.GetByIdAsync("room-201", Arg.Any<CancellationToken>()).Returns(room);
        _favouriteRepository
            .AddIdempotentAsync(Arg.Any<Favourite>(), Favourite.MaxFavouritesPerUser, Arg.Any<CancellationToken>())
            .Returns(FavouriteAddOutcome.LimitExceeded);

        var ex = Assert.ThrowsAsync<LimitExceededException>(
            async () => await CreateAddUseCase().ExecuteAsync("student-1", "room-201"));

        Assert.That(ex!.ErrorCode, Is.EqualTo(ProblemCodes.LimitExceeded));
    }

    // ----------------------------------------------------------------- RemoveFavouriteUseCase

    [Test]
    public async Task RemoveFavourite_ValidIds_CallsRepositoryWithTrimmedIds()
    {
        await CreateRemoveUseCase().ExecuteAsync("  student-1  ", "  room-1  ");

        await _favouriteRepository.Received(1).RemoveAsync("student-1", "room-1", Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task RemoveFavourite_BlankRoomId_CompletesIdempotentlyWithoutCallingRepository()
    {
        await CreateRemoveUseCase().ExecuteAsync("student-1", "   ");

        await _favouriteRepository.DidNotReceiveWithAnyArgs().RemoveAsync(default!, default!, default);
    }

    // ----------------------------------------------------------------- ListMyFavouritesUseCase

    [Test]
    public async Task ListMyFavourites_UsesProfileCampusWhenQueryCampusOmitted_AndMapsCurrentPriceAndStatus()
    {
        var student = User.Reconstitute(
            id: "student-1",
            email: "student@ictu.edu.vn",
            fullName: "Student A",
            passwordHash: "hash",
            role: UserRole.Student,
            authProvider: AuthProvider.Local,
            ssoSubjectId: null,
            phoneNumber: null,
            studentCode: null,
            isVerified: true,
            failedLoginCount: 0,
            lockoutEndUtc: null,
            createdAtUtc: FixedNow,
            updatedAtUtc: FixedNow,
            selectedCampusId: "TUMP");

        _userRepository.GetByIdAsync("student-1", Arg.Any<CancellationToken>()).Returns(student);
        _campusRepository.GetByIdAsync("TUMP", Arg.Any<CancellationToken>()).Returns(TumpCampus);

        var rows = new List<FavouriteRoomRow>
        {
            new(
                RoomId: "room-rented",
                Title: "Phòng đã thuê",
                MonthlyRentVnd: 2_300_000L,
                AreaM2: 24.5,
                RoomType: RoomType.BoardingRoom,
                Status: ListingStatus.Rented,
                IsVerified: true,
                CoverThumbPath: "rooms/2026/11/p1/thumb.jpg",
                Latitude: TumpCampus.Latitude,
                Longitude: TumpCampus.Longitude,
                PublishedAtUtc: FixedNow.AddDays(-5),
                SavedAtUtc: FixedNow,
                Furnishing: Furnishing.Basic)
        };
        _favouriteRepository
            .ListByUserAsync("student-1", 1, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<FavouriteRoomRow>(rows, TotalCount: 1, PageNumber: 1, PageSize: 20));

        var result = await CreateListUseCase().ExecuteAsync("student-1");

        Assert.That(result.Items, Has.Count.EqualTo(1));
        var item = result.Items[0];
        Assert.Multiple(() =>
        {
            Assert.That(item.SavedAtUtc, Is.EqualTo(FixedNow));
            Assert.That(item.Room.Id, Is.EqualTo("room-rented"));
            Assert.That(item.Room.MonthlyRentVnd, Is.EqualTo(2_300_000L));
            Assert.That(item.Room.Status, Is.EqualTo(ListingStatus.Rented));
            Assert.That(item.Room.IsFavourite, Is.True);
            Assert.That(item.Room.DistanceKm, Is.EqualTo(0.0));
            Assert.That(item.Room.CoverThumbUrl, Is.EqualTo("https://media.test/rooms/2026/11/p1/thumb.jpg"));
            Assert.That(item.Room.Furnishing, Is.EqualTo(Furnishing.Basic));
        });
    }

    [Test]
    public async Task ListMyFavourites_ClampsPageParameters_AndFallsBackToDefaultCampus()
    {
        _userRepository.GetByIdAsync("student-1", Arg.Any<CancellationToken>()).Returns((User?)null);
        _campusRepository.GetDefaultCampusAsync(Arg.Any<CancellationToken>()).Returns(DefaultCampus);
        _favouriteRepository
            .ListByUserAsync("student-1", 1, 50, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<FavouriteRoomRow>(Array.Empty<FavouriteRoomRow>(), 0, 1, 50));

        var result = await CreateListUseCase().ExecuteAsync("student-1", campusId: null, pageNumber: 0, pageSize: 999);

        await _favouriteRepository.Received(1).ListByUserAsync("student-1", 1, 50, Arg.Any<CancellationToken>());
        Assert.Multiple(() =>
        {
            Assert.That(result.PageNumber, Is.EqualTo(1));
            Assert.That(result.PageSize, Is.EqualTo(50));
            Assert.That(result.Items, Is.Empty);
        });
    }

    [Test]
    public async Task ListMyFavourites_UnknownCampusId_ThrowsDomainValidationWithCampusNotFound()
    {
        _campusRepository.GetByIdAsync("UNKNOWN", Arg.Any<CancellationToken>()).Returns((Campus?)null);

        var ex = Assert.ThrowsAsync<DomainValidationException>(
            async () => await CreateListUseCase().ExecuteAsync("student-1", campusId: "UNKNOWN"));

        Assert.That(ex!.ErrorCode, Is.EqualTo(ProblemCodes.CampusNotFound));
        await _favouriteRepository.DidNotReceiveWithAnyArgs()
            .ListByUserAsync(default!, default, default, default);
    }

    [Test]
    public async Task ListMyFavourites_ResolvesCampusFromPassedUserId_EvenWhenCurrentUserContextDiffers()
    {
        _currentUserContext.IsAuthenticated.Returns(false);
        _currentUserContext.UserId.Returns("other-user");

        var student = User.Reconstitute(
            id: "student-1",
            email: "student@ictu.edu.vn",
            fullName: "Student A",
            passwordHash: "hash",
            role: UserRole.Student,
            authProvider: AuthProvider.Local,
            ssoSubjectId: null,
            phoneNumber: null,
            studentCode: null,
            isVerified: true,
            failedLoginCount: 0,
            lockoutEndUtc: null,
            createdAtUtc: FixedNow,
            updatedAtUtc: FixedNow,
            selectedCampusId: "TUMP");

        _userRepository.GetByIdAsync("student-1", Arg.Any<CancellationToken>()).Returns(student);
        _campusRepository.GetByIdAsync("TUMP", Arg.Any<CancellationToken>()).Returns(TumpCampus);
        _favouriteRepository
            .ListByUserAsync("student-1", 1, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<FavouriteRoomRow>(
                new List<FavouriteRoomRow>
                {
                    new(
                        RoomId: "room-1",
                        Title: "Phòng gần Y Dược",
                        MonthlyRentVnd: 1_800_000L,
                        AreaM2: 20.0,
                        RoomType: RoomType.BoardingRoom,
                        Status: ListingStatus.Available,
                        IsVerified: true,
                        CoverThumbPath: null,
                        Latitude: TumpCampus.Latitude,
                        Longitude: TumpCampus.Longitude,
                        PublishedAtUtc: FixedNow,
                        SavedAtUtc: FixedNow,
                        Furnishing: null)
                },
                TotalCount: 1,
                PageNumber: 1,
                PageSize: 20));

        var result = await CreateListUseCase().ExecuteAsync("  student-1  ");

        Assert.That(result.Items[0].Room.DistanceKm, Is.EqualTo(0.0));
        await _userRepository.Received(1).GetByIdAsync("student-1", Arg.Any<CancellationToken>());
        await _userRepository.DidNotReceive().GetByIdAsync("other-user", Arg.Any<CancellationToken>());
    }
}
