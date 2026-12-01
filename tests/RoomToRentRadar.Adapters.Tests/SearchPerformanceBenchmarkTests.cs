namespace RoomToRentRadar.Adapters.Tests;

using System.Diagnostics;
using NUnit.Framework;
using RoomToRentRadar.Adapters.Outbound.Persistence.InMemory;
using RoomToRentRadar.Adapters.Tests.Fakes;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.UseCases;
using RoomToRentRadar.Application.UseCases.RoomListings;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.ValueObjects;
using ListingRoomStatus = RoomToRentRadar.Domain.Enums.RoomStatus;
using RoomEntityStatus = RoomToRentRadar.Domain.Entities.RoomStatus;

/// <summary>
/// Task T04.3 - Application-Layer InMemory &amp; Fake Repository Benchmark Suite.
/// <para>
/// Scope: Measures Application use-case orchestration and in-memory filtering overhead across 500 listings
/// using <see cref="InMemoryRoomRepository"/>, <see cref="FakeRoomListingRepository"/>, and <see cref="FakeCacheService"/>.
/// This benchmark does NOT measure Azure Cosmos DB network/RU latency and does NOT replace production Cosmos DB SLA verification.
/// </para>
/// <para>
/// Endpoints &amp; SLAs covered:
/// - US01 AC3 Browse (<c>GET /api/v1/rooms</c> via <see cref="GetRoomListingsUseCase"/>): P95 &lt;= 3000 ms.
/// - US04 AC2 Search &amp; Filter (<c>GET /api/rooms</c> via <see cref="SearchRoomsUseCase"/>): P95 &lt;= 2000 ms.
/// </para>
/// </summary>
[TestFixture]
public class SearchPerformanceBenchmarkTests
{
    private InMemoryRoomRepository _roomRepository = null!;
    private FakeCampusRepository _campusRepository = null!;
    private FakeCacheService _cacheService = null!;
    private FakeRoomListingRepository _roomListingRepository = null!;
    private SearchRoomsUseCase _searchRoomsUseCase = null!;
    private GetRoomListingsUseCase _getRoomListingsUseCase = null!;

    private readonly Campus _campus = new(
        "campus-ictu",
        "Trường ĐH Công Nghệ Thông Tin và Truyền Thông",
        "ICTU",
        new GeoLocation(21.5852, 105.8073),
        "Đường Z115, Quyết Thắng, Thái Nguyên");

    public const int TotalSeedCount = 500;
    public const int IterationCount = 15;

    [OneTimeSetUp]
    public void OneTimeSetUp()
    {
        _roomRepository = new InMemoryRoomRepository();
        _campusRepository = new FakeCampusRepository();
        _cacheService = new FakeCacheService();
        _roomListingRepository = new FakeRoomListingRepository();

        _campusRepository.AddAsync(_campus).GetAwaiter().GetResult();

        _searchRoomsUseCase = new SearchRoomsUseCase(_roomRepository);
        _getRoomListingsUseCase = new GetRoomListingsUseCase(
            _roomListingRepository,
            _campusRepository,
            _cacheService);

        SeedBenchmarkDataset();
    }

    private void SeedBenchmarkDataset()
    {
        var random = new Random(42); // deterministic seed
        var roomTypes = new[] { "private", "shared", "apartment" };
        var availableAmenities = new[] { "wifi", "aircon", "bathroom", "washing", "kitchen", "parking" };

        for (var i = 1; i <= TotalSeedCount; i++)
        {
            var distanceOffsetLat = (random.NextDouble() - 0.5) * 0.15; // ~15 km span
            var distanceOffsetLon = (random.NextDouble() - 0.5) * 0.15;
            var rent = 1_000_000m + (random.Next(0, 35) * 100_000m); // 1M to 4.5M
            var area = 15.0 + random.Next(0, 30); // 15 to 45 m²
            var roomType = roomTypes[random.Next(roomTypes.Length)];
            var amenitiesCount = random.Next(1, 5);
            var roomAmenities = availableAmenities.Take(amenitiesCount).ToList();

            var room = new Room
            {
                Id = $"bench-room-{i:D4}",
                Title = $"Phòng trọ sinh viên ICTU chất lượng cao #{i}",
                Description = $"Phòng trọ đẹp thoáng mát gần cổng trường ICTU số #{i}, an ninh tốt, giờ giấc tự do",
                Price = rent,
                Area = area,
                Address = $"Số {i} Đường Z115, Quyết Thắng, Thái Nguyên",
                Latitude = 21.5852 + distanceOffsetLat,
                Longitude = 105.8073 + distanceOffsetLon,
                Status = RoomEntityStatus.Available,
                IsVerified = true,
                RoomType = roomType,
                Amenities = roomAmenities,
                ThumbnailUrl = $"https://cdn.roomradar.vn/rooms/{i}.jpg",
                CreatedAt = DateTime.UtcNow.AddHours(-i)
            };

            _roomRepository.Upsert(room);
            _roomListingRepository.AddAsync(new RoomListing(
                id: room.Id,
                title: room.Title,
                description: room.Description,
                monthlyRent: new Money(room.Price, "VND"),
                areaSquareMeters: room.Area,
                address: room.Address,
                location: new GeoLocation(room.Latitude ?? 0, room.Longitude ?? 0),
                status: ListingRoomStatus.Available,
                verificationStatus: VerificationStatus.Verified,
                campusId: _campus.Id,
                thumbnailUrl: room.ThumbnailUrl,
                createdAtUtc: room.CreatedAt)).GetAwaiter().GetResult();
        }

        // Add 50 occupied and 50 unverified listings to enforce AC4 filtering workload
        for (var j = 1; j <= 50; j++)
        {
            _roomRepository.Upsert(new Room
            {
                Id = $"bench-occupied-{j}",
                Title = $"Phòng đã thuê #{j}",
                Description = "Đã có người ở",
                Price = 2_000_000m,
                Area = 20.0,
                Latitude = 21.5852,
                Longitude = 105.8073,
                Status = RoomEntityStatus.Rented,
                IsVerified = true
            });

            _roomRepository.Upsert(new Room
            {
                Id = $"bench-unverified-{j}",
                Title = $"Phòng chưa duyệt #{j}",
                Description = "Chờ duyệt",
                Price = 2_000_000m,
                Area = 20.0,
                Latitude = 21.5852,
                Longitude = 105.8073,
                Status = RoomEntityStatus.Available,
                IsVerified = false
            });
        }
    }

    [Test]
    public async Task Benchmark_ApplicationInMemory_BrowseAndSearchScenarios_MustMeetRespectiveSLAs()
    {
        var browseQuery = new GetRoomListingsQuery(CampusId: "campus-ictu", Page: 1, PageSize: 20);

        // 1. Warm up JIT using a distinct query so Default Browse Cold-Cache starts with a true cache miss
        for (var w = 0; w < 5; w++)
        {
            await _getRoomListingsUseCase.ExecuteAsync(new GetRoomListingsQuery(CampusId: "campus-ictu", Page: 2, PageSize: 10));
            await _searchRoomsUseCase.ExecuteAsync(new SearchRoomsQuery(keyword: "warmup", pageNumber: 1, pageSize: 10));
        }

        _cacheService.Clear();

        // 2. Define scenarios with explicit endpoint, cache behavior, and SLA threshold:
        //    - US01 Browse (GET /api/v1/rooms): <= 3000 ms
        //    - US04 Search/Filter (GET /api/rooms): <= 2000 ms
        var scenarios = new (string Name, double SlaMs, Func<Task<int>> Action, bool ExpectNonEmpty)[]
        {
            ("1a. Browse Cold-Cache (GET /api/v1/rooms)", 3000.0, async () =>
            {
                _cacheService.Clear();
                var callsBefore = _roomListingRepository.QueryCallCount;
                var result = await _getRoomListingsUseCase.ExecuteAsync(browseQuery);
                Assert.That(
                    _roomListingRepository.QueryCallCount,
                    Is.GreaterThan(callsBefore),
                    "Cold-cache Browse must miss cache and query the underlying repository.");
                return result.TotalCount;
            }, true),

            ("1b. Browse Warm-Cache (GET /api/v1/rooms)", 3000.0, async () =>
            {
                // Ensure the exact browse query is populated in cache before measuring warm hits
                if (_cacheService.Count == 0)
                {
                    await _getRoomListingsUseCase.ExecuteAsync(browseQuery);
                }

                var callsBefore = _roomListingRepository.QueryCallCount;
                var result = await _getRoomListingsUseCase.ExecuteAsync(browseQuery);
                Assert.That(
                    _roomListingRepository.QueryCallCount,
                    Is.EqualTo(callsBefore),
                    "Warm-cache Browse must be served from cache without hitting the repository.");
                return result.TotalCount;
            }, true),

            ("2. Keyword Search (GET /api/rooms)", 2000.0, async () => (await _searchRoomsUseCase.ExecuteAsync(new SearchRoomsQuery(
                keyword: "ICTU",
                pageNumber: 1,
                pageSize: 20))).TotalCount, true),

            ("3. Price + Area Filter (GET /api/rooms)", 2000.0, async () => (await _searchRoomsUseCase.ExecuteAsync(new SearchRoomsQuery(
                minPrice: 1_500_000m,
                maxPrice: 3_000_000m,
                minArea: 20.0,
                maxArea: 35.0,
                pageNumber: 1,
                pageSize: 20))).TotalCount, true),

            ("4. Price + Area + Distance (GET /api/rooms)", 2000.0, async () => (await _searchRoomsUseCase.ExecuteAsync(new SearchRoomsQuery(
                minPrice: 1_500_000m,
                maxPrice: 3_000_000m,
                minArea: 20.0,
                latitude: _campus.Location.Latitude,
                longitude: _campus.Location.Longitude,
                radiusInKm: 5.0,
                pageNumber: 1,
                pageSize: 20))).TotalCount, true),

            ("5. Full Filters (GET /api/rooms)", 2000.0, async () => (await _searchRoomsUseCase.ExecuteAsync(new SearchRoomsQuery(
                keyword: "ICTU",
                minPrice: 1_200_000m,
                maxPrice: 3_500_000m,
                minArea: 15.0,
                maxArea: 40.0,
                roomType: "private",
                latitude: _campus.Location.Latitude,
                longitude: _campus.Location.Longitude,
                radiusInKm: 10.0,
                amenities: ["wifi", "aircon"],
                pageNumber: 1,
                pageSize: 20))).TotalCount, true),

            ("6. Full Filter+Sort+Page (GET /api/rooms)", 2000.0, async () => (await _searchRoomsUseCase.ExecuteAsync(new SearchRoomsQuery(
                minPrice: 1_200_000m,
                maxPrice: 3_500_000m,
                minArea: 15.0,
                maxArea: 40.0,
                roomType: "private",
                latitude: _campus.Location.Latitude,
                longitude: _campus.Location.Longitude,
                radiusInKm: 10.0,
                amenities: ["wifi", "aircon"],
                sortBy: "price_asc",
                pageNumber: 2,
                pageSize: 15))).TotalCount, true),

            ("7. Zero Results (GET /api/rooms)", 2000.0, async () => (await _searchRoomsUseCase.ExecuteAsync(new SearchRoomsQuery(
                minPrice: 50_000_000m,
                pageNumber: 1,
                pageSize: 20))).TotalCount, false)
        };

        TestContext.Out.WriteLine("======================================================================================================");
        TestContext.Out.WriteLine($"  APPLICATION IN-MEMORY / FAKE REPO BENCHMARK (Dataset: {TotalSeedCount} listings, {IterationCount} runs)");
        TestContext.Out.WriteLine("  Note: Measures Application + InMemory overhead only; not a substitute for Cosmos DB production SLA.");
        TestContext.Out.WriteLine("======================================================================================================");
        TestContext.Out.WriteLine($"{"Scenario",-43} | {"Min (ms)",-8} | {"Avg (ms)",-8} | {"Max (ms)",-8} | {"P95 (ms)",-8} | {"SLA (ms)",-8} | {"Status",-6}");
        TestContext.Out.WriteLine("------------------------------------------------------------------------------------------------------");

        var sw = new Stopwatch();

        foreach (var (name, slaMs, action, expectNonEmpty) in scenarios)
        {
            var durations = new List<double>(IterationCount);

            for (var i = 0; i < IterationCount; i++)
            {
                sw.Restart();
                var totalCount = await action();
                sw.Stop();
                if (expectNonEmpty)
                {
                    Assert.That(totalCount, Is.GreaterThan(0), $"Scenario '{name}' expected matching results.");
                }
                else
                {
                    Assert.That(totalCount, Is.EqualTo(0), $"Scenario '{name}' expected zero results.");
                }

                durations.Add(sw.Elapsed.TotalMilliseconds);
            }

            durations.Sort();
            var min = durations.First();
            var max = durations.Last();
            var avg = durations.Average();
            var p95Index = (int)Math.Ceiling(durations.Count * 0.95) - 1;
            var p95 = durations[Math.Clamp(p95Index, 0, durations.Count - 1)];

            var passed = p95 <= slaMs;
            var status = passed ? "PASSED" : "FAILED";

            TestContext.Out.WriteLine($"{name,-43} | {min,8:F2} | {avg,8:F2} | {max,8:F2} | {p95,8:F2} | {slaMs,8:F0} | {status,-6}");

            Assert.That(p95, Is.LessThanOrEqualTo(slaMs), $"Scenario '{name}' exceeded {slaMs:F0} ms SLA threshold at P95.");
        }

        TestContext.Out.WriteLine("======================================================================================================");
    }
}
