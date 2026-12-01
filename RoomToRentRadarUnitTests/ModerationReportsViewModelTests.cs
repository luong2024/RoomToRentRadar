using System.Net;
using RoomToRentRadar.Models;
using RoomToRentRadar.Services.Api;
using RoomToRentRadar.Services.Auth;
using RoomToRentRadar.Services.ErrorHandling;
using RoomToRentRadar.Services.Navigation;
using RoomToRentRadar.Shared.Listings;
using RoomToRentRadar.Shared.Moderation;
using RoomToRentRadar.Shared.Pagination;
using RoomToRentRadar.Shared.Reports;
using RoomToRentRadar.ViewModels;

namespace RoomToRentRadarUnitTests;

[TestFixture]
public class ModerationReportsViewModelTests
{
    [Test]
    public async Task Load_AsModerator_ShowsReportGroupsWithSummary()
    {
        var client = new FakeModerationReportClient();
        client.Pages.Enqueue(Page("cursor-2", hasMore: true, Group("Phòng A"), Group("Phòng B")));
        var viewModel = CreateViewModel(client, SignedInAs(AppUserRole.Moderator));

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(ModerationQueueState.Content));
            Assert.That(viewModel.IsContentState, Is.True);
            Assert.That(viewModel.Items.Select(item => item.Title), Is.EqualTo(new[] { "Phòng A", "Phòng B" }));
            Assert.That(viewModel.QueueSummaryText, Is.EqualTo("2 nhóm tin đang có báo cáo"));
            Assert.That(viewModel.HasMore, Is.True);
            Assert.That(viewModel.IsBusy, Is.False);
            Assert.That(client.Requests, Has.Count.EqualTo(1));
            Assert.That(client.Requests[0].Limit, Is.EqualTo(20));
            Assert.That(client.Requests[0].Cursor, Is.Null);
        });
    }

    [Test]
    public async Task Load_AsAdmin_ShowsReportGroups()
    {
        var client = new FakeModerationReportClient();
        client.Pages.Enqueue(Page(null, hasMore: false, Group("Phòng A")));
        var viewModel = CreateViewModel(client, SignedInAs(AppUserRole.Admin));

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(ModerationQueueState.Content));
            Assert.That(viewModel.Items, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task Load_AsSignedOut_ShowsSignedOutWithoutCallingApi()
    {
        var client = new FakeModerationReportClient();
        var viewModel = CreateViewModel(client, new FakeTokenStore());

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(ModerationQueueState.SignedOut));
            Assert.That(viewModel.IsSignedOutState, Is.True);
            Assert.That(client.Requests, Is.Empty);
        });
    }

    [Test]
    public async Task Load_AsStudent_ShowsDeniedWithoutCallingApi()
    {
        var client = new FakeModerationReportClient();
        var viewModel = CreateViewModel(client, SignedInAs(AppUserRole.Student));

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(ModerationQueueState.Denied));
            Assert.That(viewModel.IsDeniedState, Is.True);
            Assert.That(client.Requests, Is.Empty);
        });
    }

    [Test]
    public async Task Load_WhenApiRejectsToken_ShowsSignedOut()
    {
        var client = new FakeModerationReportClient
        {
            ListException = new ApiException(HttpStatusCode.Unauthorized, "Unauthorized.", "unauthorized")
        };
        var viewModel = CreateViewModel(client, SignedInAs(AppUserRole.Moderator));

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.That(viewModel.State, Is.EqualTo(ModerationQueueState.SignedOut));
    }

    [Test]
    public async Task Load_WhenApiForbids_ShowsDenied()
    {
        var client = new FakeModerationReportClient
        {
            ListException = new ApiException(HttpStatusCode.Forbidden, "Forbidden.", "forbidden")
        };
        var viewModel = CreateViewModel(client, SignedInAs(AppUserRole.Moderator));

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.That(viewModel.State, Is.EqualTo(ModerationQueueState.Denied));
    }

    [Test]
    public async Task Load_WhenApiFails_ShowsErrorStateWithMessage()
    {
        var client = new FakeModerationReportClient { ListException = new HttpRequestException("offline") };
        var errorHandler = new FakeErrorHandler();
        var viewModel = CreateViewModel(
            client,
            SignedInAs(AppUserRole.Moderator),
            errorHandler: errorHandler);

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(ModerationQueueState.Error));
            Assert.That(viewModel.IsErrorState, Is.True);
            Assert.That(viewModel.HasMessage, Is.True);
            Assert.That(viewModel.IsBusy, Is.False);
            Assert.That(errorHandler.Errors, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task Load_WhenQueueIsEmpty_ShowsEmptyState()
    {
        var client = new FakeModerationReportClient();
        client.Pages.Enqueue(Page(null, hasMore: false));
        var viewModel = CreateViewModel(client, SignedInAs(AppUserRole.Moderator));

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(ModerationQueueState.Empty));
            Assert.That(viewModel.IsEmptyState, Is.True);
            Assert.That(viewModel.Items, Is.Empty);
        });
    }

    [Test]
    public async Task LoadMore_AppendsTheNextPageAndUsesCursor()
    {
        var client = new FakeModerationReportClient();
        client.Pages.Enqueue(Page("cursor-2", hasMore: true, Group("Phòng A")));
        client.Pages.Enqueue(Page(null, hasMore: false, Group("Phòng B")));
        var viewModel = CreateViewModel(client, SignedInAs(AppUserRole.Moderator));
        await viewModel.LoadCommand.ExecuteAsync(null);

        await viewModel.LoadMoreCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.Items.Select(item => item.Title), Is.EqualTo(new[] { "Phòng A", "Phòng B" }));
            Assert.That(viewModel.QueueSummaryText, Is.EqualTo("2 nhóm tin đang có báo cáo"));
            Assert.That(viewModel.HasMore, Is.False);
            Assert.That(client.Requests, Has.Count.EqualTo(2));
            Assert.That(client.Requests[1].Cursor, Is.EqualTo("cursor-2"));
        });
    }

    [Test]
    public async Task LoadMore_WithoutMorePages_DoesNotCallApi()
    {
        var client = new FakeModerationReportClient();
        client.Pages.Enqueue(Page(null, hasMore: false, Group("Phòng A")));
        var viewModel = CreateViewModel(client, SignedInAs(AppUserRole.Moderator));
        await viewModel.LoadCommand.ExecuteAsync(null);

        await viewModel.LoadMoreCommand.ExecuteAsync(null);

        Assert.That(client.Requests, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task LoadMore_SkipsGroupsThatWereAlreadyListed()
    {
        var listingId = Guid.NewGuid();
        var client = new FakeModerationReportClient();
        client.Pages.Enqueue(Page("cursor-2", hasMore: true, Group(listingId, "Phòng A")));
        client.Pages.Enqueue(Page(null, hasMore: false, Group(listingId, "Phòng A"), Group("Phòng B")));
        var viewModel = CreateViewModel(client, SignedInAs(AppUserRole.Moderator));
        await viewModel.LoadCommand.ExecuteAsync(null);

        await viewModel.LoadMoreCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.Items.Select(item => item.Title), Is.EqualTo(new[] { "Phòng A", "Phòng B" }));
            Assert.That(viewModel.QueueSummaryText, Is.EqualTo("2 nhóm tin đang có báo cáo"));
        });
    }

    [Test]
    public async Task OpenReview_WithGroup_NavigatesToReviewDashboard()
    {
        var client = new FakeModerationReportClient();
        client.Pages.Enqueue(Page(null, hasMore: false, Group("Phòng A")));
        var navigationService = new FakeNavigationService();
        var viewModel = CreateViewModel(
            client,
            SignedInAs(AppUserRole.Moderator),
            navigationService: navigationService);
        await viewModel.LoadCommand.ExecuteAsync(null);

        await viewModel.OpenReviewCommand.ExecuteAsync(viewModel.Items[0]);

        Assert.That(navigationService.ReviewRequests, Has.Count.EqualTo(1));
        Assert.That(navigationService.ReviewRequests[0].Title, Is.EqualTo("Phòng A"));
    }

    [Test]
    public async Task OpenReview_WithoutGroup_DoesNotNavigate()
    {
        var navigationService = new FakeNavigationService();
        var viewModel = CreateViewModel(
            new FakeModerationReportClient(),
            SignedInAs(AppUserRole.Moderator),
            navigationService: navigationService);

        await viewModel.OpenReviewCommand.ExecuteAsync(null);

        Assert.That(navigationService.ReviewRequests, Is.Empty);
    }

    [Test]
    public async Task SignIn_WhenInvoked_NavigatesToLogin()
    {
        var navigationService = new FakeNavigationService();
        var viewModel = CreateViewModel(
            new FakeModerationReportClient(),
            new FakeTokenStore(),
            navigationService: navigationService);

        await viewModel.SignInCommand.ExecuteAsync(null);

        Assert.That(navigationService.GoToLoginCount, Is.EqualTo(1));
    }

    [Test]
    public void ModerationReportGroupItem_FormatsReasonsStatusAndActiveClaim()
    {
        var now = new DateTime(2026, 11, 20, 10, 0, 0, DateTimeKind.Utc);
        var claimOwner = Guid.NewGuid();
        var group = new ModerationReportGroupDto(
            Guid.NewGuid(),
            "Phòng trọ trung tâm",
            ListingStatus.Hidden,
            3,
            [
                new ModerationReasonCountDto(ListingReportReason.Spam, 2),
                new ModerationReasonCountDto(ListingReportReason.Scam, 1)
            ],
            new DateTime(2026, 11, 19, 8, 0, 0, DateTimeKind.Utc),
            claimOwner,
            now.AddMinutes(10),
            [Guid.NewGuid()]);

        var item = new ModerationReportGroupItem(group, now);
        var expired = new ModerationReportGroupItem(group with { ClaimedUntilUtc = now.AddMinutes(-1) }, now);

        Assert.Multiple(() =>
        {
            Assert.That(item.Reasons.Select(reason => reason.Label), Is.EqualTo(new[] { "Spam", "Lừa đảo" }));
            Assert.That(item.Reasons.Select(reason => reason.CountText), Is.EqualTo(new[] { "×2", "×1" }));
            Assert.That(item.TotalReportsText, Is.EqualTo("3 báo cáo"));
            Assert.That(item.StatusText, Is.EqualTo("Đã ẩn"));
            Assert.That(item.IsHiddenOrRemovedListing, Is.True);
            Assert.That(item.IsPublishedListing, Is.False);
            Assert.That(item.HasActiveClaim, Is.True);
            Assert.That(item.ClaimText, Is.EqualTo("Đang được xử lý · còn 10 phút"));
            Assert.That(expired.HasActiveClaim, Is.False);
            Assert.That(expired.ClaimText, Is.EqualTo("Chưa có ai nhận xử lý"));
        });
    }

    private static ModerationReportsViewModel CreateViewModel(
        FakeModerationReportClient client,
        FakeTokenStore tokenStore,
        FakeNavigationService? navigationService = null,
        FakeErrorHandler? errorHandler = null)
        => new(
            client,
            new AuthService(null!, tokenStore),
            navigationService ?? new FakeNavigationService(),
            errorHandler ?? new FakeErrorHandler());

    private static FakeTokenStore SignedInAs(AppUserRole role)
        => new() { AccessToken = "test-token", Role = role };

    private static ModerationReportGroupDto Group(
        Guid listingId,
        string title,
        ListingStatus status = ListingStatus.Published)
        => new(
            listingId,
            title,
            status,
            2,
            [
                new ModerationReasonCountDto(ListingReportReason.Spam, 1),
                new ModerationReasonCountDto(ListingReportReason.Scam, 1)
            ],
            new DateTime(2026, 11, 20, 9, 0, 0, DateTimeKind.Utc),
            null,
            null,
            [Guid.NewGuid(), Guid.NewGuid()]);

    private static ModerationReportGroupDto Group(string title, ListingStatus status = ListingStatus.Published)
        => Group(Guid.NewGuid(), title, status);

    private static ModerationReportQueueDto Page(
        string? nextCursor,
        bool hasMore,
        params ModerationReportGroupDto[] items)
        => new(items, new PaginationInfo(20, nextCursor, hasMore));

    private sealed class FakeModerationReportClient : IModerationReportClient
    {
        public Queue<ModerationReportQueueDto> Pages { get; } = new();

        public List<(int Limit, string? Cursor)> Requests { get; } = [];

        public Exception? ListException { get; set; }

        public Task<ModerationReportQueueDto> GetReportQueueAsync(
            int limit = 20,
            string? cursor = null,
            CancellationToken cancellationToken = default)
        {
            Requests.Add((limit, cursor));

            if (ListException is { } exception)
            {
                return Task.FromException<ModerationReportQueueDto>(exception);
            }

            return Task.FromResult(Pages.Dequeue());
        }

        public Task<ModerationReportDetailDto> GetReportAsync(
            Guid reportId,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException("The report queue screen does not load report details.");

        public Task ClaimReportAsync(Guid reportId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException("The report queue screen does not claim reports.");

        public Task ReleaseReportAsync(Guid reportId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException("The report queue screen does not release reports.");

        public Task ResolveReportAsync(
            Guid reportId,
            ModerationResolutionAction action,
            string note,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException("The report queue screen does not resolve reports.");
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

    private sealed class FakeNavigationService : INavigationService
    {
        public int GoToLoginCount { get; private set; }

        public List<ModerationReportGroupItem> ReviewRequests { get; } = [];

        public Task GoToLoginAsync()
        {
            GoToLoginCount++;
            return Task.CompletedTask;
        }

        public Task GoToModerationReportReviewAsync(ModerationReportGroupItem group)
        {
            ReviewRequests.Add(group);
            return Task.CompletedTask;
        }

        public Task GoToRoomDetailAsync(Guid listingId)
            => throw new NotSupportedException("The report queue screen does not open room details.");

        public Task GoToRegisterAsync()
            => throw new NotSupportedException("The report queue screen does not open the registration screen.");

        public Task GoToRoleRootAsync(AppUserRole? role)
            => throw new NotSupportedException("The report queue screen does not open role roots.");

        public Task GoToListingEditorAsync(Guid? listingId = null)
            => throw new NotSupportedException("The report queue screen does not open the listing editor.");

        public Task GoToDirectionsAsync(
            double destinationLat,
            double destinationLng,
            double? originLat,
            double? originLng)
            => throw new NotSupportedException("The report queue screen does not open directions.");

        public Task GoToComparisonAsync()
            => throw new NotSupportedException("The report queue screen does not open room comparison.");

        public Task GoBackAsync()
            => throw new NotSupportedException("The report queue screen does not navigate back.");
    }
}