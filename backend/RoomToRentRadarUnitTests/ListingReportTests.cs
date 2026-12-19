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
    /// T13.1 SQLite repository tests for ListingReportRepository (US13 AC2 &amp; AC3).
    /// </summary>
    [TestFixture]
    public class ListingReportTests
    {
        private string _dbPath = null!;
        private RentalDatabaseService _db = null!;
        private ListingReportRepository _repo = null!;

        [SetUp]
        public async Task SetUp()
        {
            _dbPath = Path.Combine(Path.GetTempPath(), $"rtr_reports_{Guid.NewGuid():N}.db3");
            _db = new RentalDatabaseService(NullLogger<RentalDatabaseService>.Instance, new DatabaseOptions($"Data Source={_dbPath}"));
            await _db.EnsureInitializedAsync();
            _repo = new ListingReportRepository(_db);
        }

        [TearDown]
        public void TearDown()
        {
            SqliteConnection.ClearAllPools();
            if (File.Exists(_dbPath))
                File.Delete(_dbPath);
        }

        [Test]
        public async Task SubmitReportAsync_ForcesPendingStatusAndPersistsToModerationQueue()
        {
            var report = new ListingReport
            {
                RoomId = 2,
                ReporterUserId = 1,
                Reason = "Sai giá thuê",
                Note = "Chủ trọ báo giá cao hơn tin đăng.",
                Status = Constants.ReportStatuses.Resolved // Caller should not bypass Pending queue
            };

            var id = await _repo.SubmitReportAsync(report);

            Assert.That(id, Is.GreaterThan(0));
            Assert.That(report.Status, Is.EqualTo(Constants.ReportStatuses.Pending));

            var pending = await _repo.ListPendingReportsAsync();
            Assert.That(pending.Any(r => r.Id == id && r.RoomId == 2 && r.Reason == "Sai giá thuê"), Is.True);
        }

        [Test]
        public async Task ListPendingReportsAsync_IncludesSeededPendingReport()
        {
            var pending = await _repo.ListPendingReportsAsync();
            Assert.That(pending.Count, Is.GreaterThanOrEqualTo(1));
            Assert.That(pending.All(r => r.Status == Constants.ReportStatuses.Pending), Is.True);
        }
    }
}
