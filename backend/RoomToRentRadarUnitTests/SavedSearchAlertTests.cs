using Microsoft.Extensions.DependencyInjection;
using RoomToRentRadar;
using RoomToRentRadar.Abstractions.Alerts;
using RoomToRentRadar.Data;
using RoomToRentRadar.Infrastructure.DependencyInjection;
using RoomToRentRadar.Models;

namespace RoomToRentRadarUnitTests
{
    /// <summary>
    /// Comprehensive Unit &amp; SQLite Integration Test Suite for Task T08.1 (US08 — New-listing alerts).
    /// Strictly validates Acceptance Criteria AC1–AC4 against a temporary SQLite database.
    /// </summary>
    [TestFixture]
    [CancelAfter(5000)]
    public class SavedSearchAlertTests
    {
        private ServiceProvider _provider = null!;
        private string _tempDbPath = null!;
        private SavedSearchAlertRepository _alertRepo = null!;

        [SetUp]
        public void SetUp()
        {
            _tempDbPath = Path.Combine(Path.GetTempPath(), $"rtr_t081_{Guid.NewGuid():N}.db3");

            var services = new ServiceCollection();
            services.AddRentalInfrastructure($"Data Source={_tempDbPath}");
            services.AddSingleton<SavedSearchAlertRepository>();
            services.AddSingleton<ISavedSearchAlertRepository>(sp => sp.GetRequiredService<SavedSearchAlertRepository>());

            _provider = services.BuildServiceProvider();
            _alertRepo = _provider.GetRequiredService<SavedSearchAlertRepository>();
        }

        [TearDown]
        public void TearDown()
        {
            _provider?.Dispose();
            if (!string.IsNullOrEmpty(_tempDbPath) && File.Exists(_tempDbPath))
            {
                try { File.Delete(_tempDbPath); } catch (IOException) { /* SQLite may still hold lock */ }
            }
        }

        [Test]
        public async Task SaveAlertAsync_AC1_InsertsAndListsAlertsIsolatedByUser()
        {
            var alertUser1 = new SavedSearchAlert
            {
                UserId = 1,
                Name = "Phòng gần cổng ICTU < 1.8tr",
                MinPrice = 1000000m,
                MaxPrice = 1800000m,
                MinArea = 18,
                MaxDistanceKm = 1.2,
                RoomType = "Phòng khép kín",
                IsEnabled = true
            };
            var alertUser2 = new SavedSearchAlert
            {
                UserId = 2,
                Name = "Chung cư mini Tân Thịnh",
                MaxPrice = 2500000m,
                IsEnabled = true
            };

            int id1 = await _alertRepo.SaveAlertAsync(alertUser1);
            int id2 = await _alertRepo.SaveAlertAsync(alertUser2);

            Assert.That(id1, Is.GreaterThan(0));
            Assert.That(id2, Is.GreaterThan(0));

            var user1Alerts = await _alertRepo.ListByUserAsync(1);
            Assert.That(user1Alerts.Any(a => a.Id == id1 && a.Name == alertUser1.Name), Is.True);
            Assert.That(user1Alerts.Any(a => a.Id == id2), Is.False, "Alerts must be isolated per user.");
        }

        [Test]
        public async Task SaveAlertAsync_AC1_UpdatesExistingAlertCriteria()
        {
            var alert = new SavedSearchAlert
            {
                UserId = 1,
                Name = "Tìm trọ ban đầu",
                MaxPrice = 1500000m,
                IsEnabled = true
            };

            int id = await _alertRepo.SaveAlertAsync(alert);
            alert.Name = "Tìm trọ đã cập nhật";
            alert.MaxPrice = 2000000m;
            alert.MinArea = 20;

            int updatedId = await _alertRepo.SaveAlertAsync(alert);
            Assert.That(updatedId, Is.EqualTo(id));

            var reloaded = await _alertRepo.GetByIdAsync(id);
            Assert.That(reloaded, Is.Not.Null);
            Assert.That(reloaded!.Name, Is.EqualTo("Tìm trọ đã cập nhật"));
            Assert.That(reloaded.MaxPrice, Is.EqualTo(2000000m));
            Assert.That(reloaded.MinArea, Is.EqualTo(20));
        }

        [Test]
        public async Task ToggleAndDeleteAlertAsync_AC3_PausesResumesAndDeletesAlert()
        {
            var alert = new SavedSearchAlert
            {
                UserId = 1,
                Name = "Cảnh báo có thể tạm dừng",
                MaxPrice = 1700000m,
                IsEnabled = true
            };
            int id = await _alertRepo.SaveAlertAsync(alert);

            bool paused = await _alertRepo.ToggleAlertAsync(id, false);
            Assert.That(paused, Is.True);
            var afterPause = await _alertRepo.GetByIdAsync(id);
            Assert.That(afterPause!.IsEnabled, Is.False);

            bool resumed = await _alertRepo.ToggleAlertAsync(id, true);
            Assert.That(resumed, Is.True);
            var afterResume = await _alertRepo.GetByIdAsync(id);
            Assert.That(afterResume!.IsEnabled, Is.True);

            bool deleted = await _alertRepo.DeleteAlertAsync(id);
            Assert.That(deleted, Is.True);
            Assert.That(await _alertRepo.GetByIdAsync(id), Is.Null);
        }

        private static RoomListing PublishedRoom(int id, DateTimeOffset publishedAt, decimal rent = 1500000m) => new()
        {
            Id = id,
            MonthlyRent = rent,
            Status = Constants.ListingStatuses.Available,
            IsVerified = true,
            UpdatedAt = publishedAt.ToString("O")
        };

        private async Task<int> SaveCheapRoomAlertAsync(int userId) =>
            await _alertRepo.SaveAlertAsync(new SavedSearchAlert { UserId = userId, Name = "Dưới 1.8tr", MaxPrice = 1800000m });

        [Test]
        public async Task SyncNotificationsAsync_AC2_NotifiesOnlyNewMatchingRoomsOnceAndTracksUnread()
        {
            await SaveCheapRoomAlertAsync(1);
            var now = DateTimeOffset.UtcNow.AddMinutes(10);
            var rooms = new[]
            {
                PublishedRoom(1, now.AddDays(-30)),
                PublishedRoom(2, now.AddMinutes(-1)),
                PublishedRoom(3, now.AddMinutes(-1), rent: 3000000m)
            };

            await _alertRepo.SyncNotificationsAsync(1, rooms, now);
            await _alertRepo.SyncNotificationsAsync(1, rooms, now);

            var items = await _alertRepo.ListNotificationsAsync(1);
            Assert.That(items.Select(i => i.RoomId), Is.EqualTo(new[] { 2 }));
            Assert.That(items.Count(i => !i.IsRead), Is.EqualTo(1));
            Assert.That(await _alertRepo.ListNotificationsAsync(2), Is.Empty);

            await _alertRepo.MarkAllReadAsync(1);
            Assert.That((await _alertRepo.ListNotificationsAsync(1)).All(i => i.IsRead), Is.True);
        }

        [Test]
        public async Task SyncNotificationsAsync_AC4_SendsAtMostThreePerDayAndContinuesNextDay()
        {
            int id = await SaveCheapRoomAlertAsync(1);
            // 05:00 UTC is midday in Vietnam, so one hour later is still the same day.
            var now = new DateTimeOffset(DateTime.UtcNow.Date.AddDays(1).AddHours(5), TimeSpan.Zero);
            var rooms = Enumerable.Range(1, 5).Select(n => PublishedRoom(n, now.AddMinutes(-10 + n))).ToArray();

            await _alertRepo.SyncNotificationsAsync(1, rooms, now);
            await _alertRepo.SyncNotificationsAsync(1, rooms, now.AddHours(1));
            Assert.That(await _alertRepo.ListNotificationsAsync(1), Has.Count.EqualTo(3));
            Assert.That((await _alertRepo.GetByIdAsync(id))!.AlertsSentToday, Is.EqualTo(3));

            await _alertRepo.SyncNotificationsAsync(1, rooms, now.AddDays(1));
            Assert.That(await _alertRepo.ListNotificationsAsync(1), Has.Count.EqualTo(5));
            Assert.That((await _alertRepo.GetByIdAsync(id))!.AlertsSentToday, Is.EqualTo(2));
        }

        [Test]
        public async Task SyncNotificationsAsync_AC3_PausedAlertGetsNothingAndDeleteRemovesNotifications()
        {
            int id = await SaveCheapRoomAlertAsync(1);
            var now = DateTimeOffset.UtcNow.AddMinutes(10);
            var rooms = new[] { PublishedRoom(1, now.AddMinutes(-1)) };

            await _alertRepo.ToggleAlertAsync(id, false);
            await _alertRepo.SyncNotificationsAsync(1, rooms, now);
            Assert.That(await _alertRepo.ListNotificationsAsync(1), Is.Empty);

            await _alertRepo.ToggleAlertAsync(id, true);
            await _alertRepo.SyncNotificationsAsync(1, rooms, now);
            Assert.That(await _alertRepo.ListNotificationsAsync(1), Has.Count.EqualTo(1));

            await _alertRepo.DeleteAlertAsync(id);
            Assert.That(await _alertRepo.ListNotificationsAsync(1), Is.Empty);
        }
        [Test]
        public void MatchesListing_AC2_ExcludesUnverifiedOrUnavailableListings()
        {
            var alert = new SavedSearchAlert
            {
                UserId = 1,
                Name = "Any room",
                MaxPrice = 3000000m,
                IsEnabled = true
            };

            var unverified = new RoomListing
            {
                MonthlyRent = 1500000m,
                Status = Constants.ListingStatuses.Available,
                IsVerified = false
            };

            var unavailable = new RoomListing
            {
                MonthlyRent = 1500000m,
                Status = Constants.ListingStatuses.Unavailable,
                IsVerified = true
            };

            Assert.That(SavedSearchAlertRepository.MatchesListing(alert, unverified), Is.False);
            Assert.That(SavedSearchAlertRepository.MatchesListing(alert, unavailable), Is.False);
        }
    }
}
