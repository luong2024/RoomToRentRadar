using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using RoomToRentRadar.Api.Controllers;
using RoomToRentRadar.Api.Models;
using RoomToRentRadar.Api.Repositories;
using RoomToRentRadar.Api.Services;
using RoomToRentRadar.Api.Services.Reports;
using RoomToRentRadar.Shared.Dtos;
using Xunit;

namespace RoomToRentRadarUnitTests;

/// <summary>US12 / T12.1 — API báo cáo tin đăng và hàng đợi kiểm duyệt.</summary>
public class ListingReportServiceTests
{
    private const string ListingA = "room-report-a";
    private const string ListingB = "room-report-b";

    private readonly InMemoryListingReportRepository _reports = new();
    private readonly SteppingTimeProvider _clock = new(new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero));
    private readonly ListingReportService _service;

    public ListingReportServiceTests()
    {
        var listings = new InMemoryListingRepository(
        [
            new ListingDocument { Id = ListingA, Title = "Phòng gần ICTU", CampusId = CampusIds.Default },
            new ListingDocument { Id = ListingB, Title = "Phòng gần TNU", CampusId = "tnu-center" }
        ]);
        _service = new ListingReportService(listings, _reports, _clock);
    }

    [Fact]
    public async Task Create_ValidReport_EnqueuesOpenReportAndReturnsConfirmation()
    {
        var created = await _service.CreateAsync(ListingA, "user-1", Request("wrongprice", "  Giá thực tế 2tr  "));

        created.Should().NotBeNull();
        created!.ReportId.Should().NotBeNullOrWhiteSpace();
        created.Reason.Should().Be(ListingReportReasons.WrongPrice);
        created.Status.Should().Be(ListingReportStatus.Open);
        created.Message.Should().Be(ListingReportService.ConfirmationMessage);

        var stored = await _reports.GetAsync(ListingA, created.ReportId);
        stored!.Note.Should().Be("Giá thực tế 2tr");
        stored.ReporterId.Should().Be("user-1");
        stored.DocumentType.Should().Be(ListingReportDocument.Type);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Spam")]
    public async Task Create_InvalidReason_ThrowsValidation(string reason)
    {
        var act = () => _service.CreateAsync(ListingA, "user-1", Request(reason));

        (await act.Should().ThrowAsync<RequestValidationException>()).Which.Errors.Should().ContainKey("reason");
    }

    [Fact]
    public async Task Create_NoteTooLong_ThrowsValidation()
    {
        var act = () => _service.CreateAsync(ListingA, "user-1", Request(ListingReportReasons.FakePhoto, new string('x', 501)));

        (await act.Should().ThrowAsync<RequestValidationException>()).Which.Errors.Should().ContainKey("note");
    }

    [Fact]
    public async Task Create_UnknownListing_ReturnsNull()
    {
        (await _service.CreateAsync("room-missing", "user-1", Request(ListingReportReasons.RentedOut))).Should().BeNull();
    }

    [Theory]
    [InlineData(ListingModerationStatus.PendingReview, ListingAvailabilityStatus.PendingReview)]
    [InlineData(ListingModerationStatus.Rejected, ListingAvailabilityStatus.Rejected)]
    [InlineData(ListingModerationStatus.Approved, ListingAvailabilityStatus.Archived)]
    public async Task Create_NonPublicListing_ReturnsNullAndStoresNothing(string moderationStatus, string status)
    {
        var reports = new InMemoryListingReportRepository();
        var service = new ListingReportService(
            new InMemoryListingRepository([new ListingDocument { Id = "room-hidden", ModerationStatus = moderationStatus, Status = status }]),
            reports,
            _clock);

        (await service.CreateAsync("room-hidden", "user-1", Request(ListingReportReasons.FakePhoto))).Should().BeNull();
        (await reports.GetAllAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task Create_SameUserWhileOpen_ThrowsConflict_ButAnonymousAllowed()
    {
        await _service.CreateAsync(ListingA, "user-1", Request(ListingReportReasons.FakePhoto));

        var duplicate = () => _service.CreateAsync(ListingA, "USER-1", Request(ListingReportReasons.WrongPrice));
        await duplicate.Should().ThrowAsync<ListingReportConflictException>();

        await _service.CreateAsync(ListingA, null, Request(ListingReportReasons.FakePhoto));
        await _service.CreateAsync(ListingA, " ", Request(ListingReportReasons.FakePhoto));
        (await _reports.GetByListingIdAsync(ListingA)).Should().HaveCount(3);
    }

    [Fact]
    public async Task GetQueue_DefaultsToOpen_NewestFirst_WithListingInfoAndCounts()
    {
        await _service.CreateAsync(ListingA, "user-1", Request(ListingReportReasons.FakePhoto));
        await _service.CreateAsync(ListingB, "user-1", Request(ListingReportReasons.RentedOut));
        await _service.CreateAsync(ListingA, "user-2", Request(ListingReportReasons.WrongPrice));

        var queue = await _service.GetQueueAsync(null, null);

        queue.StatusFilter.Should().Be(ListingReportStatus.Open);
        queue.TotalCount.Should().Be(3);
        queue.OpenCount.Should().Be(3);
        queue.Items.Select(i => i.Reason).Should().Equal(
            ListingReportReasons.WrongPrice, ListingReportReasons.RentedOut, ListingReportReasons.FakePhoto);
        queue.Items[0].ListingTitle.Should().Be("Phòng gần ICTU");
        queue.Items[0].OpenReportsForListing.Should().Be(2);
        queue.Items[1].CampusId.Should().Be("tnu-center");
        queue.Items[1].OpenReportsForListing.Should().Be(1);
    }

    [Fact]
    public async Task GetQueue_FiltersByReason()
    {
        await _service.CreateAsync(ListingA, "user-1", Request(ListingReportReasons.FakePhoto));
        await _service.CreateAsync(ListingB, "user-1", Request(ListingReportReasons.RentedOut));

        var queue = await _service.GetQueueAsync("open", "rentedout");

        queue.ReasonFilter.Should().Be(ListingReportReasons.RentedOut);
        queue.Items.Should().ContainSingle().Which.ListingId.Should().Be(ListingB);
    }

    [Fact]
    public async Task GetQueue_InvalidFilter_ThrowsValidation()
    {
        var act = () => _service.GetQueueAsync("Closed", null);

        (await act.Should().ThrowAsync<RequestValidationException>()).Which.Errors.Should().ContainKey("status");
    }

    [Fact]
    public async Task Resolve_OpenReport_ClosesItAndRemovesFromOpenQueue()
    {
        var created = await _service.CreateAsync(ListingA, "user-1", Request(ListingReportReasons.FakePhoto));

        var resolved = await _service.ResolveAsync(
            ListingA, created!.ReportId, "mod-1",
            new ResolveListingReportRequest { Status = "resolved", Note = "Đã yêu cầu chủ trọ thay ảnh" });

        resolved!.Status.Should().Be(ListingReportStatus.Resolved);
        resolved.ResolvedBy.Should().Be("mod-1");
        resolved.ResolutionNote.Should().Be("Đã yêu cầu chủ trọ thay ảnh");
        resolved.ResolvedAt.Should().NotBeNull();
        resolved.OpenReportsForListing.Should().Be(0);

        (await _service.GetQueueAsync(null, null)).Items.Should().BeEmpty();
        (await _service.GetQueueAsync(ListingReportStatus.Resolved, null)).Items.Should().ContainSingle();
    }

    [Fact]
    public async Task Resolve_AlreadyClosed_ThrowsConflict()
    {
        var created = await _service.CreateAsync(ListingA, "user-1", Request(ListingReportReasons.FakePhoto));
        await _service.ResolveAsync(ListingA, created!.ReportId, "mod-1", new ResolveListingReportRequest { Status = "Dismissed" });

        var again = () => _service.ResolveAsync(ListingA, created.ReportId, "mod-2", new ResolveListingReportRequest { Status = "Resolved" });

        await again.Should().ThrowAsync<ListingReportConflictException>();
    }

    [Theory]
    [InlineData("Open")]
    [InlineData("Done")]
    public async Task Resolve_InvalidStatus_ThrowsValidation(string status)
    {
        var act = () => _service.ResolveAsync(ListingA, "any", "mod-1", new ResolveListingReportRequest { Status = status });

        (await act.Should().ThrowAsync<RequestValidationException>()).Which.Errors.Should().ContainKey("status");
    }

    [Fact]
    public async Task Resolve_UnknownReport_ReturnsNull()
    {
        (await _service.ResolveAsync(ListingA, "missing", "mod-1", new ResolveListingReportRequest { Status = "Resolved" }))
            .Should().BeNull();
    }

    private static CreateListingReportRequest Request(string reason, string? note = null) => new() { Reason = reason, Note = note };

    /// <summary>Mỗi lần đọc giờ tăng 1 phút để thứ tự "mới nhất trước" ổn định.</summary>
    private sealed class SteppingTimeProvider(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public override DateTimeOffset GetUtcNow() => _now = _now.AddMinutes(1);
    }
}

/// <summary>US12 / T12.1 — POST báo cáo qua controller: 201 / 404 / 409 và không nhầm DevAuth fallback là một người dùng.</summary>
public class ListingReportsControllerTests
{
    private const string ListingId = "room-report-api";

    private readonly ListingReportService _service = new(
        new InMemoryListingRepository(
        [
            new ListingDocument { Id = ListingId, Title = "Phòng test" },
            new ListingDocument { Id = "room-pending", ModerationStatus = ListingModerationStatus.PendingReview }
        ]),
        new InMemoryListingReportRepository(),
        TimeProvider.System);

    [Fact]
    public async Task AnonymousRequestsInDevelopment_AreNotTreatedAsDuplicates()
    {
        var first = await Post(headerUserId: null);
        var second = await Post(headerUserId: null);

        first.Should().BeOfType<CreatedResult>();
        second.Should().BeOfType<CreatedResult>();
        ((ListingReportCreatedResponse)((CreatedResult)second).Value!).ReportId.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task SameExplicitUserTwice_Returns409()
    {
        (await Post("user-42")).Should().BeOfType<CreatedResult>();

        var duplicate = await Post("user-42");

        duplicate.Should().BeOfType<ObjectResult>().Which.StatusCode.Should().Be(StatusCodes.Status409Conflict);
    }

    [Theory]
    [InlineData("room-missing")]
    [InlineData("room-pending")]
    public async Task UnknownOrNonPublicListing_Returns404(string listingId)
    {
        var result = await Post("user-1", listingId);

        result.Should().BeOfType<ObjectResult>().Which.StatusCode.Should().Be(StatusCodes.Status404NotFound);
    }

    private async Task<ActionResult?> Post(string? headerUserId, string listingId = ListingId)
    {
        var services = new ServiceCollection()
            .AddLogging()
            .AddSingleton<IWebHostEnvironment>(new DevelopmentEnvironment())
            .AddSingleton<IConfiguration>(new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["DevAuth:FallbackUserId"] = "usr-dev-01" })
                .Build());
        services.AddControllers();

        var httpContext = new DefaultHttpContext { RequestServices = services.BuildServiceProvider() };
        if (headerUserId is not null)
        {
            httpContext.Request.Headers[ControllerIdentityHelper.UserIdHeader] = headerUserId;
        }

        var controller = new ListingReportsController(_service)
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext }
        };

        var response = await controller.Create(
            listingId,
            new CreateListingReportRequest { Reason = ListingReportReasons.FakePhoto },
            CancellationToken.None);
        return response.Result;
    }

    private sealed class DevelopmentEnvironment : IWebHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "RoomToRentRadar.Api";
        public string WebRootPath { get; set; } = string.Empty;
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string ContentRootPath { get; set; } = string.Empty;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
