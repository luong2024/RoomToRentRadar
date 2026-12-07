using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using RoomToRentRadar;
using RoomToRentRadar.Data;
using RoomToRentRadar.Infrastructure.Persistence;
using RoomToRentRadar.Models;

namespace RoomToRentRadarUnitTests
{
    /// <summary>
    /// T09.2 SQLite repository tests for SaveListingAsync &amp; UpdateStatusAsync (US09 AC2 &amp; AC3).
    /// </summary>
    [TestFixture]
    public class RoomPublishTests
    {
        private string _dbPath = null!;
        private RentalDatabaseService _db = null!;
        private RoomListingRepository _repo = null!;

        [SetUp]
        public async Task SetUp()
        {
            _dbPath = Path.Combine(Path.GetTempPath(), $"rtr_publish_{Guid.NewGuid():N}.db3");
            _db = new RentalDatabaseService(NullLogger<RentalDatabaseService>.Instance, new DatabaseOptions($"Data Source={_dbPath}"));
            await _db.EnsureInitializedAsync();
            _repo = new RoomListingRepository(_db);
        }

        [TearDown]
        public void TearDown()
        {
            SqliteConnection.ClearAllPools();
            if (File.Exists(_dbPath))
                File.Delete(_dbPath);
        }

        [Test]
        public async Task SaveListingAsync_NewListing_ForcesPendingReviewAndUnverified()
        {
            var listing = new RoomListing
            {
                Title = "Phòng mới xây gần ICTU",
                Description = "Đầy đủ nội thất",
                MonthlyRent = 1_700_000m,
                Deposit = 1_700_000m,
                Area = 24,
                RoomType = "Phòng khép kín",
                Address = "Ngõ 20 Z115",
                LandlordId = 2,
                Status = Constants.ListingStatuses.Available, // Caller tries to bypass review
                IsVerified = true
            };

            var id = await _repo.SaveListingAsync(listing);

            Assert.That(id, Is.GreaterThan(0));
            Assert.That(listing.Status, Is.EqualTo(Constants.ListingStatuses.PendingReview));
            Assert.That(listing.IsVerified, Is.False);
        }

        [Test]
        public async Task UpdateStatusAsync_AdminApproves_UpdatesStatusAndVerification()
        {
            var listing = new RoomListing
            {
                Title = "Phòng chờ duyệt",
                MonthlyRent = 1_500_000m,
                Deposit = 1_500_000m,
                Area = 20,
                RoomType = "Phòng khép kín",
                Address = "Quyết Thắng",
                LandlordId = 2
            };

            var id = await _repo.SaveListingAsync(listing);
            var ok = await _repo.UpdateStatusAsync(id, Constants.ListingStatuses.Available, isVerified: true);

            Assert.That(ok, Is.True);

            var verified = await _repo.ListVerifiedRoomsAsync(0, 50);
            Assert.That(verified.Any(r => r.Id == id), Is.True);
        }

        [Test]
        public async Task UpdateStatusAsync_InvalidStatus_ReturnsFalse()
        {
            var ok = await _repo.UpdateStatusAsync(1, "InvalidStatus", false);
            Assert.That(ok, Is.False);
        }
    }
}
