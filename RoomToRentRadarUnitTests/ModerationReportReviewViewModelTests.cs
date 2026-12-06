using System.Net;
using System.Text;
using System.Text.Json;
using RoomToRentRadar.Constants;
using RoomToRentRadar.Models;
using RoomToRentRadar.Services.Api;
using RoomToRentRadar.Services.Auth;
using RoomToRentRadar.Services.ErrorHandling;
using RoomToRentRadar.Services.Interactions;
using RoomToRentRadar.Services.Navigation;
using RoomToRentRadar.Shared.Auth;
using RoomToRentRadar.Shared.Listings;
using RoomToRentRadar.Shared.Moderation;
using RoomToRentRadar.Shared.Profile;
using RoomToRentRadar.Shared.Reports;
using RoomToRentRadar.ViewModels;

namespace RoomToRentRadarUnitTests;

[TestFixture]
public class ModerationReportReviewViewModelTests
{
    [Test]
    public async Task Load_AsModerator_ShowsGroupDashboardAndUnclaimedActions()
    {
        var listingId = Guid.NewGuid();
        var olderReportId = Guid.NewGuid();
        var newerReportId = Guid.NewGuid();
        var client = new FakeModerationReportClient();
        client.Reports[olderReportId] = Report(
            olderReportId,
            listingId,
            reason: ListingReportReason.Spam,
            details: null,
            createdAt: new DateTime(2026, 11, 20, 8, 0, 0, DateTimeKind.Utc));
        client.Reports[newerReportId] = Report(
            newerReportId,
            listingId,
            createdAt: new DateTime(2026, 11, 20, 9, 0, 0, DateTimeKind.Utc));
        var viewModel = CreateViewModel(client, SignedInAs(AppUserRole.Moderator), new FakeProfileClient());
        ApplyGroup(viewModel, GroupItem(listingId, newerReportId, olderReportId));

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.IsReady, Is.True);
            Assert.That(viewModel.IsContentVisible, Is.True);
            Assert.That(viewModel.IsInitialLoading, Is.False);
            Assert.That(viewModel.HasBlockingError, Is.False);
            Assert.That(viewModel.Reports.Select(report => report.Id), Is.EqualTo(new[] { olderReportId, newerReportId }));
            Assert.That(viewModel.Reports[0].ReasonText, Is.EqualTo("Spam"));
            Assert.That(viewModel.Reports[0].Details, Is.EqualTo("Không có mô tả thêm"));
            Assert.That(viewModel.Reports[1].Details, Is.EqualTo("Mô tả vi phạm"));
            Assert.That(viewModel.Title, Is.EqualTo("Phòng trọ trung tâm"));
            Assert.That(viewModel.ListingStatusText, Is.EqualTo("Đang đăng"));
            Assert.That(viewModel.IsListingPublished, Is.True);
            Assert.That(viewModel.IsListingHiddenOrRemoved, Is.False);
            Assert.That(viewModel.SummaryText, Is.EqualTo("2 báo cáo đang chờ xử lý"));
            Assert.That(viewModel.ClaimStateText, Is.EqualTo("Chưa có ai nhận xử lý nhóm báo cáo này."));
            Assert.That(viewModel.CanClaim, Is.True);
            Assert.That(viewModel.CanRelease, Is.False);
            Assert.That(viewModel.CanResolve, Is.False);
        });
    }

    [Test]
    public async Task Load_WhenClaimedByCurrentUser_EnablesReleaseAndResolve()
    {
        var listingId = Guid.NewGuid();
        var reportId = Guid.NewGuid();
        var profile = new FakeProfileClient();
        var client = new FakeModerationReportClient();
        client.Reports[reportId] = Report(
            reportId,
            listingId,
            claimedBy: profile.UserId,
            claimedUntil: DateTime.UtcNow.AddMinutes(10));
        var viewModel = CreateViewModel(client, SignedInAs(AppUserRole.Moderator), profile);
        ApplyGroup(viewModel, GroupItem(listingId, reportId));

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.ClaimStateText, Is.EqualTo("Bạn đang xử lý nhóm báo cáo này."));
            Assert.That(viewModel.CanClaim, Is.False);
            Assert.That(viewModel.CanRelease, Is.True);
            Assert.That(viewModel.CanResolve, Is.True);
        });
    }

    [Test]
    public async Task Load_WhenClaimedByAnotherModerator_BlocksActions()
    {
        var listingId = Guid.NewGuid();
        var reportId = Guid.NewGuid();
        var client = new FakeModerationReportClient();
        client.Reports[reportId] = Report(
            reportId,
            listingId,
            claimedBy: Guid.NewGuid(),
            claimedUntil: DateTime.UtcNow.AddMinutes(10));
        var viewModel = CreateViewModel(client, SignedInAs(AppUserRole.Moderator), new FakeProfileClient());
        ApplyGroup(viewModel, GroupItem(listingId, reportId));

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.ClaimStateText, Is.EqualTo("Điều hành viên khác đang xử lý nhóm báo cáo này."));
            Assert.That(viewModel.CanClaim, Is.False);
            Assert.That(viewModel.CanRelease, Is.False);
            Assert.That(viewModel.CanResolve, Is.False);
        });
    }

    [Test]
    public async Task Load_AsAdmin_WhenClaimedByAnotherModerator_AllowsReleaseAndResolve()
    {
        var listingId = Guid.NewGuid();
        var reportId = Guid.NewGuid();
        var client = new FakeModerationReportClient();
        client.Reports[reportId] = Report(
            reportId,
            listingId,
            claimedBy: Guid.NewGuid(),
            claimedUntil: DateTime.UtcNow.AddMinutes(10));
        var viewModel = CreateViewModel(client, SignedInAs(AppUserRole.Admin), new FakeProfileClient());
        ApplyGroup(viewModel, GroupItem(listingId, reportId));

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.CanClaim, Is.False);
            Assert.That(viewModel.CanRelease, Is.True);
            Assert.That(viewModel.CanResolve, Is.True);
        });
    }

    [Test]
    public async Task Load_WhenAllReportsAreResolved_DisablesActions()
    {
        var listingId = Guid.NewGuid();
        var reportId = Guid.NewGuid();
        var client = new FakeModerationReportClient();
        client.Reports[reportId] = Report(reportId, listingId, status: ListingReportStatus.Resolved);
        var viewModel = CreateViewModel(client, SignedInAs(AppUserRole.Moderator), new FakeProfileClient());
        ApplyGroup(viewModel, GroupItem(listingId, reportId));

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.SummaryText, Is.EqualTo("Không còn báo cáo nào đang chờ xử lý"));
            Assert.That(viewModel.ClaimStateText, Is.EqualTo("Nhóm báo cáo đã được xử lý xong."));
            Assert.That(viewModel.CanClaim, Is.False);
            Assert.That(viewModel.CanRelease, Is.False);
            Assert.That(viewModel.CanResolve, Is.False);
        });
    }

    [Test]
    public async Task Load_WithoutGroupParameter_ShowsBlockingError()
    {
        var viewModel = CreateViewModel(
            new FakeModerationReportClient(),
            SignedInAs(AppUserRole.Moderator),
            new FakeProfileClient());

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.HasBlockingError, Is.True);
            Assert.That(viewModel.IsContentVisible, Is.False);
            Assert.That(viewModel.Message, Is.EqualTo("Không tìm thấy nhóm báo cáo cần xem."));
        });
    }

    [Test]
    public async Task Load_AsSignedOut_ShowsBlockingError()
    {
        var viewModel = CreateViewModel(
            new FakeModerationReportClient(),
            new FakeTokenStore(),
            new FakeProfileClient());
        ApplyGroup(viewModel, GroupItem(Guid.NewGuid(), Guid.NewGuid()));

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.HasBlockingError, Is.True);
            Assert.That(viewModel.Message, Is.EqualTo("Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại."));
        });
    }

    [Test]
    public async Task Load_AsStudent_ShowsBlockingError()
    {
        var viewModel = CreateViewModel(
            new FakeModerationReportClient(),
            SignedInAs(AppUserRole.Student),
            new FakeProfileClient());
        ApplyGroup(viewModel, GroupItem(Guid.NewGuid(), Guid.NewGuid()));

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.HasBlockingError, Is.True);
            Assert.That(viewModel.Message, Is.EqualTo("Tài khoản của bạn không có quyền kiểm duyệt báo cáo."));
        });
    }

    [Test]
    public async Task Load_WhenApiRejectsToken_ShowsBlockingError()
    {
        var listingId = Guid.NewGuid();
        var reportId = Guid.NewGuid();
        var client = new FakeModerationReportClient
        {
            GetReportException = new ApiException(HttpStatusCode.Unauthorized, "Unauthorized.", "unauthorized")
        };
        client.Reports[reportId] = Report(reportId, listingId);
        var errorHandler = new FakeErrorHandler();
        var viewModel = CreateViewModel(
            client,
            SignedInAs(AppUserRole.Moderator),
            new FakeProfileClient(),
            errorHandler: errorHandler);
        ApplyGroup(viewModel, GroupItem(listingId, reportId));

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.HasBlockingError, Is.True);
            Assert.That(viewModel.IsContentVisible, Is.False);
            Assert.That(viewModel.Message, Is.EqualTo("Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại."));
            Assert.That(errorHandler.Errors, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task Load_WhenProfileLookupFails_StillShowsDashboard()
    {
        var listingId = Guid.NewGuid();
        var reportId = Guid.NewGuid();
        var client = new FakeModerationReportClient();
        client.Reports[reportId] = Report(reportId, listingId);
        var profile = new FakeProfileClient { Exception = new HttpRequestException("profile offline") };
        var viewModel = CreateViewModel(client, SignedInAs(AppUserRole.Moderator), profile);
        ApplyGroup(viewModel, GroupItem(listingId, reportId));

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.HasBlockingError, Is.False);
            Assert.That(viewModel.IsContentVisible, Is.True);
            Assert.That(viewModel.CanClaim, Is.True);
        });
    }

    [Test]
    public async Task Load_WhenProfileLookupFails_UsesTokenSubjectForClaimOwnership()
    {
        var listingId = Guid.NewGuid();
        var reportId = Guid.NewGuid();
        var profile = new FakeProfileClient { Exception = new HttpRequestException("profile offline") };
        var client = new FakeModerationReportClient();
        client.Reports[reportId] = Report(
            reportId,
            listingId,
            claimedBy: profile.UserId,
            claimedUntil: DateTime.UtcNow.AddMinutes(10));
        var viewModel = CreateViewModel(client, SignedInAs(AppUserRole.Moderator, profile.UserId), profile);
        ApplyGroup(viewModel, GroupItem(listingId, reportId));

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.HasBlockingError, Is.False);
            Assert.That(viewModel.ClaimStateText, Is.EqualTo("Bạn đang xử lý nhóm báo cáo này."));
            Assert.That(viewModel.CanRelease, Is.True);
            Assert.That(viewModel.CanResolve, Is.True);
        });
    }

    [Test]
    public async Task Load_WhenOneReportDetailFails_ShowsTheRestWithPartialFailureMessage()
    {
        var listingId = Guid.NewGuid();
        var okReportId = Guid.NewGuid();
        var brokenReportId = Guid.NewGuid();
        var client = new FakeModerationReportClient();
        client.Reports[okReportId] = Report(okReportId, listingId);
        client.ReportFailures[brokenReportId] = new HttpRequestException("detail unavailable");
        var errorHandler = new FakeErrorHandler();
        var viewModel = CreateViewModel(
            client,
            SignedInAs(AppUserRole.Moderator),
            new FakeProfileClient(),
            errorHandler: errorHandler);
        ApplyGroup(viewModel, GroupItem(listingId, brokenReportId, okReportId));

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.HasBlockingError, Is.False);
            Assert.That(viewModel.IsContentVisible, Is.True);
            Assert.That(viewModel.Reports, Has.Count.EqualTo(1));
            Assert.That(viewModel.Reports[0].Id, Is.EqualTo(okReportId));
            Assert.That(
                viewModel.Message,
                Is.EqualTo("1/2 báo cáo không tải được chi tiết. Thử tải lại để xem đầy đủ."));
            Assert.That(errorHandler.Errors, Is.Empty);
        });
    }

    [Test]
    public async Task Load_WhenEveryReportDetailFails_ShowsBlockingError()
    {
        var listingId = Guid.NewGuid();
        var firstReportId = Guid.NewGuid();
        var secondReportId = Guid.NewGuid();
        var client = new FakeModerationReportClient();
        client.ReportFailures[firstReportId] = new HttpRequestException("first failure");
        client.ReportFailures[secondReportId] = new HttpRequestException("second failure");
        var errorHandler = new FakeErrorHandler();
        var viewModel = CreateViewModel(
            client,
            SignedInAs(AppUserRole.Moderator),
            new FakeProfileClient(),
            errorHandler: errorHandler);
        ApplyGroup(viewModel, GroupItem(listingId, firstReportId, secondReportId));

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.HasBlockingError, Is.True);
            Assert.That(viewModel.IsContentVisible, Is.False);
            Assert.That(
                viewModel.Message,
                Is.EqualTo("Không thể tải chi tiết nhóm báo cáo. Kiểm tra kết nối và thử lại."));
            Assert.That(errorHandler.Errors, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task Load_WhenCancelledDuringDetailFetch_LeavesNoBusyOrErrorState()
    {
        var listingId = Guid.NewGuid();
        var reportId = Guid.NewGuid();
        var client = new FakeModerationReportClient();
        client.Reports[reportId] = Report(reportId, listingId);
        client.GetReportOverride = async cancellationToken =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return client.Reports[reportId];
        };
        var viewModel = CreateViewModel(client, SignedInAs(AppUserRole.Moderator), new FakeProfileClient());
        ApplyGroup(viewModel, GroupItem(listingId, reportId));

        var loadTask = viewModel.LoadCommand.ExecuteAsync(null);
        viewModel.LoadCommand.Cancel();
        await loadTask;

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.IsBusy, Is.False);
            Assert.That(viewModel.HasBlockingError, Is.False);
            Assert.That(viewModel.Message, Is.Empty);
        });
    }

    [Test]
    public async Task Claim_WhenSucceeds_ClaimsWholeGroupAndEnablesResolve()
    {
        var listingId = Guid.NewGuid();
        var firstReportId = Guid.NewGuid();
        var secondReportId = Guid.NewGuid();
        var profile = new FakeProfileClient();
        var client = new FakeModerationReportClient { ClaimOwnerUserId = profile.UserId };
        client.Reports[firstReportId] = Report(firstReportId, listingId);
        client.Reports[secondReportId] = Report(secondReportId, listingId);
        var viewModel = CreateViewModel(client, SignedInAs(AppUserRole.Moderator), profile);
        ApplyGroup(viewModel, GroupItem(listingId, firstReportId, secondReportId));
        await viewModel.LoadCommand.ExecuteAsync(null);

        await viewModel.ClaimCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(client.Claimed, Is.EqualTo(new[] { firstReportId }));
            Assert.That(viewModel.Message, Is.EqualTo("Bạn đã nhận xử lý nhóm báo cáo này."));
            Assert.That(viewModel.ClaimStateText, Is.EqualTo("Bạn đang xử lý nhóm báo cáo này."));
            Assert.That(viewModel.CanClaim, Is.False);
            Assert.That(viewModel.CanRelease, Is.True);
            Assert.That(viewModel.CanResolve, Is.True);
        });
    }

    [Test]
    public async Task Claim_WhenConflict_ShowsClaimConflictMessage()
    {
        var listingId = Guid.NewGuid();
        var reportId = Guid.NewGuid();
        var client = new FakeModerationReportClient
        {
            ClaimException = new ApiException(HttpStatusCode.Conflict, "Claim conflict.", "claim_conflict")
        };
        client.Reports[reportId] = Report(reportId, listingId);
        var viewModel = CreateViewModel(client, SignedInAs(AppUserRole.Moderator), new FakeProfileClient());
        ApplyGroup(viewModel, GroupItem(listingId, reportId));
        await viewModel.LoadCommand.ExecuteAsync(null);

        await viewModel.ClaimCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.Message, Is.EqualTo("Nhóm báo cáo đã được điều hành viên khác nhận xử lý."));
            Assert.That(client.Claimed, Is.Empty);
        });
    }

    [Test]
    public async Task Release_WhenDeclined_DoesNotCallApi()
    {
        var listingId = Guid.NewGuid();
        var reportId = Guid.NewGuid();
        var profile = new FakeProfileClient();
        var client = new FakeModerationReportClient();
        client.Reports[reportId] = Report(
            reportId,
            listingId,
            claimedBy: profile.UserId,
            claimedUntil: DateTime.UtcNow.AddMinutes(10));
        var prompt = new FakeAlertPrompt { ConfirmResult = false };
        var viewModel = CreateViewModel(client, SignedInAs(AppUserRole.Moderator), profile, prompt: prompt);
        ApplyGroup(viewModel, GroupItem(listingId, reportId));
        await viewModel.LoadCommand.ExecuteAsync(null);

        await viewModel.ReleaseCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(prompt.ConfirmCalls, Is.EqualTo(1));
            Assert.That(client.Released, Is.Empty);
            Assert.That(viewModel.CanRelease, Is.True);
        });
    }

    [Test]
    public async Task Release_WhenConfirmed_ReleasesTheGroup()
    {
        var listingId = Guid.NewGuid();
        var reportId = Guid.NewGuid();
        var profile = new FakeProfileClient();
        var client = new FakeModerationReportClient();
        client.Reports[reportId] = Report(
            reportId,
            listingId,
            claimedBy: profile.UserId,
            claimedUntil: DateTime.UtcNow.AddMinutes(10));
        var viewModel = CreateViewModel(client, SignedInAs(AppUserRole.Moderator), profile);
        ApplyGroup(viewModel, GroupItem(listingId, reportId));
        await viewModel.LoadCommand.ExecuteAsync(null);

        await viewModel.ReleaseCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(client.Released, Is.EqualTo(new[] { reportId }));
            Assert.That(viewModel.Message, Is.EqualTo("Đã hủy nhận xử lý nhóm báo cáo."));
            Assert.That(viewModel.CanClaim, Is.True);
            Assert.That(viewModel.CanRelease, Is.False);
        });
    }

    [Test]
    public async Task BeginResolve_WhenNotAssigned_DoesNotOpenPanel()
    {
        var listingId = Guid.NewGuid();
        var reportId = Guid.NewGuid();
        var client = new FakeModerationReportClient();
        client.Reports[reportId] = Report(reportId, listingId);
        var viewModel = CreateViewModel(client, SignedInAs(AppUserRole.Moderator), new FakeProfileClient());
        ApplyGroup(viewModel, GroupItem(listingId, reportId));
        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.BeginDismissCommand.Execute(null);

        Assert.That(viewModel.IsActionPanelVisible, Is.False);
    }

    [Test]
    public async Task BeginResolve_WhenAssigned_OpensPanelWithActionTitle()
    {
        var listingId = Guid.NewGuid();
        var reportId = Guid.NewGuid();
        var profile = new FakeProfileClient();
        var client = new FakeModerationReportClient();
        client.Reports[reportId] = Report(
            reportId,
            listingId,
            claimedBy: profile.UserId,
            claimedUntil: DateTime.UtcNow.AddMinutes(10));
        var viewModel = CreateViewModel(client, SignedInAs(AppUserRole.Moderator), profile);
        ApplyGroup(viewModel, GroupItem(listingId, reportId));
        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.BeginWarnOwnerCommand.Execute(null);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.IsActionPanelVisible, Is.True);
            Assert.That(viewModel.PendingActionTitle, Is.EqualTo("Cảnh báo chủ trọ"));
            Assert.That(viewModel.NoteLengthText, Is.EqualTo("0/1000"));
        });

        viewModel.ResolutionNote = "abc";

        Assert.That(viewModel.NoteLengthText, Is.EqualTo("3/1000"));
    }

    [Test]
    public async Task SubmitResolve_WithoutNote_ShowsValidationWithoutCallingApi()
    {
        var (viewModel, client, prompt, _) = await CreateAssignedDashboardAsync();
        viewModel.BeginDismissCommand.Execute(null);
        viewModel.ResolutionNote = "   ";

        await viewModel.SubmitResolveCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.Message, Is.EqualTo("Vui lòng nhập ghi chú xử lý."));
            Assert.That(client.Resolved, Is.Empty);
            Assert.That(prompt.ConfirmCalls, Is.EqualTo(0));
        });
    }

    [Test]
    public async Task SubmitResolve_WhenNoteTooLong_ShowsValidationWithoutCallingApi()
    {
        var (viewModel, client, prompt, _) = await CreateAssignedDashboardAsync();
        viewModel.BeginDismissCommand.Execute(null);
        viewModel.ResolutionNote = new string('a', ModerationReportLimits.MaximumNoteLength + 1);

        await viewModel.SubmitResolveCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.Message, Is.EqualTo("Ghi chú xử lý tối đa 1000 ký tự."));
            Assert.That(client.Resolved, Is.Empty);
            Assert.That(prompt.ConfirmCalls, Is.EqualTo(0));
        });
    }

    [Test]
    public async Task SubmitResolve_WhenConfirmed_AppliesTrimmedNoteAndNavigatesBack()
    {
        var (viewModel, client, prompt, navigationService) = await CreateAssignedDashboardAsync();
        viewModel.BeginHideListingCommand.Execute(null);
        viewModel.ResolutionNote = "  Tin lừa đảo rõ ràng  ";

        await viewModel.SubmitResolveCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(client.Resolved, Has.Count.EqualTo(1));
            Assert.That(client.Resolved[0].ReportId, Is.EqualTo(client.Reports.Keys.Single()));
            Assert.That(client.Resolved[0].Action, Is.EqualTo(ModerationResolutionAction.HideListing));
            Assert.That(client.Resolved[0].Note, Is.EqualTo("Tin lừa đảo rõ ràng"));
            Assert.That(prompt.ConfirmCalls, Is.EqualTo(1));
            Assert.That(prompt.ShowCalls, Has.Count.EqualTo(1));
            Assert.That(prompt.ShowCalls[0].Title, Is.EqualTo("Đã xử lý"));
            Assert.That(viewModel.IsActionPanelVisible, Is.False);
            Assert.That(navigationService.GoBackCount, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task SubmitResolve_WhenOwnerMismatch_ShowsOwnerMessage()
    {
        var (viewModel, client, _, _) = await CreateAssignedDashboardAsync();
        client.ResolveException = new ApiException(HttpStatusCode.Forbidden, "Not claim owner.", "not_claim_owner");
        viewModel.BeginDismissCommand.Execute(null);
        viewModel.ResolutionNote = "Bỏ qua";

        await viewModel.SubmitResolveCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(
                viewModel.Message,
                Is.EqualTo("Bạn không phải người nhận xử lý nhóm báo cáo này."));
            Assert.That(viewModel.HasBlockingError, Is.False);
        });
    }

    [Test]
    public async Task SubmitResolve_WhenGroupWasResolvedByOther_ShowsConflictMessage()
    {
        var (viewModel, client, _, _) = await CreateAssignedDashboardAsync();
        client.ResolveException = new ApiException(HttpStatusCode.Conflict, "Resolution conflict.", "resolution_conflict");
        viewModel.BeginDismissCommand.Execute(null);
        viewModel.ResolutionNote = "Bỏ qua";

        await viewModel.SubmitResolveCommand.ExecuteAsync(null);

        Assert.That(viewModel.Message, Is.EqualTo("Nhóm báo cáo vừa được xử lý bởi người khác."));
    }

    [Test]
    public async Task SubmitResolve_WhenNavigationFailsAfterSuccess_LogsWithoutReportingActionFailure()
    {
        var listingId = Guid.NewGuid();
        var reportId = Guid.NewGuid();
        var profile = new FakeProfileClient();
        var client = new FakeModerationReportClient();
        client.Reports[reportId] = Report(
            reportId,
            listingId,
            claimedBy: profile.UserId,
            claimedUntil: DateTime.UtcNow.AddMinutes(10));
        var prompt = new FakeAlertPrompt();
        var navigationService = new FakeNavigationService
        {
            GoBackException = new InvalidOperationException("navigation unavailable")
        };
        var errorHandler = new FakeErrorHandler();
        var viewModel = CreateViewModel(
            client,
            SignedInAs(AppUserRole.Moderator),
            profile,
            navigationService,
            prompt,
            errorHandler);
        ApplyGroup(viewModel, GroupItem(listingId, reportId));
        await viewModel.LoadCommand.ExecuteAsync(null);
        viewModel.BeginDismissCommand.Execute(null);
        viewModel.ResolutionNote = "Bỏ qua";

        await viewModel.SubmitResolveCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(client.Resolved, Has.Count.EqualTo(1));
            Assert.That(prompt.ShowCalls, Has.Count.EqualTo(1));
            Assert.That(prompt.ShowCalls[0].Title, Is.EqualTo("Đã xử lý"));
            Assert.That(viewModel.Message, Is.Empty);
            Assert.That(viewModel.IsActionPanelVisible, Is.False);
            Assert.That(errorHandler.Errors, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task CancelResolve_HidesPanelAndClearsNote()
    {
        var (viewModel, _, _, _) = await CreateAssignedDashboardAsync();
        viewModel.BeginDismissCommand.Execute(null);
        viewModel.ResolutionNote = "Nháp";

        viewModel.CancelResolveCommand.Execute(null);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.IsActionPanelVisible, Is.False);
            Assert.That(viewModel.ResolutionNote, Is.Empty);
            Assert.That(viewModel.Message, Is.Empty);
        });
    }

    private static async Task<(
        ModerationReportReviewViewModel ViewModel,
        FakeModerationReportClient Client,
        FakeAlertPrompt Prompt,
        FakeNavigationService Navigation)> CreateAssignedDashboardAsync()
    {
        var listingId = Guid.NewGuid();
        var reportId = Guid.NewGuid();
        var profile = new FakeProfileClient();
        var client = new FakeModerationReportClient();
        client.Reports[reportId] = Report(
            reportId,
            listingId,
            claimedBy: profile.UserId,
            claimedUntil: DateTime.UtcNow.AddMinutes(10));
        var prompt = new FakeAlertPrompt();
        var navigationService = new FakeNavigationService();
        var viewModel = CreateViewModel(
            client,
            SignedInAs(AppUserRole.Moderator),
            profile,
            navigationService,
            prompt);
        ApplyGroup(viewModel, GroupItem(listingId, reportId));
        await viewModel.LoadCommand.ExecuteAsync(null);
        return (viewModel, client, prompt, navigationService);
    }

    private static ModerationReportReviewViewModel CreateViewModel(
        FakeModerationReportClient client,
        FakeTokenStore tokenStore,
        FakeProfileClient profile,
        FakeNavigationService? navigationService = null,
        FakeAlertPrompt? prompt = null,
        FakeErrorHandler? errorHandler = null)
        => new(
            client,
            new AuthService(null!, tokenStore),
            profile,
            navigationService ?? new FakeNavigationService(),
            prompt ?? new FakeAlertPrompt(),
            errorHandler ?? new FakeErrorHandler());

    private static void ApplyGroup(ModerationReportReviewViewModel viewModel, ModerationReportGroupItem group)
        => viewModel.ApplyQueryAttributes(new Dictionary<string, object>
        {
            [AppRoutes.ModerationReportGroupParameter] = group
        });

    private static FakeTokenStore SignedInAs(AppUserRole role)
        => new() { AccessToken = "test-token", Role = role };

    private static FakeTokenStore SignedInAs(AppUserRole role, Guid subject)
        => new() { AccessToken = TokenWithSubject(subject), Role = role };

    private static string TokenWithSubject(Guid userId)
    {
        var payload = JsonSerializer.Serialize(new { sub = userId.ToString() });
        var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(payload))
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
        return $"header.{encoded}.signature";
    }

    private static ModerationReportDetailDto Report(
        Guid id,
        Guid listingId,
        ListingReportStatus status = ListingReportStatus.Open,
        Guid? claimedBy = null,
        DateTime? claimedUntil = null,
        ListingReportReason reason = ListingReportReason.Scam,
        string? details = "Mô tả vi phạm",
        DateTime? createdAt = null)
        => new(
            id,
            listingId,
            "Phòng trọ trung tâm",
            ListingStatus.Published,
            Guid.NewGuid(),
            reason,
            details,
            status,
            claimedBy,
            claimedUntil,
            createdAt ?? new DateTime(2026, 11, 20, 9, 0, 0, DateTimeKind.Utc));

    private static ModerationReportGroupItem GroupItem(Guid listingId, params Guid[] reportIds)
        => new(new ModerationReportGroupDto(
            listingId,
            "Phòng trọ trung tâm",
            ListingStatus.Published,
            reportIds.Length,
            [new ModerationReasonCountDto(ListingReportReason.Scam, reportIds.Length)],
            new DateTime(2026, 11, 20, 8, 0, 0, DateTimeKind.Utc),
            null,
            null,
            reportIds));

    private sealed class FakeModerationReportClient : IModerationReportClient
    {
        public Dictionary<Guid, ModerationReportDetailDto> Reports { get; } = new();

        public Dictionary<Guid, Exception> ReportFailures { get; } = new();

        public Guid ClaimOwnerUserId { get; set; } = Guid.NewGuid();

        public List<Guid> Claimed { get; } = [];

        public List<Guid> Released { get; } = [];

        public List<(Guid ReportId, ModerationResolutionAction Action, string Note)> Resolved { get; } = [];

        public Exception? GetReportException { get; set; }

        public Func<CancellationToken, Task<ModerationReportDetailDto>>? GetReportOverride { get; set; }

        public Exception? ClaimException { get; set; }

        public Exception? ReleaseException { get; set; }

        public Exception? ResolveException { get; set; }

        public Task<ModerationReportDetailDto> GetReportAsync(
            Guid reportId,
            CancellationToken cancellationToken = default)
        {
            if (GetReportOverride is { } getOverride)
            {
                return getOverride(cancellationToken);
            }

            if (GetReportException is { } exception)
            {
                return Task.FromException<ModerationReportDetailDto>(exception);
            }

            return ReportFailures.TryGetValue(reportId, out var failure)
                ? Task.FromException<ModerationReportDetailDto>(failure)
                : Task.FromResult(Reports[reportId]);
        }

        public Task ClaimReportAsync(Guid reportId, CancellationToken cancellationToken = default)
        {
            if (ClaimException is { } exception)
            {
                return Task.FromException(exception);
            }

            Claimed.Add(reportId);
            var listingId = Reports[reportId].ListingId;
            var until = DateTime.UtcNow.AddMinutes(15);
            foreach (var key in Reports.Keys.ToArray())
            {
                if (Reports[key].ListingId == listingId)
                {
                    Reports[key] = Reports[key] with
                    {
                        ClaimedByUserId = ClaimOwnerUserId,
                        ClaimedUntilUtc = until
                    };
                }
            }

            return Task.CompletedTask;
        }

        public Task ReleaseReportAsync(Guid reportId, CancellationToken cancellationToken = default)
        {
            if (ReleaseException is { } exception)
            {
                return Task.FromException(exception);
            }

            Released.Add(reportId);
            var listingId = Reports[reportId].ListingId;
            foreach (var key in Reports.Keys.ToArray())
            {
                if (Reports[key].ListingId == listingId)
                {
                    Reports[key] = Reports[key] with
                    {
                        ClaimedByUserId = null,
                        ClaimedUntilUtc = null
                    };
                }
            }

            return Task.CompletedTask;
        }

        public Task ResolveReportAsync(
            Guid reportId,
            ModerationResolutionAction action,
            string note,
            CancellationToken cancellationToken = default)
        {
            if (ResolveException is { } exception)
            {
                return Task.FromException(exception);
            }

            Resolved.Add((reportId, action, note));
            return Task.CompletedTask;
        }

        public Task<ModerationReportQueueDto> GetReportQueueAsync(
            int limit = 20,
            string? cursor = null,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException("The review dashboard does not load the report queue.");
    }

    private sealed class FakeProfileClient : IProfileClient
    {
        public Guid UserId { get; set; } = Guid.NewGuid();

        public Exception? Exception { get; set; }

        public Task<UserProfileDto> GetProfileAsync(CancellationToken cancellationToken = default)
            => Exception is { } exception
                ? Task.FromException<UserProfileDto>(exception)
                : Task.FromResult(new UserProfileDto(
                    UserId,
                    "moderator@example.com",
                    "Điều hành viên",
                    "Moderator",
                    new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)));

        public Task<UserProfileDto> UpdateDisplayNameAsync(
            string displayName,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException("The review dashboard does not update the profile.");

        public Task<UserProfileDto> UpdateProfileDetailsAsync(
            UpdateUserProfileDetailsRequest request,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException("The review dashboard does not update profile details.");
    }

    private sealed class FakeErrorHandler : IErrorHandler
    {
        public List<Exception> Errors { get; } = [];

        public void HandleError(Exception ex) => Errors.Add(ex);
    }

    private sealed class FakeTokenStore : ITokenStore
    {
        public string? AccessToken { get; set; }

        public AppUserRole? Role { get; set; }

        public Task<string?> GetAccessTokenAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(AccessToken);

        public Task<AppUserRole?> GetRoleAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(Role);

        public Task SaveAsync(
            string accessToken,
            DateTime expiresAt,
            AppUserRole role,
            CancellationToken cancellationToken = default)
        {
            AccessToken = accessToken;
            Role = role;
            return Task.CompletedTask;
        }

        public Task ClearAsync(CancellationToken cancellationToken = default)
        {
            AccessToken = null;
            Role = null;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeAlertPrompt : IAlertPrompt
    {
        public bool ConfirmResult { get; set; } = true;

        public int ConfirmCalls { get; private set; }

        public List<(string Title, string Message)> ShowCalls { get; } = [];

        public Task ShowAsync(
            string title,
            string message,
            string dismissText = "OK",
            CancellationToken cancellationToken = default)
        {
            ShowCalls.Add((title, message));
            return Task.CompletedTask;
        }

        public Task<bool> ConfirmAsync(
            string title,
            string message,
            string acceptText,
            string cancelText,
            CancellationToken cancellationToken = default)
        {
            ConfirmCalls++;
            return Task.FromResult(ConfirmResult);
        }
    }

    private sealed class FakeNavigationService : INavigationService
    {
        public int GoBackCount { get; private set; }

        public Exception? GoBackException { get; set; }

        public Task GoBackAsync()
        {
            GoBackCount++;
            return GoBackException is { } exception
                ? Task.FromException(exception)
                : Task.CompletedTask;
        }

        public Task GoToRoomDetailAsync(Guid listingId)
            => throw new NotSupportedException("The review dashboard does not open room details.");

        public Task GoToLoginAsync()
            => throw new NotSupportedException("The review dashboard does not open the login screen.");

        public Task GoToRegisterAsync()
            => throw new NotSupportedException("The review dashboard does not open the registration screen.");

        public Task GoToRoleRootAsync(AppUserRole? role)
            => throw new NotSupportedException("The review dashboard does not open role roots.");

        public Task GoToListingEditorAsync(Guid? listingId = null)
            => throw new NotSupportedException("The review dashboard does not open the listing editor.");

        public Task GoToDirectionsAsync(
            double destinationLat,
            double destinationLng,
            double? originLat,
            double? originLng)
            => throw new NotSupportedException("The review dashboard does not open directions.");

        public Task GoToComparisonAsync()
            => throw new NotSupportedException("The review dashboard does not open room comparison.");
    }
}