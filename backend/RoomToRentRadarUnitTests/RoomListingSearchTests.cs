using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using RoomToRentRadar;
using RoomToRentRadar.Abstractions.Rooms;
using RoomToRentRadar.Data;
using RoomToRentRadar.Infrastructure.DependencyInjection;
using RoomToRentRadar.Models;

namespace RoomToRentRadarUnitTests
{
    /// <summary>
    /// Comprehensive Unit &amp; Performance Test Suite for Task T05.1 (US05 — Search rooms by filters).
    /// Validates Acceptance Criteria AC1–AC4 directly against a temporary SQLite database.
    /// </summary>
    [TestFixture]
    [CancelAfter(5000)]
    public class RoomListingSearchTests
    {
        private ServiceProvider _provider = null!;
        private string _tempDbPath = null!;
        private IRoomListingRepository _repo = null!;

        [SetUp]
        public void SetUp()
        {
            _tempDbPath = Path.Combine(Path.GetTempPath(), $"rtr_t051_{Guid.NewGuid():N}.db3");

            var services = new ServiceCollection();
            services.AddRentalInfrastructure($"Data Source={_tempDbPath}");
            services.AddSingleton<IRoomListingRepository, RoomListingRepository>();
            _provider = services.BuildServiceProvider();
            _repo = _provider.GetRequiredService<IRoomListingRepository>();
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
        public async Task SearchAsync_AC1_PriceRangeFilter_ReturnsRoomsWithinBudget()
        {
            var criteria = new RoomFilterCriteria
            {
                MinPrice = 1000000m,
                MaxPrice = 2000000m
            };

            var results = await _repo.SearchAsync(criteria);

            Assert.That(results, Is.Not.Empty);
            Assert.That(results.All(r =>
                r.MonthlyRent >= 1000000m &&
                r.MonthlyRent <= 2000000m &&
                r.IsVerified &&
                r.Status == Constants.ListingStatuses.Available), Is.True);
        }

        [Test]
        public async Task SearchAsync_AC1_AreaRangeFilter_ReturnsRoomsWithinAreaBounds()
        {
            var criteria = new RoomFilterCriteria
            {
                MinArea = 18,
                MaxArea = 25
            };

            var results = await _repo.SearchAsync(criteria);

            Assert.That(results, Is.Not.Empty);
            Assert.That(results.All(r => r.Area >= 18 && r.Area <= 25), Is.True);
        }

        [Test]
        public async Task SearchAsync_AC1_RoomTypeFilter_MatchesCaseInsensitively()
        {
            var criteria = new RoomFilterCriteria
            {
                RoomType = "phòng khép kín"
            };

            var results = await _repo.SearchAsync(criteria);

            Assert.That(results, Is.Not.Empty);
            Assert.That(results.All(r =>
                string.Equals(r.RoomType, "Phòng khép kín", StringComparison.OrdinalIgnoreCase)), Is.True);
        }

        [Test]
        public async Task SearchAsync_AC1_MaxDistanceFilter_ReturnsRoomsNearCampus()
        {
            var criteria = new RoomFilterCriteria
            {
                MaxDistanceKm = 1.0
            };

            var results = await _repo.SearchAsync(criteria);

            Assert.That(results, Is.Not.Empty);
            Assert.That(results.All(r => r.DistanceToCampusKm <= 1.0), Is.True);
        }

        [Test]
        public async Task SearchAsync_AC1_KeywordFilter_MatchesTitleAddressOrWard()
        {
            var criteria = new RoomFilterCriteria
            {
                Keyword = "Tân Thịnh"
            };

            var results = await _repo.SearchAsync(criteria);

            Assert.That(results, Is.Not.Empty);
            Assert.That(results.All(r =>
                r.Title.Contains("Tân Thịnh", StringComparison.OrdinalIgnoreCase) ||
                r.Address.Contains("Tân Thịnh", StringComparison.OrdinalIgnoreCase) ||
                r.Ward.Contains("Tân Thịnh", StringComparison.OrdinalIgnoreCase)), Is.True);
        }

        [Test]
        public async Task SearchAsync_KeywordWithWildcards_DoesNotMatchEverything()
        {
            var criteria = new RoomFilterCriteria
            {
                Keyword = "%"
            };

            var results = await _repo.SearchAsync(criteria);

            Assert.That(results, Is.Empty, "SQL LIKE wildcards in user input must be escaped.");
        }

        // Seed (Available + Verified): 1 Quyết Thắng 1.5M, 2 Tân Thịnh 2.2M, 3 Quyết Thắng 950k,
        // 4 Tân Thịnh 1.8M, 5 Thịnh Đán 800k "Ở ghép". SQLite LOWER()/LIKE fold only ASCII letters,
        // so these cases use a Vietnamese capital letter ("Ở", "Ế", "Ắ") on purpose.

        [TestCase("ở ghép")]
        [TestCase("Ở GHÉP")]
        [TestCase("  Ở ghép  ")]
        public async Task SearchAsync_AC1_RoomTypeFilter_IgnoresCaseOfVietnameseLetters(string roomType)
        {
            var results = await _repo.SearchAsync(new RoomFilterCriteria { RoomType = roomType });

            Assert.That(results.Select(r => r.Id), Is.EqualTo(new[] { 5 }));
        }

        [Test]
        public async Task SearchAsync_AC1_KeywordFilter_IgnoresCaseOfVietnameseLetters()
        {
            var results = await _repo.SearchAsync(new RoomFilterCriteria { Keyword = "QUYẾT THẮNG" });

            Assert.That(results.Select(r => r.Id), Is.EquivalentTo(new[] { 1, 3 }));
        }

        [Test]
        public async Task SearchAsync_AC1_KeywordFilter_AcceptsDecomposedAccents()
        {
            // Some keyboards send the base letter and the accent as two characters (Unicode NFD).
            string decomposed = "Tân Thịnh".Normalize(System.Text.NormalizationForm.FormD);

            var results = await _repo.SearchAsync(new RoomFilterCriteria { Keyword = decomposed });

            Assert.That(results.Select(r => r.Id), Is.EquivalentTo(new[] { 2, 4 }));
        }

        [Test]
        public async Task SearchAsync_AC1_PriceBounds_AreInclusiveAndNumeric()
        {
            var exact = await _repo.SearchAsync(new RoomFilterCriteria { MinPrice = 950000m, MaxPrice = 950000m });
            var justAbove = await _repo.SearchAsync(new RoomFilterCriteria { MinPrice = 950000.5m });

            Assert.Multiple(() =>
            {
                Assert.That(exact.Select(r => r.Id), Is.EqualTo(new[] { 3 }));
                Assert.That(justAbove.Select(r => r.Id), Does.Not.Contain(3));
                Assert.That(justAbove.Select(r => r.Id), Is.EquivalentTo(new[] { 1, 2, 4 }));
            });
        }

        [Test]
        public async Task SearchAsync_AC2_CombinedFilters_AppliesAllCriteriaWithAnd()
        {
            var criteria = new RoomFilterCriteria
            {
                MinPrice = 1000000m,
                MaxPrice = 2000000m,
                MinArea = 18,
                MaxArea = 30,
                RoomType = "Phòng khép kín",
                MaxDistanceKm = 1.5
            };

            var results = await _repo.SearchAsync(criteria);

            Assert.That(results, Is.Not.Empty);
            Assert.That(results.All(r =>
                r.MonthlyRent >= 1000000m &&
                r.MonthlyRent <= 2000000m &&
                r.Area >= 18 &&
                r.Area <= 30 &&
                string.Equals(r.RoomType, "Phòng khép kín", StringComparison.OrdinalIgnoreCase) &&
                r.DistanceToCampusKm <= 1.5 &&
                r.IsVerified &&
                r.Status == Constants.ListingStatuses.Available), Is.True);
        }

        [Test]
        public async Task SearchAsync_ExcludesUnavailableAndUnverifiedRooms()
        {
            var results = await _repo.SearchAsync(new RoomFilterCriteria());

            // Seed Room #6 is Unavailable, Room #7 is PendingReview & unverified
            Assert.That(results.Any(r => r.Id == 6), Is.False);
            Assert.That(results.Any(r => r.Id == 7), Is.False);
            Assert.That(results.All(r => r.IsVerified && r.Status == Constants.ListingStatuses.Available), Is.True);
        }

        [TestCase("DistanceAsc")]
        [TestCase("PriceAsc")]
        [TestCase("PriceDesc")]
        [TestCase("InvalidSortValue")]
        public async Task SearchAsync_Sorting_OrdersResultsPredictably(string sortBy)
        {
            var results = await _repo.SearchAsync(new RoomFilterCriteria { SortBy = sortBy });

            Assert.That(results, Is.Not.Empty);
            switch (sortBy)
            {
                case "PriceAsc":
                    Assert.That(results, Is.Ordered.By(nameof(RoomListing.MonthlyRent)).Ascending);
                    break;
                case "PriceDesc":
                    Assert.That(results, Is.Ordered.By(nameof(RoomListing.MonthlyRent)).Descending);
                    break;
                default:
                    Assert.That(results, Is.Ordered.By(nameof(RoomListing.DistanceToCampusKm)).Ascending);
                    break;
            }
        }

        [Test]
        public async Task SearchAsync_AC3_AC4_ClearFiltersRestoresFullVerifiedList()
        {
            var criteria = new RoomFilterCriteria
            {
                Keyword = "ICTU",
                MinPrice = 1000000m,
                MaxPrice = 1600000m,
                MinArea = 20,
                RoomType = "Phòng khép kín",
                MaxDistanceKm = 0.5
            };

            Assert.That(criteria.ActiveFilterCount, Is.EqualTo(5));

            var filtered = await _repo.SearchAsync(criteria);
            criteria.Clear();

            Assert.That(criteria.ActiveFilterCount, Is.EqualTo(0));
            var restored = await _repo.SearchAsync(criteria);
            var baseline = await _repo.ListVerifiedRoomsAsync(pageIndex: 0, pageSize: 100);

            Assert.That(restored.Count, Is.EqualTo(baseline.Count));
            Assert.That(restored.Count, Is.GreaterThanOrEqualTo(filtered.Count));
        }

        [Test]
        public async Task SearchAsync_AC2_Performance_CompletesUnder1500MsFor500Listings()
        {
            var db = _provider.GetRequiredService<RentalDatabaseService>();
            await db.EnsureInitializedAsync();

            await using (var connection = await db.GetOpenConnectionAsync())
            {
                await using var tx = await connection.BeginTransactionAsync();
                for (int i = 0; i < 500; i++)
                {
                    await using var insert = connection.CreateCommand();
                    insert.Transaction = (Microsoft.Data.Sqlite.SqliteTransaction)tx;
                    insert.CommandText = @"
                        INSERT INTO RoomListing (
                            Title, Description, MonthlyRent, Deposit, Area, RoomType, Address, Ward,
                            Latitude, Longitude, DistanceToCampusKm, MotorbikeMinutes, BusMinutes, WalkMinutes,
                            AmenitiesCsv, ThumbnailUrl, PhotosJson, Panorama360Url,
                            LandlordId, LandlordName, LandlordPhone, Status, IsVerified, SecurityScore,
                            QuietHours, GuestPolicy, CookingRules, ParkingRules, RulesVersion, UpdatedAt
                        )
                        VALUES (
                            @Title, 'Desc', @Rent, @Rent, @Area, 'Phòng khép kín', 'Đường Z115', 'Quyết Thắng',
                            21.585, 105.806, @Dist, 4, 8, 12,
                            'Wifi', 'dotnet_bot.png', '[]', '',
                            1, 'Chủ trọ', '0912345678', 'Available', 1, 4.5,
                            '22:30', 'OK', 'OK', 'OK', 1, '2026-12-01 10:00'
                        );";
                    insert.Parameters.AddWithValue("@Title", $"Phòng test {i}");
                    insert.Parameters.AddWithValue("@Rent", 1000000m + (i % 15) * 100000m);
                    insert.Parameters.AddWithValue("@Area", 16.0 + (i % 12));
                    insert.Parameters.AddWithValue("@Dist", 0.3 + (i % 10) * 0.2);
                    await insert.ExecuteNonQueryAsync();
                }
                await tx.CommitAsync();
            }

            var criteria = new RoomFilterCriteria
            {
                MinPrice = 1200000m,
                MaxPrice = 1800000m,
                MinArea = 18,
                MaxArea = 25,
                RoomType = "Phòng khép kín",
                MaxDistanceKm = 1.5,
                SortBy = "PriceAsc"
            };

            var sw = Stopwatch.StartNew();
            var results = await _repo.SearchAsync(criteria);
            sw.Stop();

            Assert.That(results, Is.Not.Empty);
            Assert.That(sw.ElapsedMilliseconds, Is.LessThan(1500), "AC2 requires search results within 1.5 seconds.");
        }
    }
}
