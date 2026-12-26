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

    [Test]
    public async Task GetRoomByIdAsync_WhenDetailUseCaseNotConfigured_Returns501NotImplemented()
    {
        var controller = new RoomListingsController(_useCase);

        var result = await controller.GetRoomByIdAsync("room-01", CancellationToken.None);

        Assert.That(result, Is.InstanceOf<ObjectResult>());
        var objectResult = (ObjectResult)result;
        Assert.That(objectResult.StatusCode, Is.EqualTo(Microsoft.AspNetCore.Http.StatusCodes.Status501NotImplemented));
    }

    [Test]
    public async Task GetRoomByIdAsync_PassesAuthenticatedStateAndReturnsDetails()
    {
        var mockDetailsUseCase = new Mock<IGetRoomDetailsUseCase>();
        mockDetailsUseCase
            .Setup(u => u.ExecuteAsync("room-v1", true, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RoomDetailsDto
            {
                Id = "room-v1",
                AvailableRoomCount = 2,
                AvailableFrom = "2027-01-01",
                LandlordPhone = "0912345678"
            });

        var controller = new RoomListingsController(_useCase)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext
                {
                    User = new System.Security.Claims.ClaimsPrincipal(
                        new System.Security.Claims.ClaimsIdentity(
                            [new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.NameIdentifier, Guid.NewGuid().ToString())],
                            "Bearer"))
                }
            }
        };

        var actionResult = await controller.GetRoomByIdAsync("room-v1", CancellationToken.None, mockDetailsUseCase.Object);

        Assert.That(actionResult, Is.InstanceOf<OkObjectResult>());
        var dto = (RoomDetailsDto)((OkObjectResult)actionResult).Value!;
        Assert.Multiple(() =>
        {
            Assert.That(dto.Id, Is.EqualTo("room-v1"));
            Assert.That(dto.AvailableRoomCount, Is.EqualTo(2));
            Assert.That(dto.AvailableFrom, Is.EqualTo("2027-01-01"));
            Assert.That(dto.LandlordPhone, Is.EqualTo("0912345678"));
        });
        mockDetailsUseCase.Verify(u => u.ExecuteAsync("room-v1", true, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task GetRoomByIdAsync_WhenNotFoundOrInvalidId_ReturnsMatchingProblemDetails()
    {
        var mockDetailsUseCase = new Mock<IGetRoomDetailsUseCase>();
        mockDetailsUseCase
            .Setup(u => u.ExecuteAsync("missing", false, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new NotFoundException("Room not found."));
        mockDetailsUseCase
            .Setup(u => u.ExecuteAsync(" ", false, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ArgumentException("Room ID is required.", "roomId"));

        var controller = new RoomListingsController(_useCase)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext()
            }
        };

        var notFoundResult = await controller.GetRoomByIdAsync("missing", CancellationToken.None, mockDetailsUseCase.Object);
        var badRequestResult = await controller.GetRoomByIdAsync(" ", CancellationToken.None, mockDetailsUseCase.Object);

        Assert.Multiple(() =>
        {
            Assert.That(notFoundResult, Is.InstanceOf<NotFoundObjectResult>());
            Assert.That(badRequestResult, Is.InstanceOf<BadRequestObjectResult>());
        });
    }

    [Test]
    public async Task GetRoomByIdAsync_WhenAuthorizationHeaderIsInvalidOrExpired_Returns401UnauthorizedWithoutCallingUseCase()
    {
        var mockDetailsUseCase = new Mock<IGetRoomDetailsUseCase>();
        var httpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext
        {
            User = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity())
        };
        httpContext.Request.Headers.Authorization = "Bearer expired.or.invalid.token";

        var controller = new RoomListingsController(_useCase)
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext }
        };

        var actionResult = await controller.GetRoomByIdAsync("room-v1", CancellationToken.None, mockDetailsUseCase.Object);

        Assert.That(actionResult, Is.InstanceOf<UnauthorizedObjectResult>());
        var problem = (ProblemDetails)((UnauthorizedObjectResult)actionResult).Value!;
        Assert.That(problem.Status, Is.EqualTo(Microsoft.AspNetCore.Http.StatusCodes.Status401Unauthorized));
        mockDetailsUseCase.Verify(
            u => u.ExecuteAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()),
            Times.Never);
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
