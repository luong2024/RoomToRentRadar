using NSubstitute;
using RoomToRentRadar.Application.UseCases.Reviews;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Reviews;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadarUnitTests.Application.Reviews;

[TestFixture]
public class RoomReviewUseCasesTests
{
    private static readonly DateTime FixedNow = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);

    private IRoomRepository _roomRepo = null!;
    private IRoomReviewRepository _reviewRepo = null!;
    private IUserRepository _userRepo = null!;
    private ICurrentUserContextPort _userContext = null!;
    private IClock _clock = null!;

    [SetUp]
    public void SetUp()
    {
        _roomRepo = Substitute.For<IRoomRepository>();
        _reviewRepo = Substitute.For<IRoomReviewRepository>();
        _userRepo = Substitute.For<IUserRepository>();
        _userContext = Substitute.For<ICurrentUserContextPort>();
        _clock = Substitute.For<IClock>();
        _clock.UtcNow.Returns(FixedNow);
    }

    [Test]
    public async Task Create_ValidStudentAndAvailableRoom_PersistsAndReturnsDto()
    {
        var room = CreateAvailableRoom("landlord-1");
        var student = CreateStudentUser("Nguyen Van A");

        _roomRepo.GetByIdAsync(room.Id, Arg.Any<CancellationToken>()).Returns(room);
        _reviewRepo.GetByRoomAndStudentAsync(room.Id, student.Id, Arg.Any<CancellationToken>())
            .Returns((RoomReview?)null);
        _userRepo.GetByIdAsync(student.Id, Arg.Any<CancellationToken>()).Returns(student);

        var useCase = new CreateRoomReviewUseCase(_roomRepo, _reviewRepo, _userRepo, _userContext, _clock);
        var result = await useCase.ExecuteAsync(room.Id, student.Id, new CreateRoomReviewRequest(5, "Great!"));

        await _reviewRepo.Received(1).AddAsync(
            Arg.Is<RoomReview>(r => r.RoomId == room.Id && r.StudentId == student.Id && r.Rating == 5),
            Arg.Any<CancellationToken>());

        Assert.Multiple(() =>
        {
            Assert.That(result.RoomId, Is.EqualTo(room.Id));
            Assert.That(result.StudentName, Is.EqualTo("Nguyen Van A"));
            Assert.That(result.Rating, Is.EqualTo(5));
            Assert.That(result.Comment, Is.EqualTo("Great!"));
            Assert.That(result.ConcurrencyToken, Is.EqualTo("1"));
        });
    }

    [Test]
    public Task Create_LandlordRatesOwnRoom_ThrowsForbiddenRoleException()
    {
        var room = CreateAvailableRoom("landlord-1");
        _roomRepo.GetByIdAsync(room.Id, Arg.Any<CancellationToken>()).Returns(room);

        var useCase = new CreateRoomReviewUseCase(_roomRepo, _reviewRepo, _userRepo, _userContext, _clock);

        Assert.ThrowsAsync<ForbiddenRoleException>(async () =>
            await useCase.ExecuteAsync(room.Id, "landlord-1", new CreateRoomReviewRequest(5, "Self rate")));
        return Task.CompletedTask;
    }

    [Test]
    public Task Create_DuplicateReview_ThrowsConcurrencyConflictException()
    {
        var room = CreateAvailableRoom("landlord-1");
        var existing = RoomReview.Create("rev-1", room.Id, "student-1", 4, "First", FixedNow);

        _roomRepo.GetByIdAsync(room.Id, Arg.Any<CancellationToken>()).Returns(room);
        _reviewRepo.GetByRoomAndStudentAsync(room.Id, "student-1", Arg.Any<CancellationToken>()).Returns(existing);

        var useCase = new CreateRoomReviewUseCase(_roomRepo, _reviewRepo, _userRepo, _userContext, _clock);

        Assert.ThrowsAsync<ConcurrencyConflictException>(async () =>
            await useCase.ExecuteAsync(room.Id, "student-1", new CreateRoomReviewRequest(5, "Second")));
        return Task.CompletedTask;
    }

    [Test]
    public Task Update_MissingIfMatch_ThrowsIfMatchRequiredException()
    {
        var useCase = new UpdateRoomReviewUseCase(_reviewRepo, _userRepo, _clock);

        Assert.ThrowsAsync<IfMatchRequiredException>(async () =>
            await useCase.ExecuteAsync("room-1", "rev-1", "student-1", null, new UpdateRoomReviewRequest(4, "Edit")));
        return Task.CompletedTask;
    }

    [Test]
    public Task Update_StaleIfMatch_ThrowsEtagMismatchException()
    {
        var existing = RoomReview.Rehydrate("rev-1", "room-1", "student-1", 4, "Old", FixedNow, FixedNow, version: 2);
        _reviewRepo.GetByIdAsync("rev-1", Arg.Any<CancellationToken>()).Returns(existing);

        var useCase = new UpdateRoomReviewUseCase(_reviewRepo, _userRepo, _clock);

        Assert.ThrowsAsync<EtagMismatchException>(async () =>
            await useCase.ExecuteAsync("room-1", "rev-1", "student-1", "\"1\"", new UpdateRoomReviewRequest(5, "New")));
        return Task.CompletedTask;
    }

    [Test]
    public Task Update_OtherStudentReview_ThrowsEntityNotFoundException()
    {
        var existing = RoomReview.Create("rev-1", "room-1", "student-1", 4, "Old", FixedNow);
        _reviewRepo.GetByIdAsync("rev-1", Arg.Any<CancellationToken>()).Returns(existing);

        var useCase = new UpdateRoomReviewUseCase(_reviewRepo, _userRepo, _clock);

        Assert.ThrowsAsync<EntityNotFoundException>(async () =>
            await useCase.ExecuteAsync("room-1", "rev-1", "student-2", "\"1\"", new UpdateRoomReviewRequest(1, "Hijack")));
        return Task.CompletedTask;
    }

    [Test]
    public Task Delete_OtherStudentReview_ThrowsEntityNotFoundException()
    {
        var existing = RoomReview.Create("rev-1", "room-1", "student-1", 4, "Old", FixedNow);
        _reviewRepo.GetByIdAsync("rev-1", Arg.Any<CancellationToken>()).Returns(existing);

        var useCase = new DeleteRoomReviewUseCase(_reviewRepo);

        Assert.ThrowsAsync<EntityNotFoundException>(async () =>
            await useCase.ExecuteAsync("room-1", "rev-1", "student-2"));
        return Task.CompletedTask;
    }

    [Test]
    public async Task List_ValidRoom_ReturnsSummaryAndPagedReviews()
    {
        var room = CreateAvailableRoom("landlord-1");
        _roomRepo.GetByIdAsync(room.Id, Arg.Any<CancellationToken>()).Returns(room);
        _reviewRepo.GetSummaryByRoomIdAsync(room.Id, Arg.Any<CancellationToken>())
            .Returns(RoomRatingSummary.FromCounts(1, 0, 0, 0, 0));

        var row = new RoomReviewReadRow("rev-1", room.Id, "student-1", "Student A", 5, "Nice", FixedNow, FixedNow, 1);
        _reviewRepo.ListByRoomAsync(room.Id, 1, 10, Arg.Any<CancellationToken>())
            .Returns(PagedResultFactory.Create(new[] { row }, 1, PageRequest.Normalize(1, 10)));

        var useCase = new ListRoomReviewsUseCase(_roomRepo, _reviewRepo, _userContext);
        var result = await useCase.ExecuteAsync(new ListRoomReviewsQuery(room.Id, 1, 10));

        Assert.Multiple(() =>
        {
            Assert.That(result.Summary.TotalReviews, Is.EqualTo(1));
            Assert.That(result.Summary.AverageRating, Is.EqualTo(5.0));
            Assert.That(result.Reviews.Items, Has.Count.EqualTo(1));
            Assert.That(result.Reviews.Items[0].StudentName, Is.EqualTo("Student A"));
        });
    }

    [Test]
    public Task Create_RoomNotFound_ThrowsEntityNotFoundException()
    {
        _roomRepo.GetByIdAsync("missing-room", Arg.Any<CancellationToken>()).Returns((Room?)null);

        var useCase = new CreateRoomReviewUseCase(_roomRepo, _reviewRepo, _userRepo, _userContext, _clock);

        var ex = Assert.ThrowsAsync<EntityNotFoundException>(async () =>
            await useCase.ExecuteAsync("missing-room", "student-1", new CreateRoomReviewRequest(5, "Nice")));

        Assert.That(ex!.ErrorCode, Is.EqualTo(ProblemCodes.RoomNotFound));
        return Task.CompletedTask;
    }

    [Test]
    public Task Create_SuspendedRoom_ThrowsEntityNotFoundException()
    {
        var room = CreateAvailableRoom("landlord-1");
        room.Suspend("Policy violation", FixedNow);
        _roomRepo.GetByIdAsync(room.Id, Arg.Any<CancellationToken>()).Returns(room);
        _userContext.UserId.Returns("student-1");
        _userContext.Role.Returns(UserRole.Student.ToString());

        var useCase = new CreateRoomReviewUseCase(_roomRepo, _reviewRepo, _userRepo, _userContext, _clock);

        Assert.ThrowsAsync<EntityNotFoundException>(async () =>
            await useCase.ExecuteAsync(room.Id, "student-1", new CreateRoomReviewRequest(4, "Hidden")));
        return Task.CompletedTask;
    }

    [Test]
    public async Task Create_MissingUserProfile_FallsBackStudentNameToDefault()
    {
        var room = CreateAvailableRoom("landlord-1");
        _roomRepo.GetByIdAsync(room.Id, Arg.Any<CancellationToken>()).Returns(room);
        _reviewRepo.GetByRoomAndStudentAsync(room.Id, "student-1", Arg.Any<CancellationToken>())
            .Returns((RoomReview?)null);
        _userRepo.GetByIdAsync("student-1", Arg.Any<CancellationToken>()).Returns((User?)null);

        var useCase = new CreateRoomReviewUseCase(_roomRepo, _reviewRepo, _userRepo, _userContext, _clock);
        var result = await useCase.ExecuteAsync(room.Id, "student-1", new CreateRoomReviewRequest(4, null));

        Assert.That(result.StudentName, Is.EqualTo("Student"));
    }

    [Test]
    public async Task Update_ValidOwnerAndMatchingIfMatch_UpdatesPersistsAndIncrementsToken()
    {
        var existing = RoomReview.Create("rev-1", "room-1", "student-1", 3, "Initial", FixedNow);
        var student = CreateStudentUser("Student One");
        var later = FixedNow.AddMinutes(30);
        _clock.UtcNow.Returns(later);

        _reviewRepo.GetByIdAsync("rev-1", Arg.Any<CancellationToken>()).Returns(existing);
        _userRepo.GetByIdAsync("student-1", Arg.Any<CancellationToken>()).Returns(student);

        var useCase = new UpdateRoomReviewUseCase(_reviewRepo, _userRepo, _clock);
        var result = await useCase.ExecuteAsync(
            "  room-1 ",
            " rev-1 ",
            " student-1 ",
            "\"1\"",
            new UpdateRoomReviewRequest(5, "  Much better  "));

        await _reviewRepo.Received(1).UpdateAsync(
            Arg.Is<RoomReview>(r => r.Id == "rev-1" && r.Rating == 5 && r.Comment == "Much better"),
            Arg.Any<CancellationToken>());

        Assert.Multiple(() =>
        {
            Assert.That(result.Rating, Is.EqualTo(5));
            Assert.That(result.Comment, Is.EqualTo("Much better"));
            Assert.That(result.StudentName, Is.EqualTo("Student One"));
            Assert.That(result.ConcurrencyToken, Is.EqualTo("2"));
            Assert.That(result.UpdatedAtUtc, Is.EqualTo(later));
        });
    }

    [Test]
    public Task Update_MismatchedRoomId_ThrowsEntityNotFoundException()
    {
        var existing = RoomReview.Create("rev-1", "room-1", "student-1", 4, "Ok", FixedNow);
        _reviewRepo.GetByIdAsync("rev-1", Arg.Any<CancellationToken>()).Returns(existing);

        var useCase = new UpdateRoomReviewUseCase(_reviewRepo, _userRepo, _clock);

        Assert.ThrowsAsync<EntityNotFoundException>(async () =>
            await useCase.ExecuteAsync("room-other", "rev-1", "student-1", "\"1\"", new UpdateRoomReviewRequest(5, "Edit")));
        return Task.CompletedTask;
    }

    [TestCase("abc")]
    [TestCase("W/\"1\"")]
    public Task Update_MalformedOrWeakIfMatch_ThrowsEtagMismatchException(string badIfMatch)
    {
        var useCase = new UpdateRoomReviewUseCase(_reviewRepo, _userRepo, _clock);

        Assert.ThrowsAsync<EtagMismatchException>(async () =>
            await useCase.ExecuteAsync("room-1", "rev-1", "student-1", badIfMatch, new UpdateRoomReviewRequest(5, "Edit")));
        return Task.CompletedTask;
    }

    [Test]
    public async Task Delete_ValidOwner_CallsDeleteAsyncWithNormalizedIds()
    {
        var existing = RoomReview.Create("rev-1", "room-1", "student-1", 4, "Ok", FixedNow);
        _reviewRepo.GetByIdAsync("rev-1", Arg.Any<CancellationToken>()).Returns(existing);

        var useCase = new DeleteRoomReviewUseCase(_reviewRepo);
        await useCase.ExecuteAsync(" room-1 ", " rev-1 ", " student-1 ");

        await _reviewRepo.Received(1).DeleteAsync("rev-1", "student-1", Arg.Any<CancellationToken>());
    }

    [Test]
    public Task Delete_MismatchedRoomId_ThrowsEntityNotFoundException()
    {
        var existing = RoomReview.Create("rev-1", "room-1", "student-1", 4, "Ok", FixedNow);
        _reviewRepo.GetByIdAsync("rev-1", Arg.Any<CancellationToken>()).Returns(existing);

        var useCase = new DeleteRoomReviewUseCase(_reviewRepo);

        Assert.ThrowsAsync<EntityNotFoundException>(async () =>
            await useCase.ExecuteAsync("room-other", "rev-1", "student-1"));
        return Task.CompletedTask;
    }

    [Test]
    public async Task List_EmptyRoom_ReturnsEmptySummaryAndEmptyPage()
    {
        var room = CreateAvailableRoom("landlord-1");
        _roomRepo.GetByIdAsync(room.Id, Arg.Any<CancellationToken>()).Returns(room);
        _reviewRepo.GetSummaryByRoomIdAsync(room.Id, Arg.Any<CancellationToken>()).Returns(RoomRatingSummary.Empty);
        _reviewRepo.ListByRoomAsync(room.Id, 1, 10, Arg.Any<CancellationToken>())
            .Returns(PagedResultFactory.Empty<RoomReviewReadRow>(PageRequest.Normalize(1, 10)));

        var useCase = new ListRoomReviewsUseCase(_roomRepo, _reviewRepo, _userContext);
        var result = await useCase.ExecuteAsync(new ListRoomReviewsQuery(room.Id, 1, 10));

        Assert.Multiple(() =>
        {
            Assert.That(result.Summary.AverageRating, Is.Null);
            Assert.That(result.Summary.TotalReviews, Is.Zero);
            Assert.That(result.Summary.Tier, Is.EqualTo(RatingTier.Unrated));
            Assert.That(result.Reviews.Items, Is.Empty);
            Assert.That(result.Reviews.TotalCount, Is.Zero);
        });
    }

    [Test]
    public Task List_SuspendedRoom_ThrowsEntityNotFoundException()
    {
        var room = CreateAvailableRoom("landlord-1");
        room.Suspend("Moderation", FixedNow);
        _roomRepo.GetByIdAsync(room.Id, Arg.Any<CancellationToken>()).Returns(room);
        _userContext.UserId.Returns((string?)null);
        _userContext.Role.Returns((string?)null);

        var useCase = new ListRoomReviewsUseCase(_roomRepo, _reviewRepo, _userContext);

        Assert.ThrowsAsync<EntityNotFoundException>(async () =>
            await useCase.ExecuteAsync(new ListRoomReviewsQuery(room.Id, 1, 10)));
        return Task.CompletedTask;
    }

    [Test]
    public async Task List_OutOfRangePaging_NormalizesPageNumberAndClampsPageSize()
    {
        var room = CreateAvailableRoom("landlord-1");
        _roomRepo.GetByIdAsync(room.Id, Arg.Any<CancellationToken>()).Returns(room);
        _reviewRepo.GetSummaryByRoomIdAsync(room.Id, Arg.Any<CancellationToken>()).Returns(RoomRatingSummary.Empty);
        _reviewRepo.ListByRoomAsync(room.Id, 1, ListRoomReviewsQuery.MaxPageSize, Arg.Any<CancellationToken>())
            .Returns(PagedResultFactory.Empty<RoomReviewReadRow>(PageRequest.Normalize(1, ListRoomReviewsQuery.MaxPageSize)));

        var useCase = new ListRoomReviewsUseCase(_roomRepo, _reviewRepo, _userContext);
        await useCase.ExecuteAsync(new ListRoomReviewsQuery(room.Id, PageNumber: 0, PageSize: 999));

        await _reviewRepo.Received(1).ListByRoomAsync(
            room.Id,
            1,
            ListRoomReviewsQuery.MaxPageSize,
            Arg.Any<CancellationToken>());
    }

    private static Room CreateAvailableRoom(string landlordId)
    {
        var room = Room.Create(
            landlordId: landlordId,
            title: "Phòng trọ gần ICTU",
            roomType: RoomType.BoardingRoom,
            monthlyRentVnd: 1_500_000,
            depositVnd: 1_500_000,
            areaM2: 20,
            addressLine: "123 Quyết Thắng",
            ward: "Quyết Thắng",
            district: "Thái Nguyên",
            latitude: 21.585,
            longitude: 105.806,
            utcNow: FixedNow);
        return room;
    }

    private static User CreateStudentUser(string fullName) =>
        User.RegisterLocal(
            email: "student@ictu.edu.vn",
            passwordHash: "hash",
            fullName: fullName,
            role: UserRole.Student,
            phoneNumber: null,
            studentCode: "DTC123",
            utcNow: FixedNow);
}
