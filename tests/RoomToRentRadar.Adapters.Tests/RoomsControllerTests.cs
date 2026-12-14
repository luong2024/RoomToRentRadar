using RoomToRentRadar.Adapters.Inbound.WebApi.Contracts;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;
using RoomToRentRadar.Adapters.Inbound.WebApi.Controllers;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using Xunit;
using Assert = Xunit.Assert;

namespace RoomToRentRadar.Adapters.Tests;

public class RoomsControllerTests
{
    private readonly Mock<IGetRoomDetailsUseCase> _mockUseCase;
    private readonly Mock<ISearchRoomsUseCase> _mockSearchUseCase;
    private readonly Mock<IRoutingService> _mockRoutingService;
    private readonly RoomsController _controller;

    public RoomsControllerTests()
    {
        _mockUseCase = new Mock<IGetRoomDetailsUseCase>();
        _mockSearchUseCase = new Mock<ISearchRoomsUseCase>();
        _mockRoutingService = new Mock<IRoutingService>();
        _controller = new RoomsController(_mockUseCase.Object, _mockSearchUseCase.Object, _mockRoutingService.Object);
    }

    [Fact]
    public async Task GetById_Case1_Anonymous_ShouldHideLandlordPhone()
    {
        // Case 1: Anonymous (Không đăng nhập) -> isUserAuthenticated = false -> Số điện thoại bị ẩn.
        var httpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity())
        };
        _controller.ControllerContext = new ControllerContext { HttpContext = httpContext };

        _mockUseCase
            .Setup(u => u.ExecuteAsync("room-01", false, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RoomDetailsDto
            {
                Id = "room-01",
                LandlordPhone = "*** (Yêu cầu xác thực để xem)"
            });

        var result = await _controller.GetById("room-01", CancellationToken.None);

        var okResult = Assert.IsType<OkObjectResult>(result);
        var dto = Assert.IsType<RoomDetailsDto>(okResult.Value);
        Assert.Equal("*** (Yêu cầu xác thực để xem)", dto.LandlordPhone);
        _mockUseCase.Verify(u => u.ExecuteAsync("room-01", false, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task GetById_Case2_SignedInUserWithUnverifiedClaim_ShouldReturnLandlordPhone()
    {
        // Case 2: US02 AC4 - Signed-in user (kể cả khi claim IsVerified = false) -> isUserAuthenticated = true -> Trả về đúng số điện thoại.
        var identity = new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.Name, "testuser"),
            new Claim("IsVerified", "false")
        }, "TestAuth");

        var httpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(identity)
        };
        _controller.ControllerContext = new ControllerContext { HttpContext = httpContext };

        _mockUseCase
            .Setup(u => u.ExecuteAsync("room-01", true, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RoomDetailsDto
            {
                Id = "room-01",
                LandlordPhone = "0901234567"
            });

        var result = await _controller.GetById("room-01", CancellationToken.None);

        var okResult = Assert.IsType<OkObjectResult>(result);
        var dto = Assert.IsType<RoomDetailsDto>(okResult.Value);
        Assert.Equal("0901234567", dto.LandlordPhone);
        _mockUseCase.Verify(u => u.ExecuteAsync("room-01", true, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task GetById_Case3_AuthenticatedAndVerified_ShouldReturnCorrectLandlordPhone()
    {
        // Case 3: Authenticated and Verified -> isUserAuthenticated = true -> Trả về đúng số điện thoại.
        var identity = new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.Name, "verifieduser"),
            new Claim("IsVerified", "true")
        }, "TestAuth");

        var httpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(identity)
        };
        _controller.ControllerContext = new ControllerContext { HttpContext = httpContext };

        _mockUseCase
            .Setup(u => u.ExecuteAsync("room-01", true, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RoomDetailsDto
            {
                Id = "room-01",
                LandlordPhone = "0901234567"
            });

        var result = await _controller.GetById("room-01", CancellationToken.None);

        var okResult = Assert.IsType<OkObjectResult>(result);
        var dto = Assert.IsType<RoomDetailsDto>(okResult.Value);
        Assert.Equal("0901234567", dto.LandlordPhone);
        _mockUseCase.Verify(u => u.ExecuteAsync("room-01", true, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task GetById_WhenExpiredOrInvalidAuthorizationHeaderPresent_ShouldReturn401UnauthorizedWithoutCallingUseCase()
    {
        var httpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity())
        };
        httpContext.Request.Headers.Authorization = "Bearer expired.or.invalid.token";
        _controller.ControllerContext = new ControllerContext { HttpContext = httpContext };

        var result = await _controller.GetById("room-01", CancellationToken.None);

        var unauthorized = Assert.IsType<UnauthorizedObjectResult>(result);
        var problem = Assert.IsType<ProblemDetails>(unauthorized.Value);
        Assert.Equal(StatusCodes.Status401Unauthorized, problem.Status);
        _mockUseCase.Verify(
            u => u.ExecuteAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task GetById_WhenArgumentException_ShouldReturn400BadRequest()
    {
        _controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };
        _mockUseCase
            .Setup(u => u.ExecuteAsync(" ", false, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ArgumentException("Mã phòng không được để trống.", "roomId"));

        var result = await _controller.GetById(" ", CancellationToken.None);

        var badRequest = Assert.IsType<BadRequestObjectResult>(result);
        var problem = Assert.IsType<ProblemDetails>(badRequest.Value);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.Status);
    }

    [Fact]
    public async Task GetById_WhenNotFoundException_ShouldReturn404NotFound()
    {
        _controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };
        _mockUseCase
            .Setup(u => u.ExecuteAsync("missing", false, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new NotFoundException("Không tìm thấy phòng."));

        var result = await _controller.GetById("missing", CancellationToken.None);

        var notFound = Assert.IsType<NotFoundObjectResult>(result);
        var problem = Assert.IsType<ProblemDetails>(notFound.Value);
        Assert.Equal(StatusCodes.Status404NotFound, problem.Status);
    }

    [Fact]
    public async Task Search_WhenValidQuery_ShouldReturnOkWithAdaptedLegacyResult()
    {
        var query = new LegacyRoomSearchQuery { MinPrice = 1000000m, MaxPrice = 3000000m };
        var unifiedResult = new UnifiedRoomSearchResult(
            new PagedResult<RoomListingDto>(
                new List<RoomListingDto>
                {
                    new("room-01", "Phòng đẹp", 2000000m, "VND", 25, 1.5, true, "123 Street", "https://img.test/1.jpg", "", "Khép kín")
                },
                1, 10, 1),
            new List<string> { "MinPrice", "MaxPrice" });

        _mockSearchUseCase
            .Setup(u => u.ExecuteUnifiedAsync(query, It.IsAny<CancellationToken>()))
            .ReturnsAsync(unifiedResult);

#pragma warning disable CS0618 // Testing deprecated legacy endpoint backward compatibility
        var result = await _controller.Search(query, CancellationToken.None);
#pragma warning restore CS0618

        var okResult = Assert.IsType<OkObjectResult>(result);
        var searchResult = Assert.IsType<SearchRoomsResult>(okResult.Value);
        Assert.Equal(1, searchResult.TotalCount);
        Assert.Single(searchResult.Items);
        Assert.Equal(2000000m, searchResult.Items[0].Price);
        Assert.Equal(25, searchResult.Items[0].Area);
        Assert.Equal(1.5, searchResult.Items[0].DistanceInKm);
        _mockSearchUseCase.Verify(u => u.ExecuteUnifiedAsync(query, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Search_WhenArgumentException_ShouldReturnBadRequest()
    {
        var query = new LegacyRoomSearchQuery { MinPrice = 3000000m, MaxPrice = 1000000m };

        _mockSearchUseCase
            .Setup(u => u.ExecuteUnifiedAsync(query, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ArgumentException("MinPrice cannot be greater than MaxPrice."));

#pragma warning disable CS0618 // Testing deprecated legacy endpoint backward compatibility
        var result = await _controller.Search(query, CancellationToken.None);
#pragma warning restore CS0618

        var badRequestResult = Assert.IsType<BadRequestObjectResult>(result);
        var problem = Assert.IsType<ProblemDetails>(badRequestResult.Value);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.Status);
        Assert.Contains("MinPrice", problem.Detail);
    }

    [Fact]
    public async Task GetTravelTime_WhenDestinationIsValid_ShouldReturnRouteForStoredRoom()
    {
        var expectedRoute = new RouteResponse(
            2.5,
            6,
            [new RouteCoordinate(21.0285, 105.8542), new RouteCoordinate(21.0368, 105.8342)]);
        _mockRoutingService
            .Setup(service => service.GetRouteForRoomAsync("room-01", 21.0368, 105.8342, It.IsAny<CancellationToken>()))
            .ReturnsAsync(expectedRoute);

        var result = await _controller.GetTravelTime("room-01", 21.0368, 105.8342, CancellationToken.None);

        var okResult = Assert.IsType<OkObjectResult>(result);
        Assert.Same(expectedRoute, okResult.Value);
        _mockRoutingService.Verify(
            service => service.GetRouteForRoomAsync("room-01", 21.0368, 105.8342, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public void Search_ShouldBeMarkedObsoleteForLegacyDeprecation()
    {
        var method = typeof(RoomsController).GetMethod(nameof(RoomsController.Search));
        Assert.NotNull(method);
        var obsoleteAttr = method!.GetCustomAttributes(typeof(ObsoleteAttribute), inherit: false).FirstOrDefault() as ObsoleteAttribute;
        Assert.NotNull(obsoleteAttr);
        Assert.Contains("api/v1/rooms", obsoleteAttr!.Message);
    }
}
