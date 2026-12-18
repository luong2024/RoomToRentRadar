using System.Globalization;
using System.Net;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.PageModels.Base;
using RoomToRentRadar.Ports.Contracts.Requests.Notifications;
using RoomToRentRadar.Ports.Contracts.Responses.Notifications;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Navigation.Core;
using RoomToRentRadar.Services.Notifications.Core;

namespace RoomToRentRadarUnitTests.PageModels;

[TestFixture]
public class NotificationsPageModelTests
{
    private INotificationGateway _gateway = null!;
    private INotificationBadgeService _badgeService = null!;
    private INavigationService _navigation = null!;
    private ICampusSelectionService _campusSelection = null!;

    [SetUp]
    public void SetUp()
    {
        _gateway = Substitute.For<INotificationGateway>();
        _badgeService = Substitute.For<INotificationBadgeService>();
        _navigation = Substitute.For<INavigationService>();
        _campusSelection = Substitute.For<ICampusSelectionService>();
        _campusSelection.SelectedCampusId.Returns("ICTU");
    }

    [TearDown]
    public void TearDown()
    {
        LocalizedStrings.Instance.SetCulture(CultureInfo.GetCultureInfo("en-US"));
    }

    private static DateTime StableTodayUtc => DateTime.Today.AddHours(12).ToUniversalTime();

    private static NotificationDto MakeDto(
        string id,
        DateTime createdAtUtc,
        bool isRead = false,
        NotificationTargetType? targetType = NotificationTargetType.Room,
        string? targetId = "room-1") =>
        new(
            id,
            NotificationType.NewListingMatch,
            $"Title {id}",
            $"Body {id}",
            targetType,
            targetId,
            isRead,
            createdAtUtc);

    [Test]
    public async Task AppearAsync_GroupsTodayAndEarlierUpdatesBadgeAndContentState()
    {
        var todayUtc = StableTodayUtc;
        var earlierUtc = StableTodayUtc.AddDays(-2);
        _gateway.ListMyNotificationsAsync(1, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedNotifications(
                [MakeDto("n-today", todayUtc, isRead: false), MakeDto("n-old", earlierUtc, isRead: true)],
                TotalCount: 2,
                PageNumber: 1,
                PageSize: 20,
                UnreadCount: 1));

        var vm = BuildVm();
        await vm.AppearAsync();

        Assert.Multiple(() =>
        {
            Assert.That(vm.State, Is.EqualTo(ViewState.Content));
            Assert.That(vm.UnreadCount, Is.EqualTo(1));
            Assert.That(vm.HasUnreadNotifications, Is.True);
            Assert.That(vm.Groups, Has.Count.EqualTo(2));
            Assert.That(vm.Groups[0].Title, Is.EqualTo("Today"));
            Assert.That(vm.Groups[0].Select(x => x.Id), Is.EqualTo(new[] { "n-today" }));
            Assert.That(vm.Groups[1].Title, Is.EqualTo("Earlier"));
            Assert.That(vm.Groups[1].Select(x => x.Id), Is.EqualTo(new[] { "n-old" }));
        });
        _badgeService.Received(1).SetUnreadCount(1);
    }

    [Test]
    public async Task AppearAsync_EmptyAndNetworkFailures_SetExpectedViewStates()
    {
        _gateway.ListMyNotificationsAsync(1, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedNotifications([], TotalCount: 0, PageNumber: 1, PageSize: 20, UnreadCount: 0));
        var vm = BuildVm();
        await vm.AppearAsync();
        Assert.That(vm.State, Is.EqualTo(ViewState.Empty));

        _gateway.ListMyNotificationsAsync(1, 20, Arg.Any<CancellationToken>())
            .ThrowsAsync(new ApiException("offline", (HttpStatusCode)0, ApiErrorCodes.NetworkError, innerException: new HttpRequestException()));
        await vm.AppearAsync();
        Assert.That(vm.State, Is.EqualTo(ViewState.Error));
    }

    [Test]
    public async Task LoadMoreAndRetryLoadMore_AppendsPageTwo()
    {
        var todayUtc = StableTodayUtc;
        _gateway.ListMyNotificationsAsync(1, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedNotifications([MakeDto("n1", todayUtc)], TotalCount: 2, PageNumber: 1, PageSize: 20, UnreadCount: 2));
        _gateway.ListMyNotificationsAsync(2, 20, Arg.Any<CancellationToken>())
            .ThrowsAsync(new ApiException("offline", (HttpStatusCode)0, "NETWORK_ERROR"));

        var vm = BuildVm();
        await vm.AppearAsync();
        await vm.LoadMoreCommand.ExecuteAsync(null);
        Assert.That(vm.IsLoadMoreFailed, Is.True);

        _gateway.ListMyNotificationsAsync(2, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedNotifications([MakeDto("n2", todayUtc.AddDays(-1))], TotalCount: 2, PageNumber: 2, PageSize: 20, UnreadCount: 2));
        await vm.RetryLoadMoreCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(vm.IsLoadMoreFailed, Is.False);
            Assert.That(vm.Groups, Has.Count.EqualTo(2));
            Assert.That(vm.Groups.SelectMany(g => g).Select(i => i.Id), Is.EqualTo(new[] { "n1", "n2" }));
        });
    }

    [Test]
    public async Task OpenNotification_MarksUnreadAsReadAndDeepLinksByTargetType()
    {
        var todayUtc = StableTodayUtc;
        _gateway.ListMyNotificationsAsync(1, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedNotifications(
                [
                    MakeDto("n-room", todayUtc, false, NotificationTargetType.Room, "room-99"),
                    MakeDto("n-ss", todayUtc, false, NotificationTargetType.SavedSearch, "ss-1"),
                    MakeDto("n-chat", todayUtc, true, NotificationTargetType.Conversation, "conv-5")
                ],
                TotalCount: 3,
                PageNumber: 1,
                PageSize: 20,
                UnreadCount: 2));

        var vm = BuildVm();
        await vm.AppearAsync();

        var roomRow = vm.Groups[0][0];
        var ssRow = vm.Groups[0][1];
        var chatRow = vm.Groups[0][2];

        await vm.OpenNotificationCommand.ExecuteAsync(roomRow);
        Assert.Multiple(() =>
        {
            Assert.That(roomRow.IsRead, Is.True);
            Assert.That(vm.UnreadCount, Is.EqualTo(1));
        });
        _badgeService.Received(1).DecrementUnreadCount();
        await _gateway.Received(1).MarkNotificationsReadAsync(
            Arg.Is<MarkNotificationsReadRequest>(r => !r.All && r.Ids != null && r.Ids.SequenceEqual(new[] { "n-room" })),
            Arg.Any<CancellationToken>());
        await _navigation.Received(1).GoToAsync("room/detail?roomId=room-99&campusId=ICTU", null);

        await vm.OpenNotificationCommand.ExecuteAsync(ssRow);
        await _navigation.Received(1).GoToAsync(AppRoutes.SavedSearches, null);

        await vm.OpenNotificationCommand.ExecuteAsync(chatRow);
        await _navigation.Received(1).GoToAsync("chat/conversation?id=conv-5", null);
    }

    [Test]
    public async Task MarkAllRead_MarksEveryItemAndClearsUnreadCount()
    {
        var todayUtc = StableTodayUtc;
        _gateway.ListMyNotificationsAsync(1, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedNotifications(
                [MakeDto("n1", todayUtc, isRead: false), MakeDto("n2", todayUtc.AddDays(-2), isRead: false)],
                TotalCount: 2,
                PageNumber: 1,
                PageSize: 20,
                UnreadCount: 2));

        var vm = BuildVm();
        await vm.AppearAsync();

        await vm.MarkAllReadCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(vm.UnreadCount, Is.EqualTo(0));
            Assert.That(vm.HasUnreadNotifications, Is.False);
            Assert.That(vm.Groups.SelectMany(g => g).All(i => i.IsRead), Is.True);
        });
        await _gateway.Received(1).MarkNotificationsReadAsync(
            Arg.Is<MarkNotificationsReadRequest>(r => r.All && r.Ids == null),
            Arg.Any<CancellationToken>());
        _badgeService.Received(1).SetUnreadCount(0);
    }

    [Test]
    public async Task OnLanguageChanged_UpdatesGroupTitlesAndLabels()
    {
        var todayUtc = StableTodayUtc;
        _gateway.ListMyNotificationsAsync(1, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedNotifications([MakeDto("n1", todayUtc)], 1, 1, 20, 1));
        var vm = BuildVm();
        await vm.AppearAsync();

        LocalizedStrings.Instance.SetCulture(CultureInfo.GetCultureInfo("vi-VN"));

        Assert.Multiple(() =>
        {
            Assert.That(vm.TitleText, Is.EqualTo("Thông báo"));
            Assert.That(vm.MarkAllReadText, Is.EqualTo("Đọc tất cả"));
            Assert.That(vm.Groups[0].Title, Is.EqualTo("Hôm nay"));
        });
    }

    [Test]
    public async Task MarkAllRead_OfflineOrApiError_ShowsBannerAndKeepsUnreadState()
    {
        var todayUtc = StableTodayUtc;
        _gateway.ListMyNotificationsAsync(1, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedNotifications([MakeDto("n1", todayUtc, isRead: false)], 1, 1, 20, 1));
        var vm = BuildVm();
        await vm.AppearAsync();

        _gateway.MarkNotificationsReadAsync(Arg.Any<MarkNotificationsReadRequest>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new ApiException("offline", (HttpStatusCode)0, ApiErrorCodes.NetworkError, innerException: new HttpRequestException()));
        await vm.MarkAllReadCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(vm.HasBannerMessage, Is.True);
            Assert.That(vm.BannerMessage, Is.EqualTo(AppResources.GetString("Notifications_OfflineNotice")));
            Assert.That(vm.UnreadCount, Is.EqualTo(1));
            Assert.That(vm.Groups[0][0].IsRead, Is.False);
        });

        _gateway.MarkNotificationsReadAsync(Arg.Any<MarkNotificationsReadRequest>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new ApiException("server error", HttpStatusCode.InternalServerError, "INTERNAL_ERROR"));
        await vm.MarkAllReadCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(vm.HasBannerMessage, Is.True);
            Assert.That(vm.BannerMessage, Is.Not.EqualTo(AppResources.GetString("Notifications_OfflineNotice")));
            Assert.That(vm.UnreadCount, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task OpenNotification_WhenMarkReadFails_StillNavigatesToTarget()
    {
        var todayUtc = StableTodayUtc;
        _gateway.ListMyNotificationsAsync(1, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedNotifications(
                [MakeDto("n-room", todayUtc, isRead: false, NotificationTargetType.Room, "room-77")],
                1, 1, 20, 1));
        _gateway.MarkNotificationsReadAsync(Arg.Any<MarkNotificationsReadRequest>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new ApiException("offline", (HttpStatusCode)0, ApiErrorCodes.NetworkError, innerException: new HttpRequestException()));

        var vm = BuildVm();
        await vm.AppearAsync();

        await vm.OpenNotificationCommand.ExecuteAsync(vm.Groups[0][0]);

        await _navigation.Received(1).GoToAsync("room/detail?roomId=room-77&campusId=ICTU", null);
    }

    [Test]
    public async Task LoadMore_PreservesExistingGroupInstancesWhileAppendingItems()
    {
        var todayUtc = StableTodayUtc;
        _gateway.ListMyNotificationsAsync(1, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedNotifications(
                [MakeDto("n1", todayUtc)],
                TotalCount: 3,
                PageNumber: 1,
                PageSize: 20,
                UnreadCount: 3));
        _gateway.ListMyNotificationsAsync(2, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedNotifications(
                [MakeDto("n2", todayUtc.AddMinutes(-5)), MakeDto("n3", todayUtc.AddDays(-2))],
                TotalCount: 3,
                PageNumber: 2,
                PageSize: 20,
                UnreadCount: 3));

        var vm = BuildVm();
        await vm.AppearAsync();
        var todayGroupBefore = vm.Groups[0];

        await vm.LoadMoreCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(vm.Groups, Has.Count.EqualTo(2));
            Assert.That(vm.Groups[0], Is.SameAs(todayGroupBefore));
            Assert.That(vm.Groups[0].Select(x => x.Id), Is.EqualTo(new[] { "n1", "n2" }));
            Assert.That(vm.Groups[1].Select(x => x.Id), Is.EqualTo(new[] { "n3" }));
        });
    }

    // ----------------------------------------------------------------- T18.4 / US18 AC4 ReportResolved Deep-Link Tests

    [Test]
    public async Task OpenNotification_ReportResolvedWithReportTarget_MarksReadAndDeepLinksToMyReports_AndWarningWithNullTargetDoesNotNavigate()
    {
        // US18 AC4 / BR-RPT-08: tapping a ReportResolved notification deep-links to my-reports?reportId=...;
        // warning notifications (TargetType=null) mark read without navigating.
        var todayUtc = StableTodayUtc;
        var reporterNotif = new NotificationDto(
            Id: "n-rpt-resolved",
            Type: NotificationType.ReportResolved,
            Title: "Report reviewed",
            Body: "Your report against \"Landlord A\" has been reviewed and action was taken.",
            TargetType: NotificationTargetType.Report,
            TargetId: "rep-42",
            IsRead: false,
            CreatedAtUtc: todayUtc);

        var warningNotif = new NotificationDto(
            Id: "n-rpt-warning",
            Type: NotificationType.ReportResolved,
            Title: "Account moderation notice",
            Body: "A report regarding your account was upheld. Note: Please follow guidelines.",
            TargetType: null,
            TargetId: null,
            IsRead: false,
            CreatedAtUtc: todayUtc.AddMinutes(-5));

        _gateway.ListMyNotificationsAsync(1, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedNotifications([reporterNotif, warningNotif], TotalCount: 2, PageNumber: 1, PageSize: 20, UnreadCount: 2));

        var vm = BuildVm();
        await vm.AppearAsync();

        var reporterRow = vm.Groups[0][0];
        var warningRow = vm.Groups[0][1];

        await vm.OpenNotificationCommand.ExecuteAsync(reporterRow);
        Assert.Multiple(() =>
        {
            Assert.That(reporterRow.IsRead, Is.True);
            Assert.That(vm.UnreadCount, Is.EqualTo(1));
        });
        await _gateway.Received(1).MarkNotificationsReadAsync(
            Arg.Is<MarkNotificationsReadRequest>(r => !r.All && r.Ids != null && r.Ids.SequenceEqual(new[] { "n-rpt-resolved" })),
            Arg.Any<CancellationToken>());
        await _navigation.Received(1).GoToAsync("my-reports?reportId=rep-42", null);

        await vm.OpenNotificationCommand.ExecuteAsync(warningRow);
        Assert.Multiple(() =>
        {
            Assert.That(warningRow.IsRead, Is.True);
            Assert.That(vm.UnreadCount, Is.EqualTo(0));
        });
        _badgeService.Received(2).DecrementUnreadCount();
        await _navigation.Received(1).GoToAsync(Arg.Any<string>(), Arg.Any<IDictionary<string, object>?>());
    }

    private NotificationsPageModel BuildVm() =>
        new(_gateway, _badgeService, _navigation, _campusSelection);
}
