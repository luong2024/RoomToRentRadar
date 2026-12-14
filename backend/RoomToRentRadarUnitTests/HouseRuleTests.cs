using Microsoft.Extensions.DependencyInjection;
using RoomToRentRadar.Abstractions.HouseRules;
using RoomToRentRadar.Data;
using RoomToRentRadar.Infrastructure.DependencyInjection;
using HouseRuleVersion = RoomToRentRadar.Models.HouseRuleVersion;

namespace RoomToRentRadarUnitTests
{
    /// <summary>
    /// US12 / T12.1: kiểm thử đơn vị và tích hợp cho HouseRuleVersion và HouseRuleRepository (SQLite).
    /// </summary>
    [TestFixture]
    [CancelAfter(5000)]
    public class HouseRuleTests
    {
        private ServiceProvider _provider = null!;
        private string _tempDbPath = null!;
        private IHouseRuleRepository _repo = null!;

        [SetUp]
        public void SetUp()
        {
            _tempDbPath = Path.Combine(Path.GetTempPath(), $"rtr_t121_{Guid.NewGuid():N}.db3");
            var services = new ServiceCollection();
            services.AddRentalInfrastructure($"Data Source={_tempDbPath}");
            services.AddSingleton<IHouseRuleRepository, HouseRuleRepository>();
            _provider = services.BuildServiceProvider();

            _repo = _provider.GetRequiredService<IHouseRuleRepository>();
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

        [Test]
        public void HouseRuleVersion_Defaults_AreInitialized()
        {
            var model = new HouseRuleVersion();
            Assert.That(model.VersionNumber, Is.EqualTo(1));
            Assert.That(model.QuietHours, Is.Empty);
            Assert.That(model.GuestPolicy, Is.Empty);
            Assert.That(model.CookingRules, Is.Empty);
            Assert.That(model.ParkingRules, Is.Empty);
            Assert.That(model.UpdatedAt, Is.Not.Empty);
        }

        [Test]
        public async Task GetHistoryByRoomAsync_WhenNoRulesOrInvalidRoom_ReturnsEmpty()
        {
            Assert.That(await _repo.GetHistoryByRoomAsync(0), Is.Empty);
            Assert.That(await _repo.GetHistoryByRoomAsync(-1), Is.Empty);
            Assert.That(await _repo.GetHistoryByRoomAsync(9999), Is.Empty);
        }

        [Test]
        public async Task GetHistoryByRoomAsync_SeededRoom1_ReturnsNewestVersionFirst()
        {
            var seeded = await _repo.GetHistoryByRoomAsync(1);
            Assert.That(seeded, Has.Count.GreaterThanOrEqualTo(1));
            for (int i = 1; i < seeded.Count; i++)
            {
                Assert.That(seeded[i - 1].VersionNumber, Is.GreaterThanOrEqualTo(seeded[i].VersionNumber));
            }
        }

        [Test]
        public async Task SaveNewVersionAsync_IncrementsVersionAndPreservesHistory()
        {
            const int roomId = 901;
            var id1 = await _repo.SaveNewVersionAsync(new HouseRuleVersion
            {
                RoomId = roomId,
                QuietHours = " 22:00 - 06:00 ",
                GuestPolicy = " Không qua đêm ",
                CookingRules = " Được nấu ăn ",
                ParkingRules = " Gửi xe tầng 1 "
            });

            var id2 = await _repo.SaveNewVersionAsync(new HouseRuleVersion
            {
                RoomId = roomId,
                QuietHours = "23:00 - 06:00",
                GuestPolicy = "Báo chủ trọ trước 21:00",
                CookingRules = "Dùng bếp từ",
                ParkingRules = "Miễn phí 1 xe"
            });

            var id3 = await _repo.SaveNewVersionAsync(new HouseRuleVersion
            {
                RoomId = roomId,
                QuietHours = "22:30 - 06:00",
                GuestPolicy = "Tối đa 2 khách ban ngày",
                CookingRules = "Dùng bếp điện",
                ParkingRules = "Gửi xe có thẻ từ"
            });

            Assert.That(id1, Is.GreaterThan(0));
            Assert.That(id2, Is.GreaterThan(id1));
            Assert.That(id3, Is.GreaterThan(id2));

            var history = await _repo.GetHistoryByRoomAsync(roomId);
            Assert.That(history, Has.Count.EqualTo(3));
            Assert.That(history[0].VersionNumber, Is.EqualTo(3));
            Assert.That(history[0].QuietHours, Is.EqualTo("22:30 - 06:00"));
            Assert.That(history[1].VersionNumber, Is.EqualTo(2));
            Assert.That(history[2].VersionNumber, Is.EqualTo(1));
            Assert.That(history[2].QuietHours, Is.EqualTo("22:00 - 06:00"));
        }

        [Test]
        public async Task SaveNewVersionAsync_IsolatesVersionsPerRoom()
        {
            await _repo.SaveNewVersionAsync(new HouseRuleVersion
            {
                RoomId = 902,
                QuietHours = "22:00",
                GuestPolicy = "Phòng 902",
                CookingRules = "Bếp từ",
                ParkingRules = "Tầng 1"
            });

            await _repo.SaveNewVersionAsync(new HouseRuleVersion
            {
                RoomId = 903,
                QuietHours = "23:00",
                GuestPolicy = "Phòng 903",
                CookingRules = "Bếp ga mini",
                ParkingRules = "Sân trước"
            });

            var room1History = await _repo.GetHistoryByRoomAsync(902);
            var room2History = await _repo.GetHistoryByRoomAsync(903);

            Assert.That(room1History, Has.Count.EqualTo(1));
            Assert.That(room1History[0].VersionNumber, Is.EqualTo(1));
            Assert.That(room2History, Has.Count.EqualTo(1));
            Assert.That(room2History[0].VersionNumber, Is.EqualTo(1));
        }

        [Test]
        public void SaveNewVersionAsync_NullOrInvalidRoomId_Throws()
        {
            Assert.ThrowsAsync<ArgumentNullException>(() => _repo.SaveNewVersionAsync(null!));
            Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => _repo.SaveNewVersionAsync(new HouseRuleVersion
            {
                RoomId = 0,
                QuietHours = "22:00 - 06:00"
            }));
        }
    }
}
