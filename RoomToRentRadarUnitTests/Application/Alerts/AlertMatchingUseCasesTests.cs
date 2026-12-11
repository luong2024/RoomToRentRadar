using NSubstitute;
using RoomToRentRadar.Application.UseCases.Alerts;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.Ports.Inbound.UseCases.Alerts;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadarUnitTests.Application.Alerts;

[TestFixture]
public class AlertMatchingUseCasesTests
{
    private static readonly DateTime FixedNow = new(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);

    private IRoomRepository _roomRepo = null!;
    private ICampusRepository _campusRepo = null!;
    private IAlertMatchingQueryRepository _queryRepo = null!;
    private IAlertLogRepository _alertLogRepo = null!;
    private INotificationRepository _notificationRepo = null!;
    private IDeviceRegistrationRepository _deviceRepo = null!;
    private IUserRepository _userRepo = null!;
    private IPushNotificationPort _pushPort = null!;
    private IClock _clock = null!;

    [SetUp]
    public void SetUp()
    {
        _roomRepo = Substitute.For<IRoomRepository>();
        _campusRepo = Substitute.For<ICampusRepository>();
        _queryRepo = Substitute.For<IAlertMatchingQueryRepository>();
        _alertLogRepo = Substitute.For<IAlertLogRepository>();
        _notificationRepo = Substitute.For<INotificationRepository>();
        _deviceRepo = Substitute.For<IDeviceRegistrationRepository>();
        _userRepo = Substitute.For<IUserRepository>();
        _pushPort = Substitute.For<IPushNotificationPort>();
        _clock = Substitute.For<IClock>();
        _clock.UtcNow.Returns(FixedNow);
        _userRepo.GetByIdAsync("landlord-1", Arg.Any<CancellationToken>())
            .Returns(RoomToRentRadarUnitTests.Application.Admin.AdminModerationTestData.Landlord(
                "landlord-1", verified: true));

        _campusRepo.GetAllAsync(Arg.Any<CancellationToken>())
            .Returns([new Campus("ICTU", "ICTU", "ICTU", 21.5851, 105.8066, true, 1)]);
        _alertLogRepo.TryReserveAsync(
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<int>(), Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(callInfo => new AlertReservationResult(Reserved: true, WillPush: callInfo.ArgAt<bool>(2)));
        _deviceRepo.ListByUserIdsAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<string, IReadOnlyList<DeviceRegistration>>(StringComparer.Ordinal));
    }

    private void StubDevices(params DeviceRegistration[] devices)
    {
        var grouped = devices
            .GroupBy(d => d.UserId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<DeviceRegistration>)g.ToArray(), StringComparer.Ordinal);
        foreach (var (userId, list) in grouped)
        {
            _deviceRepo.ListByUserIdAsync(userId, Arg.Any<CancellationToken>()).Returns(list);
        }

        _deviceRepo.ListByUserIdsAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(grouped);
    }

    private static Room CreatePublishedRoom(string id = "room-1", long rentVnd = 2_000_000)
    {
        var room = Room.Create(
            landlordId: "landlord-1",
            title: "Phòng trọ mới gần ICTU",
            roomType: RoomType.BoardingRoom,
            monthlyRentVnd: rentVnd,
            depositVnd: rentVnd,
            areaM2: 20,
            addressLine: "12 Z115",
            ward: "Quyết Thắng",
            district: "TP. Thái Nguyên",
            latitude: 21.5855,
            longitude: 105.8070,
            utcNow: FixedNow.AddMinutes(-10));
        return room;
    }

    private static SavedSearch CreateSavedSearch(
        string id = "ss-1",
        string userId = "student-1",
        long maxRentVnd = 3_000_000,
        AlertState alertState = AlertState.Active)
    {
        var criteria = new SavedSearchCriteria("ICTU", null, maxRentVnd, null, null, [RoomType.BoardingRoom], 2.0, "distance", null);
        return SavedSearch.Create(id, userId, "Phòng gần ICTU", criteria, alertState, FixedNow.AddDays(-1));
    }

    [TestCase("vi", "Phòng mới phù hợp")]
    [TestCase("en", "New room matching")]
    public async Task MatchListing_MatchingSearchWithDevice_CreatesLocalizedNotificationAndSendsPush(
        string language,
        string expectedTitlePrefix)
    {
        var room = CreatePublishedRoom();
        var search = CreateSavedSearch();
        _roomRepo.GetByIdAsync(room.Id, Arg.Any<CancellationToken>()).Returns(room);
        _queryRepo.ListActiveSavedSearchesAsync(Arg.Any<CancellationToken>()).Returns([search]);
        _queryRepo.GetRecipientPreferencesAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<string, RecipientNotificationPreference>
            {
                [search.UserId] = new(search.UserId, language)
            });
        _alertLogRepo.CountPushedTodayAsync(search.Id, SavedSearch.GetAlertLocalDate(FixedNow), Arg.Any<CancellationToken>())
            .Returns(0);
        StubDevices(DeviceRegistration.Create(Guid.NewGuid(), search.UserId, "fcm-tok-1", DevicePlatform.Android, FixedNow));
        _pushPort.SendAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<PushMessage>(), Arg.Any<CancellationToken>())
            .Returns(new PushSendResult(1, Array.Empty<string>(), HasTransientFailure: false));

        var useCase = BuildMatchUseCase();
        var count = await useCase.ExecuteAsync(room.Id);

        Assert.That(count, Is.EqualTo(1));
        await _notificationRepo.Received(1).AddAsync(
            Arg.Is<Notification>(n =>
                n.Id.Length == 32 &&
                n.Id.All(char.IsAsciiHexDigitLower) &&
                n.UserId == search.UserId &&
                n.Type == NotificationType.NewListingMatch &&
                n.TargetType == NotificationTargetType.Room &&
                n.TargetId == room.Id &&
                n.Title.StartsWith(expectedTitlePrefix, StringComparison.Ordinal)),
            Arg.Any<CancellationToken>());
        await _pushPort.Received(1).SendAsync(
            Arg.Is<IReadOnlyList<string>>(t => t.SequenceEqual(new[] { "fcm-tok-1" })),
            Arg.Any<PushMessage>(),
            Arg.Any<CancellationToken>());
        await _alertLogRepo.Received(1).TryReserveAsync(
            search.Id, room.Id, canAttemptPush: true, SavedSearch.MaxDailyPushesPerSearch, SavedSearch.GetAlertLocalDate(FixedNow), FixedNow, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task MatchListing_DailyCapReached_SavesInboxOnlyWithWasPushedFalse()
    {
        var room = CreatePublishedRoom();
        var search = CreateSavedSearch();
        _roomRepo.GetByIdAsync(room.Id, Arg.Any<CancellationToken>()).Returns(room);
        _queryRepo.ListActiveSavedSearchesAsync(Arg.Any<CancellationToken>()).Returns([search]);
        _queryRepo.GetRecipientPreferencesAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<string, RecipientNotificationPreference>());
        _alertLogRepo.TryReserveAsync(
                search.Id, room.Id, Arg.Any<bool>(), Arg.Any<int>(), Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(new AlertReservationResult(Reserved: true, WillPush: false));
        StubDevices(DeviceRegistration.Create(Guid.NewGuid(), search.UserId, "fcm-tok-1", DevicePlatform.Android, FixedNow));

        var useCase = BuildMatchUseCase();
        var count = await useCase.ExecuteAsync(room.Id);

        Assert.That(count, Is.EqualTo(1));
        await _notificationRepo.Received(1).AddAsync(Arg.Any<Notification>(), Arg.Any<CancellationToken>());
        await _pushPort.DidNotReceiveWithAnyArgs().SendAsync(default!, default!, default);
        await _alertLogRepo.Received(1).TryReserveAsync(
            search.Id, room.Id, canAttemptPush: true, SavedSearch.MaxDailyPushesPerSearch, SavedSearch.GetAlertLocalDate(FixedNow), FixedNow, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task MatchListing_NoDeviceToken_SavesInboxOnlyWithWasPushedFalse()
    {
        var room = CreatePublishedRoom();
        var search = CreateSavedSearch();
        _roomRepo.GetByIdAsync(room.Id, Arg.Any<CancellationToken>()).Returns(room);
        _queryRepo.ListActiveSavedSearchesAsync(Arg.Any<CancellationToken>()).Returns([search]);
        _queryRepo.GetRecipientPreferencesAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<string, RecipientNotificationPreference>());
        _alertLogRepo.CountPushedTodayAsync(search.Id, Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(0);
        _deviceRepo.ListByUserIdAsync(search.UserId, Arg.Any<CancellationToken>()).Returns(Array.Empty<DeviceRegistration>());

        var useCase = BuildMatchUseCase();
        await useCase.ExecuteAsync(room.Id);

        await _notificationRepo.Received(1).AddAsync(Arg.Any<Notification>(), Arg.Any<CancellationToken>());
        await _pushPort.DidNotReceiveWithAnyArgs().SendAsync(default!, default!, default);
        await _alertLogRepo.Received(1).TryReserveAsync(
            search.Id, room.Id, canAttemptPush: false, SavedSearch.MaxDailyPushesPerSearch, Arg.Any<string>(), FixedNow, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task MatchListing_AlreadyAlerted_IsIdempotentAndSkips()
    {
        var room = CreatePublishedRoom();
        var search = CreateSavedSearch();
        _roomRepo.GetByIdAsync(room.Id, Arg.Any<CancellationToken>()).Returns(room);
        _queryRepo.ListActiveSavedSearchesAsync(Arg.Any<CancellationToken>()).Returns([search]);
        _queryRepo.GetRecipientPreferencesAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<string, RecipientNotificationPreference>());
        _deviceRepo.ListByUserIdAsync(search.UserId, Arg.Any<CancellationToken>()).Returns(Array.Empty<DeviceRegistration>());
        _alertLogRepo.TryReserveAsync(
                search.Id, room.Id, Arg.Any<bool>(), Arg.Any<int>(), Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(new AlertReservationResult(Reserved: false, WillPush: false));

        var useCase = BuildMatchUseCase();
        var count = await useCase.ExecuteAsync(room.Id);

        Assert.That(count, Is.EqualTo(0));
        await _notificationRepo.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
        await _pushPort.DidNotReceiveWithAnyArgs().SendAsync(default!, default!, default);
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task MatchListing_LandlordNotEligible_SkipsAlerts(bool locked)
    {
        // M5: never push a listing whose landlord lost verification or was locked after publishing.
        var room = CreatePublishedRoom();
        var search = CreateSavedSearch();
        _roomRepo.GetByIdAsync(room.Id, Arg.Any<CancellationToken>()).Returns(room);
        _queryRepo.ListActiveSavedSearchesAsync(Arg.Any<CancellationToken>()).Returns([search]);
        _userRepo.GetByIdAsync("landlord-1", Arg.Any<CancellationToken>())
            .Returns(RoomToRentRadarUnitTests.Application.Admin.AdminModerationTestData.Landlord(
                "landlord-1", verified: locked, isLockedByAdmin: locked));

        var count = await BuildMatchUseCase().ExecuteAsync(room.Id);

        Assert.That(count, Is.Zero);
        await _queryRepo.DidNotReceiveWithAnyArgs().ListActiveSavedSearchesAsync(default);
        await _notificationRepo.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
        await _pushPort.DidNotReceiveWithAnyArgs().SendAsync(default!, default!, default);
    }

    [Test]
    public async Task MatchListing_FcmReturnsInvalidToken_DeletesInvalidTokens()
    {
        var room = CreatePublishedRoom();
        var search = CreateSavedSearch();
        _roomRepo.GetByIdAsync(room.Id, Arg.Any<CancellationToken>()).Returns(room);
        _queryRepo.ListActiveSavedSearchesAsync(Arg.Any<CancellationToken>()).Returns([search]);
        _queryRepo.GetRecipientPreferencesAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<string, RecipientNotificationPreference>());
        StubDevices(
            DeviceRegistration.Create(Guid.NewGuid(), search.UserId, "stale-token", DevicePlatform.Android, FixedNow),
            DeviceRegistration.Create(Guid.NewGuid(), search.UserId, "good-token", DevicePlatform.Android, FixedNow));
        _pushPort.SendAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<PushMessage>(), Arg.Any<CancellationToken>())
            .Returns(new PushSendResult(1, ["stale-token"], HasTransientFailure: false));

        var useCase = BuildMatchUseCase();
        await useCase.ExecuteAsync(room.Id);

        await _deviceRepo.Received(1).DeleteByPushTokensAsync(
            Arg.Is<IReadOnlyCollection<string>>(t => t.SequenceEqual(new[] { "stale-token" })),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task MatchListing_FcmTransientOutage_DowngradesWasPushedToFalseAfterRetries()
    {
        var room = CreatePublishedRoom();
        var search = CreateSavedSearch();
        _roomRepo.GetByIdAsync(room.Id, Arg.Any<CancellationToken>()).Returns(room);
        _queryRepo.ListActiveSavedSearchesAsync(Arg.Any<CancellationToken>()).Returns([search]);
        _queryRepo.GetRecipientPreferencesAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<string, RecipientNotificationPreference>());
        StubDevices(DeviceRegistration.Create(Guid.NewGuid(), search.UserId, "tok-1", DevicePlatform.Android, FixedNow));
        _pushPort.SendAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<PushMessage>(), Arg.Any<CancellationToken>())
            .Returns(new PushSendResult(0, Array.Empty<string>(), HasTransientFailure: true));

        var useCase = BuildMatchUseCase();
        await useCase.ExecuteAsync(room.Id);

        await _notificationRepo.Received(1).AddAsync(Arg.Any<Notification>(), Arg.Any<CancellationToken>());
        await _alertLogRepo.Received(1).UpdateWasPushedAsync(search.Id, room.Id, false, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task SweepPublishedListings_MatchesEachRecentlyPublishedRoom()
    {
        _queryRepo.ListRecentlyPublishedRoomIdsAsync(FixedNow.AddMinutes(-30), Arg.Any<CancellationToken>())
            .Returns(["room-a", "room-b"]);
        var innerMatch = Substitute.For<IMatchListingAlertsUseCase>();
        innerMatch.ExecuteAsync("room-a", Arg.Any<CancellationToken>()).Returns(2);
        innerMatch.ExecuteAsync("room-b", Arg.Any<CancellationToken>()).Returns(1);

        var sweep = new SweepPublishedListingAlertsUseCase(_queryRepo, innerMatch, _clock);
        var total = await sweep.ExecuteAsync();

        Assert.That(total, Is.EqualTo(3));
        await innerMatch.Received(1).ExecuteAsync("room-a", Arg.Any<CancellationToken>());
        await innerMatch.Received(1).ExecuteAsync("room-b", Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task MatchListing_MultipleSearchesSameUser_PrefetchesDevicesOnceAndUsesAtomicQuota()
    {
        var room = CreatePublishedRoom();
        var s1 = CreateSavedSearch(id: "ss-1", userId: "student-1");
        var s2 = CreateSavedSearch(id: "ss-2", userId: "student-1");
        _roomRepo.GetByIdAsync(room.Id, Arg.Any<CancellationToken>()).Returns(room);
        _queryRepo.ListActiveSavedSearchesAsync(Arg.Any<CancellationToken>()).Returns([s1, s2]);
        _queryRepo.GetRecipientPreferencesAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<string, RecipientNotificationPreference>());
        StubDevices(DeviceRegistration.Create(Guid.NewGuid(), "student-1", "tok-1", DevicePlatform.Android, FixedNow));
        _pushPort.SendAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<PushMessage>(), Arg.Any<CancellationToken>())
            .Returns(new PushSendResult(1, Array.Empty<string>(), HasTransientFailure: false));

        var useCase = BuildMatchUseCase();
        var count = await useCase.ExecuteAsync(room.Id);

        Assert.That(count, Is.EqualTo(2));
        await _deviceRepo.Received(1).ListByUserIdsAsync(
            Arg.Is<IReadOnlyCollection<string>>(ids => ids.SequenceEqual(new[] { "student-1" })),
            Arg.Any<CancellationToken>());
        await _deviceRepo.DidNotReceiveWithAnyArgs().ListByUserIdAsync(default!, default);
        await _alertLogRepo.DidNotReceiveWithAnyArgs().CountPushedTodayAsync(default!, default!, default);
    }

    [Test]
    public void SavedSearch_GetAlertLocalDate_RollsOverAtVietnamMidnight()
    {
        var beforeMidnightVn = new DateTime(2026, 12, 1, 16, 59, 59, DateTimeKind.Utc);
        var atMidnightVn = new DateTime(2026, 12, 1, 17, 0, 0, DateTimeKind.Utc);

        Assert.Multiple(() =>
        {
            Assert.That(SavedSearch.GetAlertLocalDate(beforeMidnightVn), Is.EqualTo("2026-12-01"));
            Assert.That(SavedSearch.GetAlertLocalDate(atMidnightVn), Is.EqualTo("2026-12-02"));
        });
    }

    [Test]
    public async Task SweepPublishedListings_UsesConfiguredLookbackWindow()
    {
        _queryRepo.ListRecentlyPublishedRoomIdsAsync(FixedNow.AddMinutes(-15), Arg.Any<CancellationToken>())
            .Returns(["room-custom"]);
        var innerMatch = Substitute.For<IMatchListingAlertsUseCase>();
        innerMatch.ExecuteAsync("room-custom", Arg.Any<CancellationToken>()).Returns(1);

        var sweep = new SweepPublishedListingAlertsUseCase(
            _queryRepo,
            innerMatch,
            _clock,
            new AlertSweepOptions(TimeSpan.FromMinutes(15)));
        var total = await sweep.ExecuteAsync();

        Assert.That(total, Is.EqualTo(1));
        await _queryRepo.Received(1).ListRecentlyPublishedRoomIdsAsync(FixedNow.AddMinutes(-15), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task MatchListing_MultipleSearchesAndTransientOutage_SavesAllInboxNotificationsBeforePushRetriesComplete()
    {
        var room = CreatePublishedRoom();
        var s1 = CreateSavedSearch(id: "ss-1", userId: "student-1");
        var s2 = CreateSavedSearch(id: "ss-2", userId: "student-2");
        _roomRepo.GetByIdAsync(room.Id, Arg.Any<CancellationToken>()).Returns(room);
        _queryRepo.ListActiveSavedSearchesAsync(Arg.Any<CancellationToken>()).Returns([s1, s2]);
        _queryRepo.GetRecipientPreferencesAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<string, RecipientNotificationPreference>());
        StubDevices(
            DeviceRegistration.Create(Guid.NewGuid(), "student-1", "tok-1", DevicePlatform.Android, FixedNow),
            DeviceRegistration.Create(Guid.NewGuid(), "student-2", "tok-2", DevicePlatform.Android, FixedNow));

        var timeline = new List<string>();
        _notificationRepo.AddAsync(Arg.Any<Notification>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                lock (timeline)
                {
                    timeline.Add($"inbox:{callInfo.Arg<Notification>().UserId}");
                }

                return Task.CompletedTask;
            });

        _pushPort.SendAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<PushMessage>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                lock (timeline)
                {
                    timeline.Add($"push:{string.Join(',', callInfo.Arg<IReadOnlyList<string>>())}");
                }

                return Task.FromResult(new PushSendResult(0, Array.Empty<string>(), HasTransientFailure: true));
            });

        var useCase = new MatchListingAlertsUseCase(
            _roomRepo,
            _campusRepo,
            _queryRepo,
            _alertLogRepo,
            _notificationRepo,
            _deviceRepo,
            _userRepo,
            _pushPort,
            _clock,
            new PushRetryOptions([TimeSpan.FromMilliseconds(50)]));

        var count = await useCase.ExecuteAsync(room.Id);

        Assert.Multiple(() =>
        {
            Assert.That(count, Is.EqualTo(2));
            Assert.That(timeline.Take(2), Is.EquivalentTo(new[] { "inbox:student-1", "inbox:student-2" }));
        });
    }

    [Test]
    public async Task MatchListing_CancelledDuringRetryDelay_DowngradesWasPushedToFalse()
    {
        var room = CreatePublishedRoom();
        var search = CreateSavedSearch();
        _roomRepo.GetByIdAsync(room.Id, Arg.Any<CancellationToken>()).Returns(room);
        _queryRepo.ListActiveSavedSearchesAsync(Arg.Any<CancellationToken>()).Returns([search]);
        _queryRepo.GetRecipientPreferencesAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<string, RecipientNotificationPreference>());
        StubDevices(DeviceRegistration.Create(Guid.NewGuid(), search.UserId, "tok-1", DevicePlatform.Android, FixedNow));

        using var cts = new CancellationTokenSource();
        _pushPort.SendAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<PushMessage>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                cts.CancelAfter(30);
                return Task.FromResult(new PushSendResult(0, Array.Empty<string>(), HasTransientFailure: true));
            });

        var useCase = new MatchListingAlertsUseCase(
            _roomRepo,
            _campusRepo,
            _queryRepo,
            _alertLogRepo,
            _notificationRepo,
            _deviceRepo,
            _userRepo,
            _pushPort,
            _clock,
            new PushRetryOptions([TimeSpan.FromSeconds(10)]));

        Assert.CatchAsync<OperationCanceledException>(
            async () => await useCase.ExecuteAsync(room.Id, cts.Token));

        await _alertLogRepo.Received(1).UpdateWasPushedAsync(search.Id, room.Id, false, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task MatchListing_MultipleSearchesWithInvalidTokensAndFailures_BatchesTokenCleanupAndDowngradesAll()
    {
        var room = CreatePublishedRoom();
        var s1 = CreateSavedSearch(id: "ss-1", userId: "student-1");
        var s2 = CreateSavedSearch(id: "ss-2", userId: "student-2");
        _roomRepo.GetByIdAsync(room.Id, Arg.Any<CancellationToken>()).Returns(room);
        _queryRepo.ListActiveSavedSearchesAsync(Arg.Any<CancellationToken>()).Returns([s1, s2]);
        _queryRepo.GetRecipientPreferencesAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<string, RecipientNotificationPreference>());
        StubDevices(
            DeviceRegistration.Create(Guid.NewGuid(), "student-1", "stale-tok", DevicePlatform.Android, FixedNow),
            DeviceRegistration.Create(Guid.NewGuid(), "student-2", "fail-tok", DevicePlatform.Android, FixedNow));

        _pushPort.SendAsync(
                Arg.Is<IReadOnlyList<string>>(t => t.Contains("stale-tok")),
                Arg.Any<PushMessage>(),
                Arg.Any<CancellationToken>())
            .Returns(new PushSendResult(0, ["stale-tok"], HasTransientFailure: false));
        _pushPort.SendAsync(
                Arg.Is<IReadOnlyList<string>>(t => t.Contains("fail-tok")),
                Arg.Any<PushMessage>(),
                Arg.Any<CancellationToken>())
            .Returns(new PushSendResult(0, Array.Empty<string>(), HasTransientFailure: true));

        var useCase = BuildMatchUseCase();
        var count = await useCase.ExecuteAsync(room.Id);

        Assert.That(count, Is.EqualTo(2));
        await _deviceRepo.Received(1).DeleteByPushTokensAsync(
            Arg.Is<IReadOnlyCollection<string>>(t => t.Count == 1 && t.Contains("stale-tok")),
            Arg.Any<CancellationToken>());
        await _alertLogRepo.Received(1).UpdateWasPushedAsync("ss-1", room.Id, false, Arg.Any<CancellationToken>());
        await _alertLogRepo.Received(1).UpdateWasPushedAsync("ss-2", room.Id, false, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task MatchListing_CancelledBeforeAllQueuedDispatchesStart_DowngradesEveryUnpushedReservation()
    {
        var room = CreatePublishedRoom();
        var searches = Enumerable.Range(1, 6)
            .Select(i => CreateSavedSearch(id: $"ss-{i}", userId: $"student-{i}"))
            .ToArray();
        _roomRepo.GetByIdAsync(room.Id, Arg.Any<CancellationToken>()).Returns(room);
        _queryRepo.ListActiveSavedSearchesAsync(Arg.Any<CancellationToken>()).Returns(searches);
        _queryRepo.GetRecipientPreferencesAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<string, RecipientNotificationPreference>());
        StubDevices(searches
            .Select(s => DeviceRegistration.Create(Guid.NewGuid(), s.UserId, $"tok-{s.UserId}", DevicePlatform.Android, FixedNow))
            .ToArray());

        using var cts = new CancellationTokenSource();
        var startedCount = 0;
        _pushPort.SendAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<PushMessage>(), Arg.Any<CancellationToken>())
            .Returns(async callInfo =>
            {
                if (Interlocked.Increment(ref startedCount) == 1)
                {
                    cts.CancelAfter(30);
                }

                await Task.Delay(5, callInfo.ArgAt<CancellationToken>(2));
                return new PushSendResult(0, Array.Empty<string>(), HasTransientFailure: true);
            });

        var useCase = new MatchListingAlertsUseCase(
            _roomRepo,
            _campusRepo,
            _queryRepo,
            _alertLogRepo,
            _notificationRepo,
            _deviceRepo,
            _userRepo,
            _pushPort,
            _clock,
            new PushRetryOptions([TimeSpan.FromSeconds(10)]));

        Assert.CatchAsync<OperationCanceledException>(
            async () => await useCase.ExecuteAsync(room.Id, cts.Token));

        foreach (var search in searches)
        {
            await _alertLogRepo.Received(1).UpdateWasPushedAsync(search.Id, room.Id, false, Arg.Any<CancellationToken>());
        }
    }

    private MatchListingAlertsUseCase BuildMatchUseCase() =>
        new(
            _roomRepo,
            _campusRepo,
            _queryRepo,
            _alertLogRepo,
            _notificationRepo,
            _deviceRepo,
            _userRepo,
            _pushPort,
            _clock);
}
