namespace RoomToRentRadar.Adapters.Tests;

using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Moq;
using RoomToRentRadar.Adapters.Outbound.Caching;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Application.UseCases;
using RoomToRentRadar.Application.UseCases.RoomListings;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Adapters.Inbound.WebApi.Contracts;
using RoomToRentRadar.Adapters.Inbound.WebApi.Controllers;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;

[TestFixture]
public class RoomListingsControllerTests
{
    private FakeSearchRoomsUseCase _useCase = null!;
    private RoomListingsController _controller = null!;

    [SetUp]
    public void Setup()
    {
        _useCase = new FakeSearchRoomsUseCase();
        _controller = new RoomListingsController(_useCase);
    }

    [Test]
    public async Task GetRoomsAsync_ReusesCachedPageUntilCampusInvalidation()
    {
        var clock = new Mock<Microsoft.Extensions.Internal.ISystemClock>();
        var now = DateTimeOffset.UtcNow;
        clock.SetupGet(c => c.UtcNow).Returns(() => now);
        using var memory = new MemoryCache(new MemoryCacheOptions { Clock = clock.Object });
        var cache = new MemoryCacheService(memory);
        var rooms = new Mock<IRoomRepository>();
        var room = new Room { Id = "r", CampusId = "ictu", Title = "First title", IsVerified = true };
        rooms.Setup(r => r.SearchAsync(It.IsAny<SearchRoomsQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(((IReadOnlyList<Room>)new[] { room }, 1));
        var controller = new RoomListingsController(new SearchRoomsUseCase(rooms.Object, cacheService: cache));
        var query = new GetRoomsQuery { CampusId = "ictu", SortBy = "price" };

        async Task<string> GetTitle(GetRoomsQuery request)
        {
            var response = (OkObjectResult)await controller.GetRoomsAsync(request, CancellationToken.None);
            return ((PagedResult<RoomListingDto>)response.Value!).Items.Single().Title;
        }

        Assert.That(await GetTitle(query), Is.EqualTo("First title"));
        room.Title = "Updated title";
        Assert.That(await GetTitle(query), Is.EqualTo("First title"));
        rooms.Verify(r => r.SearchAsync(It.IsAny<SearchRoomsQuery>(), It.IsAny<CancellationToken>()), Times.Once);
        Assert.That(await GetTitle(query with { MinPrice = 0 }), Is.EqualTo("Updated title"));

        await new RoomListingCacheInvalidator(cache).InvalidateCampusAsync("ictu");
        Assert.That(await GetTitle(query), Is.EqualTo("Updated title"));
        rooms.Verify(r => r.SearchAsync(It.IsAny<SearchRoomsQuery>(), It.IsAny<CancellationToken>()), Times.Exactly(3));

        room.Title = "After expiry";
        now = now.AddSeconds(119);
        Assert.That(await GetTitle(query), Is.EqualTo("Updated title"));
        now = now.AddSeconds(2);
        Assert.That(await GetTitle(query), Is.EqualTo("After expiry"));
        rooms.Verify(r => r.SearchAsync(It.IsAny<SearchRoomsQuery>(), It.IsAny<CancellationToken>()), Times.Exactly(4));
    }

    [Test]
    public async Task GetRoomsAsync_WhenSuccessful_ShouldReturnOkWithPagedResult()
    {
        var sampleDto = new RoomListingDto(
            "room-01",
            "Cozy Room",
            2000000,
            "VND",
            22.0,
            0.5,
            true,
            "123 Street",
            null,
            "campus-ictu",
            "private");

        _useCase.UnifiedResultToReturn = new UnifiedRoomSearchResult(
            new PagedResult<RoomListingDto>([sampleDto], 1, 20, 1),
            []);

        var query = new GetRoomsQuery { CampusId = "campus-ictu" };
        var actionResult = await _controller.GetRoomsAsync(query, CancellationToken.None);

        Assert.That(actionResult, Is.InstanceOf<OkObjectResult>());
        var okResult = (OkObjectResult)actionResult;
        Assert.That(okResult.Value, Is.InstanceOf<PagedResult<RoomListingDto>>());
        var pagedResult = (PagedResult<RoomListingDto>)okResult.Value!;
        Assert.Multiple(() =>
        {
            Assert.That(pagedResult.TotalCount, Is.EqualTo(1));
            Assert.That(pagedResult.Items[0].Title, Is.EqualTo("Cozy Room"));
            Assert.That(pagedResult.Items[0].RoomType, Is.EqualTo("private"));
        });
    }

    [Test]
    public async Task GetRoomsAsync_WhenValidationFails_ShouldReturnBadRequestProblemDetails()
    {
        _useCase.ExceptionToThrow = new ValidationException("CampusId", "Campus ID is required.");

        var query = new GetRoomsQuery { CampusId = string.Empty };
        var actionResult = await _controller.GetRoomsAsync(query, CancellationToken.None);

        Assert.That(actionResult, Is.InstanceOf<BadRequestObjectResult>());
        var badRequestResult = (BadRequestObjectResult)actionResult;
        Assert.That(badRequestResult.Value, Is.InstanceOf<ValidationProblemDetails>());
    }

    [Test]
    public async Task GetRoomsAsync_WhenSortByIsInvalid_ShouldReturnBadRequest()
    {
        _useCase.ExceptionToThrow = new ArgumentException("SortBy 'invalid' không hợp lệ.");

        var query = new GetRoomsQuery { CampusId = "campus-ictu", SortBy = "invalid" };
        var actionResult = await _controller.GetRoomsAsync(query, CancellationToken.None);

        Assert.That(actionResult, Is.InstanceOf<BadRequestObjectResult>());
        var badRequest = (BadRequestObjectResult)actionResult;
        var details = (ValidationProblemDetails)badRequest.Value!;
        Assert.That(details.Detail, Does.Contain("SortBy"));
    }

    [Test]
    public async Task GetRoomsAsync_WhenSortOrderIsInvalid_ShouldReturnBadRequest()
    {
        _useCase.ExceptionToThrow = new ArgumentException("SortOrder phải là 'asc' hoặc 'desc'.");

        var query = new GetRoomsQuery { CampusId = "campus-ictu", SortOrder = "descending" };
        var actionResult = await _controller.GetRoomsAsync(query, CancellationToken.None);

        Assert.That(actionResult, Is.InstanceOf<BadRequestObjectResult>());
        var badRequest = (BadRequestObjectResult)actionResult;
        var details = (ValidationProblemDetails)badRequest.Value!;
        Assert.That(details.Detail, Does.Contain("SortOrder"));
    }

    [Test]
    public async Task GetRoomsAsync_WhenCampusNotFound_ShouldReturnNotFoundProblemDetails()
    {
        _useCase.ExceptionToThrow = new CampusNotFoundException("unknown-campus");

        var query = new GetRoomsQuery { CampusId = "unknown-campus" };
        var actionResult = await _controller.GetRoomsAsync(query, CancellationToken.None);

        Assert.That(actionResult, Is.InstanceOf<NotFoundObjectResult>());
        var notFoundResult = (NotFoundObjectResult)actionResult;
        Assert.That(notFoundResult.Value, Is.InstanceOf<ProblemDetails>());
    }

    [Test]
    public async Task SpatialSearchAsync_WhenSuccessful_ShouldReturnOkWithPagedResult()
    {
        var spatialUseCase = new FakeSearchRoomsInPolygonUseCase();
        var sampleDto = new SpatialRoomSearchResultDto(
            "room-01",
            "Cozy Studio",
            2500000m,
            "VND",
            25.0,
            "Thai Nguyen",
            21.5855,
            105.8075,
            true,
            null,
            "campus-ictu");

        spatialUseCase.ResultToReturn = new PagedResult<SpatialRoomSearchResultDto>([sampleDto], 1, 10, 1);
        var controller = new RoomListingsController(_useCase, spatialUseCase);

        var request = new SpatialRoomSearchRequestDto
        {
            PolygonCoordinates = [new(21.585, 105.807), new(21.586, 105.807), new(21.585, 105.808)],
            PageIndex = 1,
            PageSize = 10
        };

        var actionResult = await controller.SpatialSearchAsync(request, CancellationToken.None);

        Assert.That(actionResult, Is.InstanceOf<OkObjectResult>());
        var okResult = (OkObjectResult)actionResult;
        Assert.That(okResult.Value, Is.InstanceOf<PagedResult<SpatialRoomSearchResultDto>>());
        var pagedResult = (PagedResult<SpatialRoomSearchResultDto>)okResult.Value!;
        Assert.That(pagedResult.TotalCount, Is.EqualTo(1));
        Assert.That(pagedResult.Items[0].Latitude, Is.EqualTo(21.5855));
    }

    [Test]
    public async Task SpatialSearchAsync_WhenValidationFails_ShouldReturnBadRequestProblemDetails()
    {
        var spatialUseCase = new FakeSearchRoomsInPolygonUseCase
        {
            ExceptionToThrow = new ValidationException("PolygonCoordinates", "A polygon must contain at least 3 vertices.")
        };
        var controller = new RoomListingsController(_useCase, spatialUseCase);

        var request = new SpatialRoomSearchRequestDto();
        var actionResult = await controller.SpatialSearchAsync(request, CancellationToken.None);

        Assert.That(actionResult, Is.InstanceOf<BadRequestObjectResult>());
        var badRequest = (BadRequestObjectResult)actionResult;
        Assert.That(badRequest.Value, Is.InstanceOf<ValidationProblemDetails>());
    }

    private sealed class FakeSearchRoomsInPolygonUseCase : ISearchRoomsInPolygonUseCase
    {
        public PagedResult<SpatialRoomSearchResultDto>? ResultToReturn { get; set; }
        public Exception? ExceptionToThrow { get; set; }

        public Task<PagedResult<SpatialRoomSearchResultDto>> ExecuteAsync(
            SpatialRoomSearchRequestDto request,
            CancellationToken cancellationToken = default)
        {
            if (ExceptionToThrow is not null)
            {
                throw ExceptionToThrow;
            }

            return Task.FromResult(ResultToReturn ?? new PagedResult<SpatialRoomSearchResultDto>([], 1, 10, 0));
        }
    }

    private sealed class FakeSearchRoomsUseCase : ISearchRoomsUseCase
    {
        public UnifiedRoomSearchResult? UnifiedResultToReturn { get; set; }
        public Exception? ExceptionToThrow { get; set; }

        public Task<SearchRoomsResult> ExecuteAsync(SearchRoomsQuery query, CancellationToken cancellationToken = default) =>
            throw new NotImplementedException();

        public Task<UnifiedRoomSearchResult> ExecuteUnifiedAsync(SearchRoomsQuery query, CancellationToken cancellationToken = default)
        {
            if (ExceptionToThrow is not null)
            {
                throw ExceptionToThrow;
            }

            return Task.FromResult(UnifiedResultToReturn ?? new UnifiedRoomSearchResult(
                new PagedResult<RoomListingDto>([], 1, 20, 0),
                []));
        }
    }
}
