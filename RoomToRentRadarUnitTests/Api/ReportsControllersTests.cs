using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Api.Controllers;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Reports;
using RoomToRentRadar.Ports.Contracts.Responses.Reports;
using RoomToRentRadar.Ports.Inbound.UseCases.Reports;

namespace RoomToRentRadarUnitTests.Api;

[TestFixture]
public class ReportsControllersTests
{
    private static readonly DateTime Now = new(2026, 12, 8, 10, 0, 0, DateTimeKind.Utc);

    [Test]
    public async Task RoomReportsController_ReportRoom_ForwardsAuthenticatedUserAndReturns201()
    {
        var useCase = Substitute.For<IReportRoomUseCase>();
        var created = new ReportCreatedDto("rpt-1", ReportStatus.Open, Now);
        useCase.ExecuteAsync(Arg.Any<ReportRoomCommand>(), Arg.Any<CancellationToken>())
            .Returns(created);

        var controller = new RoomReportsController(useCase)
        {
            ControllerContext = CreateContext("student-42", "Student")
        };

        var request = new CreateReportRequest(ReportReason.Scam, "Suspicious");
        var actionResult = await controller.ReportRoom("room-7", request);

        var objectResult = actionResult.Result as ObjectResult;
        Assert.Multiple(() =>
        {
            Assert.That(objectResult, Is.Not.Null);
            Assert.That(objectResult!.StatusCode, Is.EqualTo(StatusCodes.Status201Created));
            Assert.That(objectResult.Value, Is.EqualTo(created));
        });

        await useCase.Received(1).ExecuteAsync(
            Arg.Is<ReportRoomCommand>(c =>
                c.ReporterUserId == "student-42" &&
                c.RoomId == "room-7" &&
                c.Request == request),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task AdminReportsController_ListReports_ForwardsQueryAndReturns200()
    {
        var listUseCase = Substitute.For<IListReportsUseCase>();
        var resolveUseCase = Substitute.For<IResolveReportUseCase>();
        var expected = new PagedResult<ReportDto>(Array.Empty<ReportDto>(), 0, 1, 50);
        listUseCase.ExecuteAsync(Arg.Any<ListReportsQuery>(), Arg.Any<CancellationToken>())
            .Returns(expected);

        var controller = new AdminReportsController(listUseCase, resolveUseCase)
        {
            ControllerContext = CreateContext("admin-1", "Admin")
        };

        var actionResult = await controller.ListReports("Open", targetType: "User", pageNumber: 1, pageSize: 50);

        var okResult = actionResult.Result as OkObjectResult;
        Assert.Multiple(() =>
        {
            Assert.That(okResult, Is.Not.Null);
            Assert.That(okResult!.StatusCode, Is.EqualTo(StatusCodes.Status200OK));
            Assert.That(okResult.Value, Is.EqualTo(expected));
        });

        await listUseCase.Received(1).ExecuteAsync(
            new ListReportsQuery("Open", 1, 50, "User"),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task AdminReportsController_ListReports_EmptyStatusQueryKey_ForwardsEmptyString()
    {
        var listUseCase = Substitute.For<IListReportsUseCase>();
        var resolveUseCase = Substitute.For<IResolveReportUseCase>();
        listUseCase.ExecuteAsync(Arg.Any<ListReportsQuery>(), Arg.Any<CancellationToken>())
            .Returns(new PagedResult<ReportDto>(Array.Empty<ReportDto>(), 0, 1, 20));

        var context = CreateContext("admin-1", "Admin");
        context.HttpContext.Request.QueryString = new QueryString("?status=");
        var controller = new AdminReportsController(listUseCase, resolveUseCase)
        {
            ControllerContext = context
        };

        await controller.ListReports(status: null, targetType: null, pageNumber: 1, pageSize: 20);

        await listUseCase.Received(1).ExecuteAsync(
            new ListReportsQuery(string.Empty, 1, 20, null),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task UserReportsController_ReportUser_ForwardsAuthenticatedUserAndReturns201()
    {
        var useCase = Substitute.For<IReportUserUseCase>();
        var created = new ReportCreatedDto("rpt-u1", ReportStatus.Open, Now);
        useCase.ExecuteAsync(Arg.Any<ReportUserCommand>(), Arg.Any<CancellationToken>())
            .Returns(created);

        var controller = new UserReportsController(useCase)
        {
            ControllerContext = CreateContext("student-42", "Student")
        };

        var request = new CreateReportRequest(ReportReason.Harassment, "Abusive chat");
        var actionResult = await controller.ReportUser("landlord-9", request);

        var objectResult = actionResult.Result as ObjectResult;
        Assert.Multiple(() =>
        {
            Assert.That(objectResult, Is.Not.Null);
            Assert.That(objectResult!.StatusCode, Is.EqualTo(StatusCodes.Status201Created));
            Assert.That(objectResult.Value, Is.EqualTo(created));
        });

        await useCase.Received(1).ExecuteAsync(
            Arg.Is<ReportUserCommand>(c =>
                c.ReporterUserId == "student-42" &&
                c.TargetUserId == "landlord-9" &&
                c.Request == request),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task MyReportsController_ListMyReports_ForwardsCallerAndEmptyQueryStrings()
    {
        var useCase = Substitute.For<IListMyReportsUseCase>();
        var expected = new PagedResult<MyReportDto>(Array.Empty<MyReportDto>(), 0, 1, 20);
        useCase.ExecuteAsync(Arg.Any<ListMyReportsQuery>(), Arg.Any<CancellationToken>())
            .Returns(expected);

        var context = CreateContext("student-42", "Student");
        context.HttpContext.Request.QueryString = new QueryString("?status=&targetType=");
        var controller = new MyReportsController(useCase)
        {
            ControllerContext = context
        };

        var actionResult = await controller.ListMyReports(status: null, targetType: null, pageNumber: 1, pageSize: 20);

        var okResult = actionResult.Result as OkObjectResult;
        Assert.Multiple(() =>
        {
            Assert.That(okResult, Is.Not.Null);
            Assert.That(okResult!.StatusCode, Is.EqualTo(StatusCodes.Status200OK));
            Assert.That(okResult.Value, Is.EqualTo(expected));
        });

        await useCase.Received(1).ExecuteAsync(
            new ListMyReportsQuery("student-42", string.Empty, string.Empty, 1, 20),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task AdminReportsController_ResolveReport_ForwardsAdminUserAndReturns200()
    {
        var listUseCase = Substitute.For<IListReportsUseCase>();
        var resolveUseCase = Substitute.For<IResolveReportUseCase>();
        var dto = new ReportDto(
            Id: "rpt-1",
            RoomId: "room-7",
            RoomTitle: "Room A",
            RoomStatus: ListingStatus.Suspended,
            ReporterId: "student-42",
            ReporterName: "Student 42",
            Reason: ReportReason.Scam,
            Note: "Scam",
            Status: ReportStatus.ActionTaken,
            IsHighPriority: false,
            CreatedAtUtc: Now.AddHours(-1),
            ResolvedAtUtc: Now,
            ResolutionNote: "Suspended listing.");

        resolveUseCase.ExecuteAsync(Arg.Any<ResolveReportCommand>(), Arg.Any<CancellationToken>())
            .Returns(dto);

        var controller = new AdminReportsController(listUseCase, resolveUseCase)
        {
            ControllerContext = CreateContext("admin-9", "Admin")
        };

        var request = new ResolveReportRequest(ReportResolution.ActionTaken, "Suspended listing.", SuspendListing: true);
        var actionResult = await controller.ResolveReport("rpt-1", request);

        var okResult = actionResult.Result as OkObjectResult;
        Assert.Multiple(() =>
        {
            Assert.That(okResult, Is.Not.Null);
            Assert.That(okResult!.StatusCode, Is.EqualTo(StatusCodes.Status200OK));
            Assert.That(okResult.Value, Is.EqualTo(dto));
        });

        await resolveUseCase.Received(1).ExecuteAsync(
            Arg.Is<ResolveReportCommand>(c =>
                c.AdminUserId == "admin-9" &&
                c.ReportId == "rpt-1" &&
                c.Request == request),
            Arg.Any<CancellationToken>());
    }

    private static ControllerContext CreateContext(string userId, string role)
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            new[]
            {
                new Claim("sub", userId),
                new Claim("role", role)
            },
            authenticationType: "Test"));

        return new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = principal }
        };
    }
}
