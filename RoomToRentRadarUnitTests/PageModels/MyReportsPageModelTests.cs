using System.Globalization;
using System.Net;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.PageModels.Base;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Responses.Reports;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Navigation.Core;

namespace RoomToRentRadarUnitTests.PageModels;

/// <summary>
/// Unit tests for <see cref="MyReportsPageModel"/> (US18 AC3–AC4 / T18.3, UC-26, BR-RPT-07, US15).
/// </summary>
[TestFixture]
public class MyReportsPageModelTests
{
    private IReportGateway _gateway = null!;
    private INavigationService _navigation = null!;
    private ICampusSelectionService _campusSelection = null!;

    [SetUp]
    public void SetUp()
    {
        LocalizedStrings.Instance.SetCulture(CultureInfo.GetCultureInfo("en-US"));
        _gateway = Substitute.For<IReportGateway>();
        _navigation = Substitute.For<INavigationService>();
        _campusSelection = Substitute.For<ICampusSelectionService>();
        _campusSelection.SelectedCampusId.Returns("ICTU");
    }

    [TearDown]
    public void TearDown()
    {
        LocalizedStrings.Instance.SetCulture(CultureInfo.GetCultureInfo("en-US"));
    }

    private MyReportsPageModel BuildVm(ICampusSelectionService? campusSelection = null) =>
        new(_gateway, _navigation, campusSelection ?? _campusSelection);

    private static MyReportDto MakeReport(
        string id,
        ReportTargetType targetType = ReportTargetType.Listing,
        string targetId = "room-1",
        string targetSummary = "Sunny Studio near ICTU",
        ReportReason reason = ReportReason.Scam,
        string? note = "Looks suspicious",
        ReportStatus status = ReportStatus.Open,
        DateTime? createdAtUtc = null,
        DateTime? resolvedAtUtc = null,
        string? resolutionNote = null) =>
        new(
            Id: id,
            TargetType: targetType,
            TargetId: targetId,
            TargetSummary: targetSummary,
            Reason: reason,
            Note: note,
            Status: status,
            CreatedAtUtc: createdAtUtc ?? new DateTime(2026, 12, 10, 8, 30, 0, DateTimeKind.Utc),
            ResolvedAtUtc: resolvedAtUtc,
            ResolutionNote: resolutionNote);

    [Test]
    public async Task AppearAsync_LoadsReportsAndMapsListingAndUserCardsWithResolutionNotes()
    {
        var openListing = MakeReport(
            "rep-1",
            targetType: ReportTargetType.Listing,
            targetId: "room-42",
            targetSummary: "Phòng trọ Quyết Thắng",
            reason: ReportReason.Scam,
            note: "Asked for deposit upfront",
            status: ReportStatus.Open,
            resolvedAtUtc: null,
            resolutionNote: null);

        var resolvedUser = MakeReport(
            "rep-2",
            targetType: ReportTargetType.User,
            targetId: "user-9",
            targetSummary: "Nguyễn Văn A",
            reason: ReportReason.Harassment,
            note: null,
            status: ReportStatus.ActionTaken,
            resolvedAtUtc: new DateTime(2026, 12, 11, 4, 0, 0, DateTimeKind.Utc),
            resolutionNote: "Account locked after review.");

        var dismissedListing = MakeReport(
            "rep-3",
            targetType: ReportTargetType.Listing,
            targetId: "room-7",
            targetSummary: "Ký túc xá tư nhân",
            reason: ReportReason.IncorrectInformation,
            note: "Price mismatch",
            status: ReportStatus.Dismissed,
            resolvedAtUtc: new DateTime(2026, 12, 11, 5, 0, 0, DateTimeKind.Utc),
            resolutionNote: "Verified with landlord; price is accurate.");

        _gateway.ListMyReportsAsync(null, null, 1, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<MyReportDto>([openListing, resolvedUser, dismissedListing], 3, 1, 20));

        var vm = BuildVm();
        await vm.AppearAsync();

        Assert.Multiple(() =>
        {
            Assert.That(vm.State, Is.EqualTo(ViewState.Content));
            Assert.That(vm.HasContent, Is.True);
            Assert.That(vm.Reports, Has.Count.EqualTo(3));

            var first = vm.Reports[0];
            Assert.That(first.Id, Is.EqualTo("rep-1"));
            Assert.That(first.TargetTypeLabel, Is.EqualTo("Listing"));
            Assert.That(first.StatusLabel, Is.EqualTo("Open"));
            Assert.That(first.IsStatusOpen, Is.True);
            Assert.That(first.HasNote, Is.True);
            Assert.That(first.ShowAdminResponseBox, Is.False);
            Assert.That(first.CanOpenListing, Is.True);

            var second = vm.Reports[1];
            Assert.That(second.Id, Is.EqualTo("rep-2"));
            Assert.That(second.TargetTypeLabel, Is.EqualTo("User"));
            Assert.That(second.StatusLabel, Is.EqualTo("Action taken"));
            Assert.That(second.IsStatusActionTaken, Is.True);
            Assert.That(second.HasNote, Is.False);
            Assert.That(second.ShowAdminResponseBox, Is.True);
            Assert.That(second.HasResolutionNote, Is.True);
            Assert.That(second.ResolutionNote, Is.EqualTo("Account locked after review."));
            Assert.That(second.CanOpenListing, Is.False);

            var third = vm.Reports[2];
            Assert.That(third.StatusLabel, Is.EqualTo("Dismissed"));
            Assert.That(third.IsStatusDismissed, Is.True);
            Assert.That(third.ShowAdminResponseBox, Is.True);
        });
    }

    [Test]
    public async Task Filters_StatusAndTargetType_CallGatewayWithSelectedValues_AndClearFiltersResets()
    {
        _gateway.ListMyReportsAsync(Arg.Any<ReportStatus?>(), Arg.Any<ReportTargetType?>(), 1, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<MyReportDto>([], 0, 1, 20));

        var vm = BuildVm();
        await vm.AppearAsync();

        Assert.Multiple(() =>
        {
            Assert.That(vm.State, Is.EqualTo(ViewState.Empty));
            Assert.That(vm.HasActiveFilter, Is.False);
            Assert.That(vm.EmptyTitleText, Is.EqualTo("No reports yet"));
            Assert.That(vm.EmptyActionText, Is.Empty);
        });

        var openChip = vm.StatusFilters.Single(c => c.Status == ReportStatus.Open);
        await vm.SelectStatusFilterCommand.ExecuteAsync(openChip);

        var userChip = vm.TypeFilters.Single(c => c.TargetType == ReportTargetType.User);
        await vm.SelectTypeFilterCommand.ExecuteAsync(userChip);

        await _gateway.Received(1).ListMyReportsAsync(ReportStatus.Open, null, 1, 20, Arg.Any<CancellationToken>());
        await _gateway.Received(1).ListMyReportsAsync(ReportStatus.Open, ReportTargetType.User, 1, 20, Arg.Any<CancellationToken>());

        Assert.Multiple(() =>
        {
            Assert.That(vm.HasActiveFilter, Is.True);
            Assert.That(vm.SelectedStatus, Is.EqualTo(ReportStatus.Open));
            Assert.That(vm.SelectedTargetType, Is.EqualTo(ReportTargetType.User));
            Assert.That(vm.EmptyTitleText, Is.EqualTo("No matching reports"));
            Assert.That(vm.EmptyActionText, Is.EqualTo("Clear filters"));
        });

        await vm.ClearFiltersCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(vm.HasActiveFilter, Is.False);
            Assert.That(vm.SelectedStatus, Is.Null);
            Assert.That(vm.SelectedTargetType, Is.Null);
            Assert.That(vm.StatusFilters[0].IsSelected, Is.True);
            Assert.That(vm.TypeFilters[0].IsSelected, Is.True);
        });
        await _gateway.Received(2).ListMyReportsAsync(null, null, 1, 20, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task HighlightedReportId_MarksMatchingReportCard_OnLoadAndWhenUpdated()
    {
        _gateway.ListMyReportsAsync(null, null, 1, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<MyReportDto>([MakeReport("rep-1"), MakeReport("rep-2")], 2, 1, 20));

        var vm = BuildVm();
        vm.HighlightedReportId = "rep-2";
        await vm.AppearAsync();

        Assert.Multiple(() =>
        {
            Assert.That(vm.Reports[0].IsHighlighted, Is.False);
            Assert.That(vm.Reports[1].IsHighlighted, Is.True);
        });

        vm.HighlightedReportId = "rep-1";

        Assert.Multiple(() =>
        {
            Assert.That(vm.Reports[0].IsHighlighted, Is.True);
            Assert.That(vm.Reports[1].IsHighlighted, Is.False);
        });
    }

    [Test]
    public async Task LoadMoreAndRetryLoadMore_AppendsPageTwoAndDeduplicates()
    {
        _gateway.ListMyReportsAsync(null, null, 1, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<MyReportDto>([MakeReport("rep-1")], TotalCount: 2, PageNumber: 1, PageSize: 20));
        _gateway.ListMyReportsAsync(null, null, 2, 20, Arg.Any<CancellationToken>())
            .ThrowsAsync(new ApiException("offline", (HttpStatusCode)0, ApiErrorCodes.NetworkError));

        var vm = BuildVm();
        await vm.AppearAsync();
        await vm.LoadMoreCommand.ExecuteAsync(null);
        Assert.That(vm.IsLoadMoreFailed, Is.True);

        _gateway.ListMyReportsAsync(null, null, 2, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<MyReportDto>([MakeReport("rep-1"), MakeReport("rep-2")], TotalCount: 2, PageNumber: 2, PageSize: 20));
        await vm.RetryLoadMoreCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(vm.IsLoadMoreFailed, Is.False);
            Assert.That(vm.Reports.Select(r => r.Id), Is.EqualTo(new[] { "rep-1", "rep-2" }));
        });
    }

    [Test]
    public async Task OpenListingCommand_NavigatesForListingOnly_AndIgnoresUserReports()
    {
        var listingReport = MakeReport("rep-l", ReportTargetType.Listing, targetId: "room-99");
        var userReport = MakeReport("rep-u", ReportTargetType.User, targetId: "user-55");

        _gateway.ListMyReportsAsync(null, null, 1, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<MyReportDto>([listingReport, userReport], 2, 1, 20));

        var vm = BuildVm();
        await vm.AppearAsync();

        await vm.OpenListingCommand.ExecuteAsync(vm.Reports[0]);
        await vm.OpenListingCommand.ExecuteAsync(vm.Reports[1]);

        await _navigation.Received(1).GoToAsync("room/detail?roomId=room-99&campusId=ICTU");
    }

    [Test]
    public async Task AppearAsync_WhenOfflineOrError_SetsExpectedViewState()
    {
        _gateway.ListMyReportsAsync(null, null, 1, 20, Arg.Any<CancellationToken>())
            .ThrowsAsync(new ApiException("offline", (HttpStatusCode)0, ApiErrorCodes.NetworkError, innerException: new HttpRequestException()));

        var vm = BuildVm();
        await vm.AppearAsync();

        Assert.That(vm.State, Is.EqualTo(ViewState.Error));
        Assert.That(vm.ErrorMessage, Is.Not.Empty);

        // Once content is loaded, a subsequent network failure on refresh sets Offline state.
        _gateway.ListMyReportsAsync(null, null, 1, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<MyReportDto>([MakeReport("rep-1")], 1, 1, 20));
        await vm.RetryCommand.ExecuteAsync(null);
        Assert.That(vm.State, Is.EqualTo(ViewState.Content));

        _gateway.ListMyReportsAsync(null, null, 1, 20, Arg.Any<CancellationToken>())
            .ThrowsAsync(new ApiException("offline", (HttpStatusCode)0, ApiErrorCodes.NetworkError, innerException: new HttpRequestException()));
        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.That(vm.State, Is.EqualTo(ViewState.Offline));
    }

    [Test]
    public async Task LanguageSwitch_ToVietnamese_UpdatesTitleFiltersAndCardCopyLive()
    {
        _gateway.ListMyReportsAsync(null, null, 1, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<MyReportDto>(
                [MakeReport("rep-1", ReportTargetType.User, "u1", "Trần Minh", ReportReason.Harassment, status: ReportStatus.ActionTaken, resolvedAtUtc: DateTime.UtcNow, resolutionNote: "Done")],
                1,
                1,
                20));

        var vm = BuildVm();
        await vm.AppearAsync();

        LocalizedStrings.Instance.SetCulture(CultureInfo.GetCultureInfo("vi-VN"));

        Assert.Multiple(() =>
        {
            Assert.That(vm.TitleText, Is.EqualTo("Báo cáo của tôi"));
            Assert.That(vm.StatusFilters[0].Label, Is.EqualTo("Tất cả"));
            Assert.That(vm.StatusFilters[1].Label, Is.EqualTo("Đang mở"));
            Assert.That(vm.StatusFilters[2].Label, Is.EqualTo("Đã xử lý"));
            Assert.That(vm.StatusFilters[3].Label, Is.EqualTo("Đã từ chối"));
            Assert.That(vm.TypeFilters[1].Label, Is.EqualTo("Tin đăng"));
            Assert.That(vm.TypeFilters[2].Label, Is.EqualTo("Người dùng"));
            Assert.That(vm.Reports[0].TargetTypeLabel, Is.EqualTo("Người dùng"));
            Assert.That(vm.Reports[0].StatusLabel, Is.EqualTo("Đã xử lý"));
            Assert.That(vm.Reports[0].ReasonLabel, Is.EqualTo("Quấy rối hoặc hành vi xúc phạm"));
            Assert.That(vm.Reports[0].AdminResponseHeadingText, Is.EqualTo("Phản hồi từ Quản trị viên"));
        });
    }

    [Test]
    public void AllReportReasons_AndMyReportsKeys_ExistInEnglishAndVietnamese()
    {
        var en = CultureInfo.GetCultureInfo("en-US");
        var vi = CultureInfo.GetCultureInfo("vi-VN");

        string[] keys =
        [
            "Account_Item_MyReports",
            "Report_Confirmation_ViewMyReports",
            "MyReports_Title",
            "MyReports_Back_Description",
            "MyReports_FilterLabel_Status",
            "MyReports_FilterLabel_Type",
            "MyReports_Filter_All",
            "MyReports_Filter_AllTypes",
            "MyReports_Status_Open",
            "MyReports_Status_ActionTaken",
            "MyReports_Status_Dismissed",
            "MyReports_TargetType_Listing",
            "MyReports_TargetType_User",
            "MyReports_SubmittedOnFormat",
            "MyReports_ResolvedOnFormat",
            "MyReports_YourNote_Heading",
            "MyReports_AdminResponse_Heading",
            "MyReports_ViewListing",
            "MyReports_Empty_Title",
            "MyReports_Empty_Message",
            "MyReports_FilteredEmpty_Title",
            "MyReports_FilteredEmpty_Message",
            "MyReports_ClearFilters"
        ];

        Assert.Multiple(() =>
        {
            foreach (var key in keys)
            {
                Assert.That(AppResources.GetString(key, en), Is.Not.EqualTo($"[{key}]").And.Not.Empty, $"Missing EN key {key}");
                Assert.That(AppResources.GetString(key, vi), Is.Not.EqualTo($"[{key}]").And.Not.Empty, $"Missing VI key {key}");
            }

            foreach (var reason in Enum.GetValues<ReportReason>())
            {
                Assert.That(MyReportCardItem.GetReasonLabel(reason, en), Is.Not.Empty);
                Assert.That(MyReportCardItem.GetReasonLabel(reason, vi), Is.Not.Empty);
            }
        });
    }
}
