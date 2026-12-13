using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.IntegrationTests;

public class RoomSearchIntegrationTests
{
    private AuthWebApplicationFactory _factory = null!;
    private HttpClient _client = null!;

    [OneTimeSetUp]
    public void OneTimeSetUp()
    {
        Environment.SetEnvironmentVariable("CosmosDb__AccountEndpoint", "in-memory");
        Environment.SetEnvironmentVariable("CosmosDb__DatabaseName", "IntegrationTestDb");
    }

    [SetUp]
    public void SetUp()
    {
        Environment.SetEnvironmentVariable("CosmosDb__AccountEndpoint", "in-memory");
        Environment.SetEnvironmentVariable("CosmosDb__DatabaseName", "IntegrationTestDb");

        _factory = new AuthWebApplicationFactory();
        _client = _factory.CreateClient();
    }

    [TearDown]
    public void TearDown()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    [TestCase("minPrice=100&maxArea=30&keyword=studio", "MinPrice,MaxArea,Keyword")]
    [TestCase("roomType=private&latitude=21&longitude=105&radiusInKm=3&amenities=wifi", "RoomType,Latitude,Longitude,RadiusInKm,Amenities")]
    public async Task ActiveFilters_MatchAcrossSearchEndpoints(string query, string expected)
    {
        var legacy = await _client.GetFromJsonAsync<SearchRoomsResult>($"/api/rooms?{query}");
        var unified = await _client.GetFromJsonAsync<PagedResult<RoomListingDto>>($"/api/v1/rooms?sortBy=price&{query}");
        Assert.That(legacy!.ActiveFilters, Is.EqualTo(expected.Split(',')));
        Assert.That(unified!.ActiveFilters, Is.EqualTo(legacy.ActiveFilters));
    }

    [Test]
    public async Task SearchRooms_AllowAnonymous_ShouldReturnOkWithDefaultPagination()
    {
        // Act - Call GET /api/rooms anonymously without Authorization header
        var response = await _client.GetAsync("/api/rooms");

        // Assert - Endpoint must allow anonymous access and return 200 OK
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var result = await response.Content.ReadFromJsonAsync<SearchRoomsResult>();
        Assert.That(result, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(result!.CurrentPage, Is.EqualTo(1));
            Assert.That(result.ActiveFilters, Is.Empty);
        });
    }

    [Test]
    public async Task SearchRooms_AC4_MustNeverReturnUnverifiedOrUnavailableRooms()
    {
        // Arrange - Seed rooms with different availability and verification statuses
        var verifiedAvailable = new Room
        {
            Id = "room-ac4-01",
            Title = "Phòng khả dụng và đã xác thực",
            Price = 2000000m,
            Area = 25,
            Address = "123 Quang Trung, Thái Nguyên",
            Status = RoomStatus.Available,
            IsVerified = true,
            RoomType = "Khép kín"
        };
        var unverifiedAvailable = new Room
        {
            Id = "room-ac4-02",
            Title = "Phòng chưa xác thực",
            Price = 2000000m,
            Area = 25,
            Address = "124 Quang Trung, Thái Nguyên",
            Status = RoomStatus.Available,
            IsVerified = false,
            RoomType = "Khép kín"
        };
        var verifiedRented = new Room
        {
            Id = "room-ac4-03",
            Title = "Phòng đã cho thuê",
            Price = 2000000m,
            Area = 25,
            Address = "125 Quang Trung, Thái Nguyên",
            Status = RoomStatus.Rented,
            IsVerified = true,
            RoomType = "Khép kín"
        };
        var verifiedPending = new Room
        {
            Id = "room-ac4-04",
            Title = "Phòng đang chờ duyệt",
            Price = 2000000m,
            Area = 25,
            Address = "126 Quang Trung, Thái Nguyên",
            Status = RoomStatus.Pending,
            IsVerified = true,
            RoomType = "Khép kín"
        };

        _factory.RoomRepository.Upsert(verifiedAvailable);
        _factory.RoomRepository.Upsert(unverifiedAvailable);
        _factory.RoomRepository.Upsert(verifiedRented);
        _factory.RoomRepository.Upsert(verifiedPending);

        // Act
        var response = await _client.GetAsync("/api/rooms");

        // Assert - Only verified & available room is returned
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var result = await response.Content.ReadFromJsonAsync<SearchRoomsResult>();
        Assert.That(result, Is.Not.Null);

        var matchingRoomIds = result!.Items.Select(i => i.Id).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(matchingRoomIds, Does.Contain(verifiedAvailable.Id));
            Assert.That(matchingRoomIds, Does.Not.Contain(unverifiedAvailable.Id));
            Assert.That(matchingRoomIds, Does.Not.Contain(verifiedRented.Id));
            Assert.That(matchingRoomIds, Does.Not.Contain(verifiedPending.Id));
        });
    }

    [Test]
    public async Task GetRoomsV1_T1_4_ShouldReturnPubliclyPublishedListingsWithoutRequiringVerificationBadge()
    {
        // Arrange
        var publishedUnverified = new Room
        {
            Id = "room-t14-pub",
            Title = "Phòng mới publish công khai",
            Price = 1_750_000m,
            Area = 21,
            Address = "Ngõ 12, Đường Z115, Thái Nguyên",
            CampusId = "campus-ictu",
            Latitude = 21.5855,
            Longitude = 105.8074,
            Status = RoomStatus.Available,
            IsVerified = false,
            IsPublished = true,
            RoomType = "Khép kín"
        };
        var legacyVerified = new Room
        {
            Id = "room-t14-ver",
            Title = "Phòng legacy đã xác thực",
            Price = 2_100_000m,
            Area = 24,
            Address = "Đường Z115, Thái Nguyên",
            CampusId = "campus-ictu",
            Latitude = 21.5890,
            Longitude = 105.8074,
            Status = RoomStatus.Available,
            IsVerified = true,
            IsPublished = false,
            RoomType = "Khép kín"
        };
        var rejectedRoom = new Room
        {
            Id = "room-t14-rej",
            Title = "Phòng bị từ chối",
            Price = 1_500_000m,
            Area = 18,
            Address = "Đường Z115, Thái Nguyên",
            CampusId = "campus-ictu",
            Latitude = 21.5853,
            Longitude = 105.8074,
            Status = RoomStatus.Available,
            IsVerified = false,
            IsPublished = true,
            ModerationStatus = RoomToRentRadar.Domain.Enums.ModerationStatus.Rejected,
            RoomType = "Khép kín"
        };
        var draftRoom = new Room
        {
            Id = "room-t14-draft",
            Title = "Phòng nháp chưa publish",
            Price = 1_500_000m,
            Area = 18,
            Address = "Đường Z115, Thái Nguyên",
            CampusId = "campus-ictu",
            Latitude = 21.5853,
            Longitude = 105.8074,
            Status = RoomStatus.Available,
            IsVerified = false,
            IsPublished = false,
            RoomType = "Khép kín"
        };

        _factory.RoomRepository.Upsert(publishedUnverified);
        _factory.RoomRepository.Upsert(legacyVerified);
        _factory.RoomRepository.Upsert(rejectedRoom);
        _factory.RoomRepository.Upsert(draftRoom);

        // Act
        var response = await _client.GetAsync("/api/v1/rooms?campusId=campus-ictu&page=1&pageSize=20&sortBy=distance&sortOrder=asc");

        // Assert
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var result = await response.Content.ReadFromJsonAsync<PagedResult<RoomListingDto>>();
        Assert.That(result, Is.Not.Null);

        var itemsById = result!.Items.ToDictionary(i => i.Id, StringComparer.Ordinal);
        Assert.Multiple(() =>
        {
            Assert.That(itemsById.ContainsKey(publishedUnverified.Id), Is.True);
            Assert.That(itemsById[publishedUnverified.Id].IsVerified, Is.False);
            Assert.That(itemsById.ContainsKey(legacyVerified.Id), Is.True);
            Assert.That(itemsById[legacyVerified.Id].IsVerified, Is.True);
            Assert.That(itemsById.ContainsKey(rejectedRoom.Id), Is.False);
            Assert.That(itemsById.ContainsKey(draftRoom.Id), Is.False);
        });
    }

    [Test]
    public async Task SearchRooms_FilterByPriceAndArea_ShouldReturnMatchingRooms()
    {
        // Arrange
        var match = new Room
        {
            Id = "room-filter-match",
            Title = "Phòng đạt chuẩn lọc",
            Price = 2500000m,
            Area = 25,
            Address = "Đường Z115, Thái Nguyên",
            Status = RoomStatus.Available,
            IsVerified = true,
            RoomType = "Khép kín"
        };
        var cheap = new Room
        {
            Id = "room-filter-cheap",
            Title = "Phòng quá rẻ ngoài khoảng",
            Price = 1000000m,
            Area = 25,
            Address = "Đường Z115, Thái Nguyên",
            Status = RoomStatus.Available,
            IsVerified = true,
            RoomType = "Khép kín"
        };
        var large = new Room
        {
            Id = "room-filter-large",
            Title = "Phòng quá rộng ngoài khoảng",
            Price = 2500000m,
            Area = 50,
            Address = "Đường Z115, Thái Nguyên",
            Status = RoomStatus.Available,
            IsVerified = true,
            RoomType = "Khép kín"
        };

        _factory.RoomRepository.Upsert(match);
        _factory.RoomRepository.Upsert(cheap);
        _factory.RoomRepository.Upsert(large);

        // Act
        var url = "/api/rooms?minPrice=2000000&maxPrice=3000000&minArea=20&maxArea=30";
        var response = await _client.GetAsync(url);

        // Assert
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var result = await response.Content.ReadFromJsonAsync<SearchRoomsResult>();
        Assert.That(result, Is.Not.Null);

        var roomIds = result!.Items.Select(r => r.Id).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(roomIds, Does.Contain(match.Id));
            Assert.That(roomIds, Does.Not.Contain(cheap.Id));
            Assert.That(roomIds, Does.Not.Contain(large.Id));
            Assert.That(result.ActiveFilters, Does.Contain("MinPrice"));
            Assert.That(result.ActiveFilters, Does.Contain("MaxPrice"));
            Assert.That(result.ActiveFilters, Does.Contain("MinArea"));
            Assert.That(result.ActiveFilters, Does.Contain("MaxArea"));
        });
    }

    [Test]
    public async Task SearchRooms_FilterByRoomTypeAndKeyword_ShouldReturnMatchingRooms()
    {
        // Arrange
        var studio = new Room
        {
            Id = "room-studio-01",
            Title = "Căn hộ Studio mini thoáng mát",
            Description = "Nội thất cao cấp, gần trường đại học",
            Price = 3000000m,
            Area = 28,
            Address = "Đường Lương Ngọc Quyến, Thái Nguyên",
            Status = RoomStatus.Available,
            IsVerified = true,
            RoomType = "Studio"
        };
        var dorm = new Room
        {
            Id = "room-dorm-01",
            Title = "Phòng ký túc xá giá rẻ",
            Description = "Giường tầng sinh viên",
            Price = 800000m,
            Area = 35,
            Address = "Đường Tân Thịnh, Thái Nguyên",
            Status = RoomStatus.Available,
            IsVerified = true,
            RoomType = "KTX"
        };

        _factory.RoomRepository.Upsert(studio);
        _factory.RoomRepository.Upsert(dorm);

        // Act
        var url = "/api/rooms?roomType=Studio&keyword=mini";
        var response = await _client.GetAsync(url);

        // Assert
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var result = await response.Content.ReadFromJsonAsync<SearchRoomsResult>();
        Assert.That(result, Is.Not.Null);

        var roomIds = result!.Items.Select(r => r.Id).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(roomIds, Does.Contain(studio.Id));
            Assert.That(roomIds, Does.Not.Contain(dorm.Id));
            Assert.That(result.ActiveFilters, Does.Contain("RoomType"));
            Assert.That(result.ActiveFilters, Does.Contain("Keyword"));
        });
    }

    [Test]
    public async Task SearchRooms_FilterByDistance_ShouldReturnRoomsWithinRadiusAndCalculateDistanceInKm()
    {
        // User coords: lat=21.5852, lon=105.8073
        // Room Near: lat=21.5890, lon=105.8100 (~0.5 km away)
        var nearRoom = new Room
        {
            Id = "room-near",
            Title = "Phòng trọ gần",
            Price = 2000000m,
            Area = 22,
            Address = "Gần trường",
            Latitude = 21.5890,
            Longitude = 105.8100,
            Status = RoomStatus.Available,
            IsVerified = true,
            RoomType = "Khép kín"
        };

        // Room Far: lat=21.6800, lon=105.8800 (~12 km away)
        var farRoom = new Room
        {
            Id = "room-far",
            Title = "Phòng trọ xa",
            Price = 2000000m,
            Area = 22,
            Address = "Xa thành phố",
            Latitude = 21.6800,
            Longitude = 105.8800,
            Status = RoomStatus.Available,
            IsVerified = true,
            RoomType = "Khép kín"
        };

        _factory.RoomRepository.Upsert(nearRoom);
        _factory.RoomRepository.Upsert(farRoom);

        // Act - Request with radius 2.0 km
        var url = "/api/rooms?latitude=21.5852&longitude=105.8073&radiusInKm=2.0";
        var response = await _client.GetAsync(url);

        // Assert - Only near room is returned, distance calculated
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var result = await response.Content.ReadFromJsonAsync<SearchRoomsResult>();
        Assert.That(result, Is.Not.Null);

        var roomIds = result!.Items.Select(r => r.Id).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(roomIds, Does.Contain(nearRoom.Id));
            Assert.That(roomIds, Does.Not.Contain(farRoom.Id));
            var returnedNear = result.Items.First(r => r.Id == nearRoom.Id);
            Assert.That(returnedNear.DistanceInKm, Is.Not.Null);
            Assert.That(returnedNear.DistanceInKm!.Value, Is.GreaterThan(0.3).And.LessThan(1.0));
            Assert.That(result.ActiveFilters, Does.Contain("Latitude"));
            Assert.That(result.ActiveFilters, Does.Contain("Longitude"));
            Assert.That(result.ActiveFilters, Does.Contain("RadiusInKm"));
        });
    }

    [Test]
    public async Task SearchRooms_Pagination_ShouldReturnCorrectPageAndTotalCount()
    {
        // Seed 7 available verified rooms
        for (int i = 1; i <= 7; i++)
        {
            var r = new Room
            {
                Id = $"room-page-{i:D2}",
                Title = $"Phòng trang {i}",
                Price = 2000000m,
                Area = 20,
                Status = RoomStatus.Available,
                IsVerified = true,
                RoomType = "Khép kín"
            };
            _factory.RoomRepository.Upsert(r);
        }

        // Act - Request page 2, pageSize 3
        var response = await _client.GetAsync("/api/rooms?pageNumber=2&pageSize=3");

        // Assert
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var result = await response.Content.ReadFromJsonAsync<SearchRoomsResult>();
        Assert.That(result, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(result!.TotalCount, Is.GreaterThanOrEqualTo(7));
            Assert.That(result.CurrentPage, Is.EqualTo(2));
            Assert.That(result.Items.Count, Is.EqualTo(3));
        });
    }

    [Test]
    public async Task SearchRooms_WhenMinPriceGreaterThanMaxPrice_ShouldReturnBadRequest()
    {
        // Act - Pass invalid query where minPrice > maxPrice
        var response = await _client.GetAsync("/api/rooms?minPrice=5000000&maxPrice=2000000");

        // Assert - Must return 400 Bad Request
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.That(problem, Is.Not.Null);
        Assert.That(problem!.Detail, Does.Contain("MinPrice"));
    }

    [Test]
    public async Task SearchRooms_WhenPageSizeExceedsMaximumCap_ShouldReturnBadRequest()
    {
        // Act - Attacker attempts to request massive PageSize (e.g., 1,000,000) to exhaust DB RUs
        var response = await _client.GetAsync("/api/rooms?pageSize=1000000");

        // Assert - Must be rejected immediately with 400 Bad Request before querying Cosmos DB
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.That(problem, Is.Not.Null);
        Assert.That(problem!.Detail, Does.Contain("PageSize"));
    }

    [Test]
    public async Task SearchRooms_WhenPageNumberLessThanOne_ShouldReturnBadRequest()
    {
        // Act - Invalid PageNumber <= 0
        var response = await _client.GetAsync("/api/rooms?pageNumber=0");

        // Assert - Must return 400 Bad Request
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.That(problem, Is.Not.Null);
        Assert.That(problem!.Detail, Does.Contain("PageNumber"));
    }

    [Test]
    public async Task SearchRooms_WhenPageNumberExceedsMaximumCap_ShouldReturnBadRequest()
    {
        // Act - Invalid PageNumber > 100,000 (prevents integer overflow and DoS)
        var response = await _client.GetAsync("/api/rooms?pageNumber=200000");

        // Assert - Must return 400 Bad Request
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.That(problem, Is.Not.Null);
        Assert.That(problem!.Detail, Does.Contain("PageNumber"));
    }

    [Test]
    public async Task SearchRooms_WithCombinedFilters_ShouldReturnFilteredPagedResultAndActiveFilters()
    {
        // Arrange: 1 matching fixture + 5 negative fixtures where each violates exactly ONE filter criterion
        var repo = _factory.RoomRepository;
        repo.Upsert(new Room
        {
            Id = "t043-match",
            Title = "Phòng Studio T04.3 Chuẩn",
            Price = 2_500_000m,
            Area = 25.0,
            Address = "Đường Z115, Thái Nguyên",
            Latitude = 21.5860,
            Longitude = 105.8080,
            Status = RoomStatus.Available,
            IsVerified = true,
            RoomType = "studio",
            Amenities = ["wifi", "aircon"],
            ThumbnailUrl = "https://cdn.example.com/t043-match.jpg"
        });
        // 1. Violates Price (outside 2,000,000..3,000,000)
        repo.Upsert(new Room
        {
            Id = "t043-wrong-price",
            Title = "Phòng Studio Quá Đắt",
            Price = 5_000_000m,
            Area = 25.0,
            Address = "Đường Z115, Thái Nguyên",
            Latitude = 21.5860,
            Longitude = 105.8080,
            Status = RoomStatus.Available,
            IsVerified = true,
            RoomType = "studio",
            Amenities = ["wifi", "aircon"]
        });
        // 2. Violates Area (outside 20..30)
        repo.Upsert(new Room
        {
            Id = "t043-wrong-area",
            Title = "Phòng Studio Quá Nhỏ",
            Price = 2_500_000m,
            Area = 15.0,
            Address = "Đường Z115, Thái Nguyên",
            Latitude = 21.5860,
            Longitude = 105.8080,
            Status = RoomStatus.Available,
            IsVerified = true,
            RoomType = "studio",
            Amenities = ["wifi", "aircon"]
        });
        // 3. Violates RoomType (not "studio")
        repo.Upsert(new Room
        {
            Id = "t043-wrong-type",
            Title = "Phòng Khép Kín T04.3",
            Price = 2_500_000m,
            Area = 25.0,
            Address = "Đường Z115, Thái Nguyên",
            Latitude = 21.5860,
            Longitude = 105.8080,
            Status = RoomStatus.Available,
            IsVerified = true,
            RoomType = "private",
            Amenities = ["wifi", "aircon"]
        });
        // 4. Violates Amenities (missing "aircon")
        repo.Upsert(new Room
        {
            Id = "t043-wrong-amenities",
            Title = "Phòng Studio Thiếu Điều Hòa",
            Price = 2_500_000m,
            Area = 25.0,
            Address = "Đường Z115, Thái Nguyên",
            Latitude = 21.5860,
            Longitude = 105.8080,
            Status = RoomStatus.Available,
            IsVerified = true,
            RoomType = "studio",
            Amenities = ["wifi"]
        });
        // 5. Violates Distance (> 3 km from 21.5852, 105.8073)
        repo.Upsert(new Room
        {
            Id = "t043-wrong-distance",
            Title = "Phòng Studio Quá Xa",
            Price = 2_500_000m,
            Area = 25.0,
            Address = "Đường Z115, Thái Nguyên",
            Latitude = 21.6500,
            Longitude = 105.8080,
            Status = RoomStatus.Available,
            IsVerified = true,
            RoomType = "studio",
            Amenities = ["wifi", "aircon"]
        });

        // Act
        var response = await _client.GetAsync(
            "/api/rooms?minPrice=2000000&maxPrice=3000000&minArea=20&maxArea=30&roomType=studio&amenities=wifi&amenities=aircon&latitude=21.5852&longitude=105.8073&radiusInKm=3&sortBy=price_asc&pageNumber=1&pageSize=10");

        // Assert
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var result = await response.Content.ReadFromJsonAsync<SearchRoomsResult>();
        Assert.That(result, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(result!.TotalCount, Is.EqualTo(1));
            Assert.That(result.Items.Select(x => x.Id).ToArray(), Is.EqualTo(new[] { "t043-match" }));
            Assert.That(result.Items[0].Price, Is.EqualTo(2_500_000m));
            Assert.That(result.Items[0].RoomType, Is.EqualTo("studio"));
            Assert.That(result.Items[0].Amenities, Does.Contain("wifi").And.Contain("aircon"));
            Assert.That(result.ActiveFilters, Is.Not.Empty);
        });
    }

    [Test]
    public async Task SearchRooms_AC4_WhenClearFilters_ShouldRestoreFullCatalog()
    {
        // Arrange
        var repo = _factory.RoomRepository;
        repo.Upsert(new Room { Id = "ac4-r1", Title = "Phòng 1", Price = 1_500_000m, Area = 18, Status = RoomStatus.Available, IsVerified = true, RoomType = "private" });
        repo.Upsert(new Room { Id = "ac4-r2", Title = "Phòng 2", Price = 4_500_000m, Area = 32, Status = RoomStatus.Available, IsVerified = true, RoomType = "studio" });

        // Act 1: Apply narrow filter
        var filteredResponse = await _client.GetAsync("/api/rooms?minPrice=4000000");
        Assert.That(filteredResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var filteredResult = await filteredResponse.Content.ReadFromJsonAsync<SearchRoomsResult>();

        // Act 2: Clear filters (call without filter query params)
        var clearedResponse = await _client.GetAsync("/api/rooms");
        Assert.That(clearedResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var clearedResult = await clearedResponse.Content.ReadFromJsonAsync<SearchRoomsResult>();

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(filteredResult!.TotalCount, Is.EqualTo(1));
            Assert.That(clearedResult!.TotalCount, Is.EqualTo(2));
            Assert.That(clearedResult.ActiveFilters, Is.Empty);
        });
    }

    /// <summary>
    /// HTTP Integration Pipeline Benchmark (ASP.NET Core TestServer + InMemoryRoomRepository).
    /// Measures GET /api/rooms (US04 AC2 &lt;= 2000 ms) overhead across 500 in-memory listings.
    /// Does NOT measure Azure Cosmos DB network/RU latency and does NOT replace production Cosmos DB SLA.
    /// </summary>
    [Test]
    public async Task SearchRooms_HttpApiBenchmark_InMemory_500RoomsWithCombinedFilters_Under2000ms()
    {
        // Arrange: Seed 500 rooms into InMemoryRoomRepository behind ASP.NET Core HTTP pipeline
        var repo = _factory.RoomRepository;
        var random = new Random(42);
        for (var i = 1; i <= 500; i++)
        {
            repo.Upsert(new Room
            {
                Id = $"http-bench-{i:D4}",
                Title = $"Phòng trọ sinh viên #{i}",
                Description = "Phòng trọ gần ICTU",
                Price = 1_500_000m + random.Next(0, 30) * 100_000m,
                Area = 18.0 + random.Next(0, 20),
                Address = $"Số {i} Đường Z115",
                Latitude = 21.5852 + (random.NextDouble() - 0.5) * 0.1,
                Longitude = 105.8073 + (random.NextDouble() - 0.5) * 0.1,
                Status = RoomStatus.Available,
                IsVerified = true,
                RoomType = i % 2 == 0 ? "private" : "studio",
                Amenities = ["wifi", "aircon"]
            });
        }

        const string url = "/api/rooms?keyword=sinh%20viên&minPrice=1800000&maxPrice=3500000&minArea=20&maxArea=35&latitude=21.5852&longitude=105.8073&radiusInKm=5&amenities=wifi&sortBy=price_asc&pageNumber=1&pageSize=20";

        // Warm-up
        var warmup = await _client.GetAsync(url);
        Assert.That(warmup.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        // Measure 10 HTTP requests (Stopwatch wraps ONLY the HTTP call, never deserialization or assertions)
        var timingsMs = new List<double>(10);
        var responses = new List<HttpResponseMessage>(10);
        var sw = new System.Diagnostics.Stopwatch();
        for (var r = 0; r < 10; r++)
        {
            sw.Restart();
            var res = await _client.GetAsync(url);
            sw.Stop();
            timingsMs.Add(sw.Elapsed.TotalMilliseconds);
            responses.Add(res);
        }

        timingsMs.Sort();
        var p95 = timingsMs[(int)Math.Ceiling(timingsMs.Count * 0.95) - 1];
        TestContext.Out.WriteLine($"HTTP Integration Benchmark GET /api/rooms (500 rooms, InMemoryRoomRepository): Min={timingsMs[0]:F2}ms, Avg={timingsMs.Average():F2}ms, Max={timingsMs[^1]:F2}ms, P95={p95:F2}ms");

        Assert.That(p95, Is.LessThanOrEqualTo(2000.0), "US04 AC2: GET /api/rooms P95 exceeded 2000 ms.");

        // Post-benchmark correctness assertions outside timed loop
        foreach (var res in responses)
        {
            Assert.That(res.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        }

        var result = await responses[^1].Content.ReadFromJsonAsync<SearchRoomsResult>();
        Assert.That(result, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(result!.TotalCount, Is.GreaterThan(0));
            Assert.That(result.Items, Is.Not.Empty);
            Assert.That(result.Items.Count, Is.LessThanOrEqualTo(20));
            Assert.That(result.CurrentPage, Is.EqualTo(1));
            Assert.That(result.TotalPages, Is.GreaterThanOrEqualTo(1));
            Assert.That(result.ActiveFilters, Is.Not.Empty);

            for (var i = 0; i < result.Items.Count; i++)
            {
                var item = result.Items[i];
                Assert.That(item.Price, Is.InRange(1_800_000m, 3_500_000m));
                Assert.That(item.Area, Is.InRange(20.0, 35.0));
                Assert.That(item.Amenities, Does.Contain("wifi"));
                if (item.DistanceInKm.HasValue)
                {
                    Assert.That(item.DistanceInKm.Value, Is.LessThanOrEqualTo(5.0));
                }

                if (i > 0)
                {
                    Assert.That(result.Items[i - 1].Price, Is.LessThanOrEqualTo(item.Price));
                }
            }
        });
    }

    [Test]
    public async Task V1Rooms_WithCampusIdAndNoRadius_ReturnsAllCampusRoomsWithoutRadiusCap()
    {
        // Arrange: 1 room near ICTU (~0.6 km) and 1 room far away (~50 km)
        _factory.RoomRepository.Upsert(new Room
        {
            Id = "v1-near",
            CampusId = "campus-ictu",
            Title = "Phòng gần ICTU",
            Price = 1_800_000m,
            Area = 22,
            Address = "Z115, Thái Nguyên",
            ThumbnailUrl = "https://cdn.test/near.jpg",
            RoomType = "private",
            Status = RoomStatus.Available,
            IsVerified = true,
            Latitude = 21.5900,
            Longitude = 105.8100
        });
        _factory.RoomRepository.Upsert(new Room
        {
            Id = "v1-far",
            CampusId = "campus-ictu",
            Title = "Phòng xa ICTU",
            Price = 1_500_000m,
            Area = 20,
            Address = "Phổ Yên, Thái Nguyên",
            ThumbnailUrl = "https://cdn.test/far.jpg",
            RoomType = "shared",
            Status = RoomStatus.Available,
            IsVerified = true,
            Latitude = 21.4000,
            Longitude = 105.8700
        });

        _factory.RoomRepository.Upsert(new Room
        {
            Id = "same-location-other-campus",
            CampusId = "other-campus",
            Latitude = 21.5900,
            Longitude = 105.8100,
            IsVerified = true,
            Status = RoomStatus.Available
        });

        // Act: GET /api/v1/rooms?campusId=campus-ictu without radiusInKm
        var response = await _client.GetAsync("/api/v1/rooms?campusId=campus-ictu");

        // Assert
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var result = await response.Content.ReadFromJsonAsync<PagedResult<RoomListingDto>>();
        Assert.That(result, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(result!.TotalCount, Is.EqualTo(2));
            Assert.That(result.Items[0].Id, Is.EqualTo("v1-near"));
            Assert.That(result.Items[1].Id, Is.EqualTo("v1-far"));
            Assert.That(result.Items[0].MonthlyRent, Is.EqualTo(1_800_000m));
            Assert.That(result.Items[0].AreaSquareMeters, Is.EqualTo(22));
            Assert.That(result.Items[0].RoomType, Is.EqualTo("private"));
            Assert.That(result.Items[0].ThumbnailUrl, Is.EqualTo("https://cdn.test/near.jpg"));
            Assert.That(result.Items[0].Address, Is.EqualTo("Z115, Thái Nguyên"));
            Assert.That(result.Items[0].DistanceToCampusKm, Is.Not.Null.And.LessThan(2.0));
            Assert.That(result.Items[1].DistanceToCampusKm, Is.Not.Null.And.GreaterThan(15.0));
        });
    }

    [Test]
    public async Task V1Rooms_WithCampusIdAndUs04Filters_FiltersAndSortsDeterministically()
    {
        // Arrange
        _factory.RoomRepository.Upsert(new Room
        {
            Id = "v1-match-1",
            CampusId = "campus-ictu",
            Title = "Phòng khép kín điều hòa",
            Price = 2_200_000m,
            Area = 25,
            Address = "10 Z115",
            ThumbnailUrl = "https://cdn.test/m1.jpg",
            RoomType = "private",
            Amenities = ["wifi", "aircon"],
            Status = RoomStatus.Available,
            IsVerified = true,
            Latitude = 21.5860,
            Longitude = 105.8080
        });
        _factory.RoomRepository.Upsert(new Room
        {
            Id = "v1-match-2",
            CampusId = "campus-ictu",
            Title = "Phòng khép kín rộng hơn",
            Price = 2_500_000m,
            Area = 32,
            Address = "12 Z115",
            ThumbnailUrl = "https://cdn.test/m2.jpg",
            RoomType = "private",
            Amenities = ["wifi", "aircon"],
            Status = RoomStatus.Available,
            IsVerified = true,
            Latitude = 21.5870,
            Longitude = 105.8090
        });
        _factory.RoomRepository.Upsert(new Room
        {
            Id = "v1-too-far",
            CampusId = "campus-ictu",
            Title = "Phòng khép kín xa",
            Price = 2_000_000m,
            Area = 28,
            Address = "Hà Nội",
            RoomType = "private",
            Amenities = ["wifi", "aircon"],
            Status = RoomStatus.Available,
            IsVerified = true,
            Latitude = 21.0285,
            Longitude = 105.8542
        });

        // Act
        var url = "/api/v1/rooms?campusId=campus-ictu&minPrice=2000000&maxPrice=2600000&minArea=24&maxArea=35&roomType=private&radiusInKm=3&amenities=wifi&amenities=aircon&sortBy=area&sortOrder=desc&page=1&pageSize=10";
        var response = await _client.GetAsync(url);

        // Assert
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var result = await response.Content.ReadFromJsonAsync<PagedResult<RoomListingDto>>();
        Assert.That(result, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(result!.TotalCount, Is.EqualTo(2));
            Assert.That(result.Items.Select(x => x.Id), Is.EqualTo(new[] { "v1-match-2", "v1-match-1" }));
        });
    }

    [Test]
    public async Task V1Rooms_PageSizeBoundaryPreservesLegacyPagination()
    {
        for (var i = 0; i < 102; i++)
        {
            _factory.RoomRepository.Upsert(new Room { Id = $"page-{i:D3}", IsVerified = true });
        }

        var page = await _client.GetFromJsonAsync<PagedResult<RoomListingDto>>("/api/v1/rooms?pageSize=100");
        Assert.That(page!.Items, Has.Count.EqualTo(100));
        Assert.That(page.TotalCount, Is.EqualTo(102));
        var second = await _client.GetFromJsonAsync<PagedResult<RoomListingDto>>("/api/v1/rooms?pageSize=100&page=2");
        Assert.That(second!.Items.Select(r => r.Id), Is.EqualTo(new[] { "page-100", "page-101" }));
        using var invalid = await _client.GetAsync("/api/v1/rooms?pageSize=101");
        Assert.That(invalid.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));

        var canonical = await _client.GetFromJsonAsync<PagedResult<RoomListingDto>>("/api/v1/rooms");
        Assert.That(canonical!.Items, Has.Count.EqualTo(20));
        var legacy = await _client.GetFromJsonAsync<SearchRoomsResult>("/api/rooms");
        Assert.That(legacy!.Items, Has.Count.EqualTo(10));
        using var invalidLegacy = await _client.GetAsync("/api/rooms?pageSize=51");
        Assert.That(invalidLegacy.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public async Task V1Rooms_WithUnknownCampusId_ReturnsNotFound()
    {
        var response = await _client.GetAsync("/api/v1/rooms?campusId=campus-does-not-exist");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task V1Rooms_WithoutCampusOrCoordinates_ReturnsNullDistanceToCampusKm()
    {
        _factory.RoomRepository.Upsert(new Room
        {
            Id = "v1-no-coords",
            CampusId = "campus-ictu",
            Title = "Phòng không cần tọa độ",
            Price = 1_900_000m,
            Area = 20,
            Address = "Thái Nguyên",
            RoomType = "private",
            Status = RoomStatus.Available,
            IsVerified = true
        });

        var response = await _client.GetAsync("/api/v1/rooms?minPrice=1500000");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var result = await response.Content.ReadFromJsonAsync<PagedResult<RoomListingDto>>();
        Assert.That(result, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(result!.TotalCount, Is.EqualTo(1));
            Assert.That(result.Items[0].CampusId, Is.EqualTo("campus-ictu"));
            Assert.That(result.Items[0].DistanceToCampusKm, Is.Null);
        });
    }

    [Test]
    public async Task V1Rooms_And_LegacyRooms_ReturnParityResultsWithRespectiveContracts()
    {
        _factory.RoomRepository.Upsert(new Room
        {
            Id = "parity-1",
            Title = "Phòng Parity",
            Price = 2_300_000m,
            Area = 26,
            Address = "55 Z115, Thái Nguyên",
            ThumbnailUrl = "https://cdn.test/parity.jpg",
            RoomType = "studio",
            Amenities = ["wifi"],
            Status = RoomStatus.Available,
            IsVerified = true,
            Latitude = 21.5880,
            Longitude = 105.8090
        });

        var query = "minPrice=2000000&maxPrice=3000000&latitude=21.5852&longitude=105.8073&radiusInKm=5&sortBy=price_asc&pageSize=10";
        var v1Response = await _client.GetAsync($"/api/v1/rooms?{query}");
        var legacyResponse = await _client.GetAsync($"/api/rooms?{query}");

        Assert.Multiple(() =>
        {
            Assert.That(v1Response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(legacyResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        });

        var v1Result = await v1Response.Content.ReadFromJsonAsync<PagedResult<RoomListingDto>>();
        var legacyResult = await legacyResponse.Content.ReadFromJsonAsync<SearchRoomsResult>();

        Assert.Multiple(() =>
        {
            Assert.That(v1Result, Is.Not.Null);
            Assert.That(legacyResult, Is.Not.Null);
            Assert.That(v1Result!.TotalCount, Is.EqualTo(legacyResult!.TotalCount));
            Assert.That(v1Result.Items[0].Id, Is.EqualTo(legacyResult.Items[0].Id));
            Assert.That(v1Result.Items[0].MonthlyRent, Is.EqualTo(legacyResult.Items[0].Price));
            Assert.That(v1Result.Items[0].AreaSquareMeters, Is.EqualTo(legacyResult.Items[0].Area));
            Assert.That(v1Result.Items[0].DistanceToCampusKm, Is.EqualTo(legacyResult.Items[0].DistanceInKm));
            Assert.That(v1Result.Items[0].Address, Is.EqualTo(legacyResult.Items[0].Address));
            Assert.That(v1Result.Items[0].ThumbnailUrl, Is.EqualTo(legacyResult.Items[0].ThumbnailUrl));
            Assert.That(v1Result.Items[0].RoomType, Is.EqualTo(legacyResult.Items[0].RoomType));
        });
    }
}
