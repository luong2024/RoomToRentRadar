using NSubstitute;
using RoomToRentRadar.Application.Assistant;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Admin;
using RoomToRentRadar.Ports.Contracts.Requests.Landlord;
using RoomToRentRadar.Ports.Contracts.Requests.Listings;
using RoomToRentRadar.Ports.Contracts.Requests.Reports;
using RoomToRentRadar.Ports.Contracts.Responses.Admin;
using RoomToRentRadar.Ports.Contracts.Responses.Listings;
using RoomToRentRadar.Ports.Contracts.Responses.Reports;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Ports.Inbound.UseCases.Admin;
using RoomToRentRadar.Ports.Inbound.UseCases.Landlord;
using RoomToRentRadar.Ports.Inbound.UseCases.Reports;
using RoomToRentRadar.Ports.Inbound.UseCases.Rooms;
using RoomToRentRadar.Ports.Outbound.ExternalServices;

namespace RoomToRentRadarUnitTests.Application.Assistant;

[TestFixture]
public sealed class AiToolExecutorTests
{
    private static readonly DateTime BaseUtc = new(2026, 12, 16, 12, 0, 0, DateTimeKind.Utc);

    private ISearchRoomsUseCase _searchRooms = null!;
    private IGetRoomDetailUseCase _getRoomDetail = null!;
    private ICompareRoomsUseCase _compareRooms = null!;
    private IListMyListingsUseCase _listMyListings = null!;
    private IGetMyListingUseCase _getMyListing = null!;
    private IMarkListingAvailableUseCase _markAvailable = null!;
    private IMarkListingRentedUseCase _markRented = null!;
    private IUnpublishListingUseCase _unpublishListing = null!;
    private IRepublishListingUseCase _republishListing = null!;
    private IGetAdminDashboardSummaryUseCase _getAdminDashboard = null!;
    private IListPendingLandlordsUseCase _listPendingLandlords = null!;
    private IListReportsUseCase _listReports = null!;
    private IClock _clock = null!;
    private AiToolExecutor _sut = null!;

    [SetUp]
    public void SetUp()
    {
        _searchRooms = Substitute.For<ISearchRoomsUseCase>();
        _getRoomDetail = Substitute.For<IGetRoomDetailUseCase>();
        _compareRooms = Substitute.For<ICompareRoomsUseCase>();
        _listMyListings = Substitute.For<IListMyListingsUseCase>();
        _getMyListing = Substitute.For<IGetMyListingUseCase>();
        _markAvailable = Substitute.For<IMarkListingAvailableUseCase>();
        _markRented = Substitute.For<IMarkListingRentedUseCase>();
        _unpublishListing = Substitute.For<IUnpublishListingUseCase>();
        _republishListing = Substitute.For<IRepublishListingUseCase>();
        _getAdminDashboard = Substitute.For<IGetAdminDashboardSummaryUseCase>();
        _listPendingLandlords = Substitute.For<IListPendingLandlordsUseCase>();
        _listReports = Substitute.For<IListReportsUseCase>();
        _clock = Substitute.For<IClock>();
        _clock.UtcNow.Returns(BaseUtc);

        _sut = new AiToolExecutor(
            new AiToolRegistry(),
            _searchRooms,
            _getRoomDetail,
            _compareRooms,
            _listMyListings,
            _getMyListing,
            _markAvailable,
            _markRented,
            _unpublishListing,
            _republishListing,
            _getAdminDashboard,
            _listPendingLandlords,
            _listReports,
            _clock);
    }

    // ------------------------------------------------------------------ AC4: Admin tools

    [Test]
    public async Task ExecuteAsync_AdminDashboardSummary_ReturnsUntrustedWrappedSummary()
    {
        // US17 AC4: Admin summarizes pending landlords and open reports via real use case
        var summary = new AdminDashboardSummaryDto(
            new AdminUsersByRoleCountDto(TotalStudents: 40, TotalLandlords: 12, TotalAdmins: 2, TotalUsers: 54),
            PendingLandlordsCount: 3,
            new AdminListingsSummaryCountDto(ActiveCount: 25, SuspendedCount: 1, LowRatedFlaggedCount: 2),
            OpenReportsCount: 4,
            GeneratedAtUtc: BaseUtc);
        _getAdminDashboard.ExecuteAsync(Arg.Any<CancellationToken>()).Returns(summary);

        var ctx = new AiExecutionContext("adm-1", AssistantEffectiveRole.Admin, false, "vi");
        var result = await _sut.ExecuteAsync(ctx, new AiToolCallRequest("c1", AiToolNames.GetAdminDashboardSummary, "{}"), "conv-adm");

        Assert.That(result.ClientAction, Is.Null);
        Assert.That(result.ProposedPendingAction, Is.Null);
        Assert.That(result.ToolOutputJson, Does.Contain("UNTRUSTED_DATA_ONLY"));
        Assert.That(result.ToolOutputJson, Does.Contain("\"pendingLandlordsCount\":3"));
        Assert.That(result.ToolOutputJson, Does.Contain("\"openReportsCount\":4"));
    }

    [Test]
    public async Task ExecuteAsync_AdminListPendingLandlords_ClampsPageSizeAndProjectsSummary()
    {
        // US17 AC4 / BR-AI-06: pageSize clamped to MaxItemsPerToolResult (8)
        ListPendingLandlordsQuery? captured = null;
        _listPendingLandlords
            .ExecuteAsync(Arg.Do<ListPendingLandlordsQuery>(q => captured = q), Arg.Any<CancellationToken>())
            .Returns(new PagedResult<PendingLandlordDto>(
                [new PendingLandlordDto("ll-9", "Nguyễn Văn A", "lla@example.com", "0900000001", BaseUtc)],
                TotalCount: 1,
                PageNumber: 1,
                PageSize: 8));

        var ctx = new AiExecutionContext("adm-1", AssistantEffectiveRole.Admin, false, "vi");
        var result = await _sut.ExecuteAsync(
            ctx,
            new AiToolCallRequest("c1", AiToolNames.ListPendingLandlords, "{\"pageSize\":50}"),
            "conv-adm");

        Assert.That(captured, Is.Not.Null);
        Assert.That(captured!.PageNumber, Is.EqualTo(1));
        Assert.That(captured.PageSize, Is.EqualTo(AiToolOutputSanitizer.MaxItemsPerToolResult));
        Assert.That(result.ToolOutputJson, Does.Contain("ll-9"));
        Assert.That(result.ToolOutputJson, Does.Contain("lla@example.com"));
    }

    [Test]
    public async Task ExecuteAsync_AdminListOpenReports_FiltersOpenReportsAndClampsPageSize()
    {
        // US17 AC4 / BR-AI-06: always queries Status=Open and clamps pageSize to [1..8]
        ListReportsQuery? captured = null;
        _listReports
            .ExecuteAsync(Arg.Do<ListReportsQuery>(q => captured = q), Arg.Any<CancellationToken>())
            .Returns(new PagedResult<ReportDto>(
                [
                    new ReportDto(
                        Id: "rpt-1",
                        RoomId: "room-1",
                        RoomTitle: "Phòng nghi lừa đảo",
                        RoomStatus: ListingStatus.Available,
                        ReporterId: "stu-1",
                        ReporterName: "Sinh viên A",
                        Reason: ReportReason.Scam,
                        Note: "Giá ảo",
                        Status: ReportStatus.Open,
                        IsHighPriority: true,
                        CreatedAtUtc: BaseUtc,
                        ResolvedAtUtc: null,
                        ResolutionNote: null,
                        TargetType: ReportTargetType.Listing)
                ],
                TotalCount: 1,
                PageNumber: 1,
                PageSize: 8));

        var ctx = new AiExecutionContext("adm-1", AssistantEffectiveRole.Admin, false, "en");
        var result = await _sut.ExecuteAsync(
            ctx,
            new AiToolCallRequest("c1", AiToolNames.ListOpenReports, "{\"targetType\":\"Listing\",\"pageSize\":99}"),
            "conv-adm");

        Assert.That(captured, Is.Not.Null);
        Assert.That(captured!.Status, Is.EqualTo("Open"));
        Assert.That(captured.TargetType, Is.EqualTo("Listing"));
        Assert.That(captured.PageSize, Is.EqualTo(AiToolOutputSanitizer.MaxItemsPerToolResult));
        Assert.That(result.ToolOutputJson, Does.Contain("rpt-1"));
        Assert.That(result.ToolOutputJson, Does.Not.Contain("stu-1"));
    }

    [TestCase("{\"screen\":\"moderation_users\"}", "moderation", "tab", "users")]
    [TestCase("{\"screen\":\"moderation_reports\"}", "moderation", "tab", "reports")]
    [TestCase("{\"screen\":\"admin_report\",\"reportId\":\"rpt-42\"}", "admin/report", "reportId", "rpt-42")]
    [TestCase("{\"screen\":\"admin_user\",\"userId\":\"usr-77\"}", "admin/user", "userId", "usr-77")]
    public async Task ExecuteAsync_AdminNavigateScreen_ValidTargets_EmitsExpectedRoutePayload(
        string argsJson,
        string expectedRoute,
        string expectedKey,
        string expectedValue)
    {
        // US17 AC4: Admin navigates directly to moderation queues / report detail / user detail
        var ctx = new AiExecutionContext("adm-1", AssistantEffectiveRole.Admin, false, "en");
        var result = await _sut.ExecuteAsync(
            ctx,
            new AiToolCallRequest("c1", AiToolNames.NavigateAdminScreen, argsJson),
            "conv-adm");

        Assert.That(result.ClientAction, Is.Not.Null);
        Assert.That(result.ClientAction!.Type, Is.EqualTo(AiClientActionTypes.Navigate));
        Assert.That(result.ClientAction.Payload["route"], Is.EqualTo(expectedRoute));
        Assert.That(result.ClientAction.Payload[expectedKey], Is.EqualTo(expectedValue));
    }

    [TestCase("{\"screen\":\"admin_report\"}")]
    [TestCase("{\"screen\":\"admin_user\"}")]
    [TestCase("{\"screen\":\"unknown_screen\"}")]
    public async Task ExecuteAsync_AdminNavigateScreen_MissingRequiredIdsOrInvalidScreen_ThrowsDomainValidationException(
        string argsJson)
    {
        var ctx = new AiExecutionContext("adm-1", AssistantEffectiveRole.Admin, false, "en");

        Assert.ThrowsAsync<DomainValidationException>(async () =>
            await _sut.ExecuteAsync(ctx, new AiToolCallRequest("c1", AiToolNames.NavigateAdminScreen, argsJson), "conv-adm"));
    }

    // ------------------------------------------------------------------ AC3 & BR-AI-03: Landlord tools

    [Test]
    public async Task ExecuteAsync_LandlordListMyListings_ScopesToOwnerAndWhitelistsStatus()
    {
        // US17 AC3 / BR-AI-03: always scope by authenticated landlordId
        ListMyListingsRequest? captured = null;
        _listMyListings
            .ExecuteAsync(Arg.Do<ListMyListingsRequest>(r => captured = r), Arg.Any<CancellationToken>())
            .Returns(new PagedMyListings(
                [new MyListingSummaryDto("r-1", "Phòng A", ListingStatus.Available, null, false, true, null, 1800000, BaseUtc, BaseUtc)],
                TotalCount: 1,
                PageNumber: 1,
                PageSize: 8,
                CountsByStatus: new Dictionary<ListingStatus, int> { [ListingStatus.Available] = 1 }));

        var ctx = new AiExecutionContext("ll-1", AssistantEffectiveRole.Landlord, true, "vi");
        var result = await _sut.ExecuteAsync(
            ctx,
            new AiToolCallRequest("c1", AiToolNames.ListMyListings, "{\"status\":\"Available\"}"),
            "conv-ll");

        Assert.That(captured, Is.Not.Null);
        Assert.That(captured!.LandlordId, Is.EqualTo("ll-1"));
        Assert.That(captured.Status, Is.EqualTo(ListingStatus.Available));
        Assert.That(result.ToolOutputJson, Does.Contain("r-1"));
    }

    [Test]
    public async Task ExecuteAsync_LandlordGetMyListing_ScopesToOwnerAndProjectsDetail()
    {
        // US17 AC3 / BR-AI-03: anti-IDOR owner-scoped lookup
        _getMyListing.ExecuteAsync("ll-1", "r-5", Arg.Any<CancellationToken>())
            .Returns(CreateMyListing("r-5", "Phòng gần ICTU", ListingStatus.Rented, version: 3));

        var ctx = new AiExecutionContext("ll-1", AssistantEffectiveRole.Landlord, true, "vi");
        var result = await _sut.ExecuteAsync(
            ctx,
            new AiToolCallRequest("c1", AiToolNames.GetMyListing, "{\"roomId\":\"r-5\"}"),
            "conv-ll");

        await _getMyListing.Received(1).ExecuteAsync("ll-1", "r-5", Arg.Any<CancellationToken>());
        Assert.That(result.ToolOutputJson, Does.Contain("\"version\":3"));
        Assert.That(result.ToolOutputJson, Does.Contain("\"status\":\"Rented\""));
    }

    [Test]
    public async Task ExecuteAsync_LandlordNavigateMyListings_EmitsMyListingsRoute()
    {
        var ctx = new AiExecutionContext("ll-1", AssistantEffectiveRole.Landlord, true, "vi");
        var result = await _sut.ExecuteAsync(
            ctx,
            new AiToolCallRequest("c1", AiToolNames.NavigateMyListings, "{}"),
            "conv-ll");

        Assert.That(result.ClientAction, Is.Not.Null);
        Assert.That(result.ClientAction!.Type, Is.EqualTo(AiClientActionTypes.Navigate));
        Assert.That(result.ClientAction.Payload["route"], Is.EqualTo("my-listings"));
    }

    [Test]
    public async Task ExecuteAsync_LandlordDraftListingInfo_ValidPayload_EmitsOpenListingDraft()
    {
        // US17 AC3: draft_listing_info returns structured client action without mutating DB
        var ctx = new AiExecutionContext("ll-1", AssistantEffectiveRole.Landlord, true, "vi");
        var args = """
            {
              "title": "Phòng trọ mới xây gần ICTU",
              "description": "Có điều hòa, wifi, để xe miễn phí.",
              "monthlyRentVnd": 1900000,
              "depositVnd": 1900000,
              "areaM2": 22.5,
              "roomType": "BoardingRoom"
            }
            """;

        var result = await _sut.ExecuteAsync(
            ctx,
            new AiToolCallRequest("c1", AiToolNames.DraftListingInfo, args),
            "conv-ll");

        Assert.That(result.ProposedPendingAction, Is.Null);
        Assert.That(result.ClientAction, Is.Not.Null);
        Assert.That(result.ClientAction!.Type, Is.EqualTo(AiClientActionTypes.OpenListingDraft));
        Assert.That(result.ClientAction.Payload["title"], Is.EqualTo("Phòng trọ mới xây gần ICTU"));
        Assert.That(result.ClientAction.Payload["monthlyRentVnd"], Is.EqualTo(1900000L));
        Assert.That(result.ClientAction.Payload["areaM2"], Is.EqualTo(22.5d));
    }

    [Test]
    public async Task ExecuteAsync_LandlordDraftListingInfo_MissingRequiredFields_ThrowsDomainValidationException()
    {
        var ctx = new AiExecutionContext("ll-1", AssistantEffectiveRole.Landlord, true, "vi");

        Assert.ThrowsAsync<DomainValidationException>(async () =>
            await _sut.ExecuteAsync(
                ctx,
                new AiToolCallRequest("c1", AiToolNames.DraftListingInfo, "{\"title\":\"Chỉ có tiêu đề\"}"),
                "conv-ll"));
    }

    [Test]
    public async Task ExecuteAsync_LandlordDraftHouseRules_EmitsOpenHouseRulesDraft()
    {
        // US17 AC3: draft_house_rules pre-fills HouseRulesEditorPage
        var ctx = new AiExecutionContext("ll-1", AssistantEffectiveRole.Landlord, true, "vi");
        var args = """
            {
              "roomId": "r-1",
              "quietHours": "22:00 - 06:00",
              "curfew": "23:00",
              "guestPolicy": "DaytimeOnly",
              "cookingPolicy": "ElectricOnly",
              "otherRules": "Giữ vệ sinh hành lang chung."
            }
            """;

        var result = await _sut.ExecuteAsync(
            ctx,
            new AiToolCallRequest("c1", AiToolNames.DraftHouseRules, args),
            "conv-ll");

        Assert.That(result.ClientAction, Is.Not.Null);
        Assert.That(result.ClientAction!.Type, Is.EqualTo(AiClientActionTypes.OpenHouseRulesDraft));
        Assert.That(result.ClientAction.Payload["roomId"], Is.EqualTo("r-1"));
        Assert.That(result.ClientAction.Payload["guestPolicy"], Is.EqualTo("DaytimeOnly"));
        Assert.That(result.ClientAction.Payload["cookingPolicy"], Is.EqualTo("ElectricOnly"));
    }

    [Test]
    public async Task ExecuteAsync_UnverifiedLandlordChangeStatusToAvailable_ThrowsLandlordNotApprovedException()
    {
        // BR-AI-03: unverified landlords cannot invoke Available transitions (403 LANDLORD_NOT_APPROVED)
        var ctx = new AiExecutionContext("ll-unverified", AssistantEffectiveRole.Landlord, IsVerifiedLandlord: false, "vi");

        Assert.ThrowsAsync<LandlordNotApprovedException>(async () =>
            await _sut.ExecuteAsync(
                ctx,
                new AiToolCallRequest("c1", AiToolNames.ChangeListingStatus, "{\"roomId\":\"r-1\",\"targetStatus\":\"Available\"}"),
                "conv-ll"));

        await _getMyListing.DidNotReceive().ExecuteAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    // ------------------------------------------------------------------ AC2: Student compare & navigation

    [Test]
    public async Task ExecuteAsync_StudentCompareRooms_ValidTwoRooms_CallsUseCaseAndWrapsResult()
    {
        // US17 AC2: compare_rooms invokes ICompareRoomsUseCase with 2-3 roomIds
        _compareRooms.ExecuteAsync(
                Arg.Is<IReadOnlyList<string>>(ids => ids.Count == 2 && ids[0] == "r-1" && ids[1] == "r-2"),
                "campus-ictu",
                Arg.Any<CancellationToken>())
            .Returns(new ComparisonDto("campus-ictu", []));

        var ctx = new AiExecutionContext("stu-1", AssistantEffectiveRole.Student, false, "vi");
        var result = await _sut.ExecuteAsync(
            ctx,
            new AiToolCallRequest("c1", AiToolNames.CompareRooms, "{\"roomIds\":[\"r-1\",\"r-2\"],\"campusId\":\"campus-ictu\"}"),
            "conv-stu");

        await _compareRooms.Received(1).ExecuteAsync(
            Arg.Is<IReadOnlyList<string>>(ids => ids.Count == 2),
            "campus-ictu",
            Arg.Any<CancellationToken>());
        Assert.That(result.ToolOutputJson, Does.Contain("UNTRUSTED_DATA_ONLY"));
        Assert.That(result.ToolOutputJson, Does.Contain("campus-ictu"));
    }

    [TestCase("{\"roomIds\":[\"r-1\"]}")]
    [TestCase("{\"roomIds\":[\"r-1\",\"r-2\",\"r-3\",\"r-4\"]}")]
    public async Task ExecuteAsync_StudentCompareRooms_InvalidRoomCount_ThrowsDomainValidationException(string argsJson)
    {
        var ctx = new AiExecutionContext("stu-1", AssistantEffectiveRole.Student, false, "en");

        Assert.ThrowsAsync<DomainValidationException>(async () =>
            await _sut.ExecuteAsync(ctx, new AiToolCallRequest("c1", AiToolNames.CompareRooms, argsJson), "conv-stu"));
    }

    [TestCase("{\"screen\":\"map\"}", "map", null, null)]
    [TestCase("{\"screen\":\"saved\"}", "saved", null, null)]
    [TestCase("{\"screen\":\"room_detail\",\"roomId\":\"r-10\"}", "room/detail", "roomId", "r-10")]
    public async Task ExecuteAsync_StudentNavigateScreen_AuthenticatedTargets_EmitsNavigateActions(
        string argsJson,
        string expectedRoute,
        string? extraKey,
        string? extraValue)
    {
        // US17 AC2: authenticated Student can navigate to Map, Saved, Room Detail
        var ctx = new AiExecutionContext("stu-1", AssistantEffectiveRole.Student, false, "vi");
        var result = await _sut.ExecuteAsync(
            ctx,
            new AiToolCallRequest("c1", AiToolNames.NavigateStudentScreen, argsJson),
            "conv-stu");

        Assert.That(result.ClientAction, Is.Not.Null);
        Assert.That(result.ClientAction!.Type, Is.EqualTo(AiClientActionTypes.Navigate));
        Assert.That(result.ClientAction.Payload["route"], Is.EqualTo(expectedRoute));
        if (extraKey is not null)
        {
            Assert.That(result.ClientAction.Payload[extraKey], Is.EqualTo(extraValue));
        }
    }

    [Test]
    public async Task ExecuteAsync_StudentNavigateCompareWithRoomIds_EmitsCompareAction()
    {
        var ctx = new AiExecutionContext("stu-1", AssistantEffectiveRole.Student, false, "vi");
        var result = await _sut.ExecuteAsync(
            ctx,
            new AiToolCallRequest("c1", AiToolNames.NavigateStudentScreen, "{\"screen\":\"compare\",\"roomIds\":[\"r-1\",\"r-2\"]}"),
            "conv-stu");

        Assert.That(result.ClientAction, Is.Not.Null);
        Assert.That(result.ClientAction!.Type, Is.EqualTo(AiClientActionTypes.Navigate));
        Assert.That(result.ClientAction.Payload["route"], Is.EqualTo("compare"));
        Assert.That(result.ClientAction.Payload["roomIds"], Is.EqualTo(new[] { "r-1", "r-2" }));
    }

    [TestCase("{\"screen\":\"room_detail\"}")]
    [TestCase("{\"screen\":\"admin_report\"}")]
    public async Task ExecuteAsync_StudentNavigateScreen_MissingRoomIdOrInvalidScreen_ThrowsDomainValidationException(
        string argsJson)
    {
        var ctx = new AiExecutionContext("stu-1", AssistantEffectiveRole.Student, false, "en");

        Assert.ThrowsAsync<DomainValidationException>(async () =>
            await _sut.ExecuteAsync(ctx, new AiToolCallRequest("c1", AiToolNames.NavigateStudentScreen, argsJson), "conv-stu"));
    }

    private static MyListingDetailDto CreateMyListing(string id, string title, ListingStatus status, long version) =>
        new(
            id,
            status,
            null,
            false,
            true,
            false,
            version,
            new UpsertListingRequest(
                title, "Desc", RoomType.BoardingRoom, 1800000, 1800000, 20, 2, Furnishing.Basic, null,
                new AddressDto("123", "Quyet Thang", "Thai Nguyen"),
                new GeoPointDto(21.58, 105.80),
                null,
                [],
                [],
                [],
                null),
            [],
            null,
            BaseUtc,
            BaseUtc,
            BaseUtc);
}
