using Microsoft.Extensions.DependencyInjection;
using RoomToRentRadar.Abstractions.HouseRules;
using RoomToRentRadar.Abstractions.Rooms;
using RoomToRentRadar.Data;
using RoomToRentRadar.Infrastructure.DependencyInjection;
using RoomToRentRadar.Models;

namespace RoomToRentRadarUnitTests
{
    /// <summary>
    /// T12.1 (US12: house rules API) — data side, against a real temporary SQLite file with the ICTU seed
    /// (room 1 already has versions 1 and 2; rooms 2-7 have none). The HTTP side (401/403/404/409)
    /// is checked with RoomToRentRadar.Api.http.
    /// </summary>
    [TestFixture]
    [CancelAfter(10000)]
    public class HouseRuleTests
    {
        private ServiceProvider _provider = null!;
        private string _tempDbPath = null!;
        private IHouseRuleRepository _rules = null!;
        private IRoomListingRepository _rooms = null!;

        [SetUp]
        public void SetUp()
        {
            _tempDbPath = Path.Combine(Path.GetTempPath(), $"rtr_t121_{Guid.NewGuid():N}.db3");
            var services = new ServiceCollection();
            services.AddRentalInfrastructure($"Data Source={_tempDbPath}");
            services.AddSingleton<IHouseRuleRepository, HouseRuleRepository>();
            services.AddSingleton<IRoomListingRepository, RoomListingRepository>();
            _provider = services.BuildServiceProvider();
            _rules = _provider.GetRequiredService<IHouseRuleRepository>();
            _rooms = _provider.GetRequiredService<IRoomListingRepository>();
        }

        [TearDown]
        public void TearDown()
        {
            _provider?.Dispose();
            if (!string.IsNullOrEmpty(_tempDbPath) && File.Exists(_tempDbPath))
            {
                try { File.Delete(_tempDbPath); } catch (IOException) { /* SQLite may still hold the file */ }
            }
        }

        private static HouseRuleVersion Rules(int roomId, string quiet = "23:00 - 05:00") => new()
        {
            RoomId = roomId,
            QuietHours = quiet,
            GuestPolicy = "Khách báo trước",
            CookingRules = "Chỉ dùng bếp từ",
            ParkingRules = "1 xe máy mỗi phòng",
        };

        [Test]
        public async Task GetHistoryByRoomAsync_AC1_ReturnsAllFourRulesNewestVersionFirst()
        {
            var history = await _rules.GetHistoryByRoomAsync(1);

            Assert.That(history.Select(h => h.VersionNumber), Is.EqualTo(new[] { 2, 1 }));
            Assert.Multiple(() =>
            {
                Assert.That(history[0].QuietHours, Is.Not.Empty);
                Assert.That(history[0].GuestPolicy, Is.Not.Empty);
                Assert.That(history[0].CookingRules, Is.Not.Empty);
                Assert.That(history[0].ParkingRules, Is.Not.Empty);
            });
        }

        [TestCase(0)]
        [TestCase(-5)]
        [TestCase(2)]    // a seeded room that was never edited
        [TestCase(9999)] // no such room
        public async Task GetHistoryByRoomAsync_NoSavedVersions_ReturnsEmptyList(int roomId)
        {
            Assert.That(await _rules.GetHistoryByRoomAsync(roomId), Is.Empty);
        }

        [Test]
        public async Task SaveNewVersionAsync_AC3_AppendsNextVersionAndKeepsHistory()
        {
            var rules = Rules(1);

            int id = await _rules.SaveNewVersionAsync(rules);

            Assert.That(id, Is.GreaterThan(0));
            Assert.Multiple(() =>
            {
                Assert.That(rules.Id, Is.EqualTo(id));
                Assert.That(rules.VersionNumber, Is.EqualTo(3));
            });
            var history = await _rules.GetHistoryByRoomAsync(1);
            Assert.That(history.Select(h => h.VersionNumber), Is.EqualTo(new[] { 3, 2, 1 }));
            Assert.That(history[0].QuietHours, Is.EqualTo("23:00 - 05:00"));
        }

        [Test]
        public async Task SaveNewVersionAsync_AC3_RoomDetailShowsTheNewRulesImmediately()
        {
            await _rules.SaveNewVersionAsync(new HouseRuleVersion
            {
                RoomId = 3,
                QuietHours = "21:00 - 06:00",
                GuestPolicy = "Không khách qua đêm",
                CookingRules = "Không nấu ăn trong phòng",
                ParkingRules = "Gửi xe ở sân sau",
            });

            var room = await _rooms.GetByIdAsync(3);

            Assert.That(room, Is.Not.Null);
            Assert.Multiple(() =>
            {
                Assert.That(room!.QuietHours, Is.EqualTo("21:00 - 06:00"));
                Assert.That(room.GuestPolicy, Is.EqualTo("Không khách qua đêm"));
                Assert.That(room.CookingRules, Is.EqualTo("Không nấu ăn trong phòng"));
                Assert.That(room.ParkingRules, Is.EqualTo("Gửi xe ở sân sau"));
                Assert.That(room.RulesVersion, Is.EqualTo(2)); // the room started at version 1
            });
        }

        [Test]
        public async Task SaveNewVersionAsync_RoomNeverEdited_StartsAboveItsOwnRulesVersion()
        {
            var rules = Rules(2);

            await _rules.SaveNewVersionAsync(rules);

            var history = await _rules.GetHistoryByRoomAsync(2);
            Assert.That(history, Has.Count.EqualTo(1));
            Assert.That(rules.VersionNumber, Is.EqualTo(2));
        }

        [Test]
        public async Task SaveNewVersionAsync_VersionsOfDifferentRoomsDoNotMix()
        {
            await _rules.SaveNewVersionAsync(Rules(2));
            await _rules.SaveNewVersionAsync(Rules(2, "22:00 - 05:00"));
            await _rules.SaveNewVersionAsync(Rules(3));

            Assert.That((await _rules.GetHistoryByRoomAsync(2)).Select(h => h.VersionNumber), Is.EqualTo(new[] { 3, 2 }));
            Assert.That((await _rules.GetHistoryByRoomAsync(3)).Select(h => h.VersionNumber), Is.EqualTo(new[] { 2 }));
            Assert.That((await _rules.GetHistoryByRoomAsync(1)), Has.Count.EqualTo(2));
        }

        [Test]
        public async Task SaveNewVersionAsync_UnknownRoom_ReturnsZeroAndWritesNothing()
        {
            Assert.That(await _rules.SaveNewVersionAsync(Rules(9999)), Is.EqualTo(0));
            Assert.That(await _rules.GetHistoryByRoomAsync(9999), Is.Empty);
        }

        [Test]
        public async Task SaveNewVersionAsync_TrimsTheRules()
        {
            var rules = new HouseRuleVersion
            {
                RoomId = 2, QuietHours = "  22:00  ", GuestPolicy = " a ", CookingRules = " b ", ParkingRules = " c ",
            };

            await _rules.SaveNewVersionAsync(rules);

            var saved = (await _rules.GetHistoryByRoomAsync(2))[0];
            Assert.That((saved.QuietHours, saved.GuestPolicy, saved.CookingRules, saved.ParkingRules),
                Is.EqualTo(("22:00", "a", "b", "c")));
        }

        [Test]
        public async Task SaveNewVersionAsync_SavesAtTheSameTime_NeverShareAVersionNumber()
        {
            var saves = Enumerable.Range(0, 8).Select(n => Task.Run(() => _rules.SaveNewVersionAsync(Rules(4, $"{n}:00"))));
            await Task.WhenAll(saves);

            var versions = (await _rules.GetHistoryByRoomAsync(4)).Select(h => h.VersionNumber).ToList();

            Assert.That(versions, Is.EqualTo(Enumerable.Range(2, 8).Reverse()));
        }

        [Test]
        public void SaveNewVersionAsync_NullOrInvalidRoomId_Throws()
        {
            Assert.ThrowsAsync<ArgumentNullException>(() => _rules.SaveNewVersionAsync(null!));
            Assert.ThrowsAsync<ArgumentException>(() => _rules.SaveNewVersionAsync(Rules(0)));
        }
    }
}
