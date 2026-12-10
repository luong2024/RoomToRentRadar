using RoomToRentRadar.Models.RoomListings;
using RoomToRentRadar.Services.RoomListings;
using RoomToRentRadar.Infrastructure.Api;

namespace RoomToRentRadarUnitTests.Features.RoomListings;

[TestFixture]
public class RoomListingsServiceTests
{
    [TestCase(50, 30, 22, 50, 30)]
    [TestCase(0, 0, 22, 40, 22)]
    [TestCase(0, 0, null, 40, 18)]
    public void Mapper_UsesSamePriceAndAreaForBothModels(int rent, double canonicalArea, double? areaSqm, int price, double area)
    {
        var dto = new RoomListingApiDto
        {
            MonthlyRent = rent, Price = 40, AreaSquareMeters = canonicalArea, AreaSqm = areaSqm, Area = 18
        };
        var model = RoomListingApiMapper.ToModel(dto);
        var summary = RoomListingApiMapper.ToSummaryDto(dto);
        Assert.That((model.Price, model.AreaSqm), Is.EqualTo(((decimal)price, area)));
        Assert.That((summary.Price, summary.Area), Is.EqualTo(((decimal)price, area)));
    }

    [Test]
    public async Task SearchRoomsAsync_PreservesServerActiveFilters()
    {
        string[] filters = ["MinPrice", "MaxArea", "RoomType", "Keyword", "Latitude", "Longitude", "RadiusInKm", "Amenities"];
        var page = new PagedResponse<RoomListingApiDto>([], 1, 10, 0) { ActiveFilters = filters };
        var service = new RoomListingsService(new FakeApiClient(_ => page));
        var result = await service.SearchRoomsAsync(new RoomSearchCriteria { Keyword = "studio" });
        Assert.That(result.ActiveFilters, Is.EqualTo(filters));
    }

    [Test]
    public async Task GetRoomListingsAsync_WhenApiSucceeds_ReturnsApiResultAndBuildsCorrectQuery()
    {
        // Arrange
        string? capturedEndpoint = null;
        var expectedResponse = new PagedResponse<RoomListingApiDto>(
            Items:
            [
                new RoomListingApiDto
                {
                    Id = "api-room-1",
                    Title = "Phòng từ API",
                    MonthlyRent = 1_700_000m,
                    AreaSquareMeters = 22,
                    Address = "Z115 Quyết Thắng",
                    DistanceToCampusKm = 0.5,
                    CampusId = "campus-ictu",
                    IsVerified = true
                }
            ],
            Page: 2,
            PageSize: 6,
            TotalCount: 10);

        var fakeApiClient = new FakeApiClient(endpoint =>
        {
            capturedEndpoint = endpoint;
            return expectedResponse;
        });

        var service = new RoomListingsService(fakeApiClient);

        // Act
        var result = await service.GetRoomListingsAsync(2, 6, RoomSortOption.PriceAsc);

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(capturedEndpoint, Is.EqualTo("api/v1/rooms?campusId=campus-ictu&page=2&pageSize=6&sortBy=price&sortOrder=asc"));
            Assert.That(result.Items, Has.Count.EqualTo(1));
            Assert.That(result.Items[0].Id, Is.EqualTo("api-room-1"));
            Assert.That(result.Items[0].Price, Is.EqualTo(1_700_000m));
            Assert.That(result.Items[0].AreaSqm, Is.EqualTo(22));
            Assert.That(result.Items[0].IsVerified, Is.True);
            Assert.That(result.TotalCount, Is.EqualTo(10));
        });
    }

    [Test]
    public async Task GetRoomListingsAsync_WhenApiUnreachableAndDebugFallbackEnabled_ReturnsSortedMockPage()
    {
        // Arrange
        var fakeApiClient = new FakeApiClient(_ => throw new HttpRequestException("Backend offline"));
        var service = new FallbackRoomListingsService(
            new RoomListingsService(fakeApiClient),
            new MockRoomListingsService());

        // Act
        var page1 = await service.GetRoomListingsAsync(1, 5, RoomSortOption.PriceAsc);
        var page2 = await service.GetRoomListingsAsync(2, 5, RoomSortOption.PriceAsc);

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(page1.Items, Has.Count.EqualTo(5));
            Assert.That(page2.Items, Has.Count.EqualTo(5));
            Assert.That(page1.TotalCount, Is.GreaterThanOrEqualTo(10));
            Assert.That(page1.Items.Select(r => r.Price), Is.Ordered.Ascending);
            Assert.That(page2.Items[0].Price, Is.GreaterThanOrEqualTo(page1.Items[^1].Price));
        });
    }

    [Test]
    public void GetRoomListingsAsync_WhenApiUnreachableAndDebugFallbackDisabled_PropagatesException()
    {
        // Arrange
        var fakeApiClient = new FakeApiClient(_ => throw new HttpRequestException("Backend offline"));
        var service = new RoomListingsService(fakeApiClient);

        // Act & Assert
        Assert.ThrowsAsync<HttpRequestException>(() =>
            service.GetRoomListingsAsync(1, 6, RoomSortOption.DistanceAsc));
    }

    [Test]
    public async Task GetRoomByIdAsync_WhenApiUnreachableAndDebugFallbackEnabled_ReturnsMatchingMockRoom()
    {
        // Arrange
        var fakeApiClient = new FakeApiClient(_ => throw new HttpRequestException("Backend offline"));
        var service = new FallbackRoomListingsService(
            new RoomListingsService(fakeApiClient),
            new MockRoomListingsService());

        // Act
        var room = await service.GetRoomByIdAsync("room-ictu-001");

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(room, Is.Not.Null);
            Assert.That(room!.Id, Is.EqualTo("room-ictu-001"));
            Assert.That(room.IsVerified, Is.False);
        });
    }

    [Test]
    public async Task GetRoomListingsAsync_WhenDebugFallbackUsed_AllMockRoomsAreUnverified()
    {
        // Arrange
        var fakeApiClient = new FakeApiClient(_ => throw new HttpRequestException("Backend offline"));
        var service = new FallbackRoomListingsService(
            new RoomListingsService(fakeApiClient),
            new MockRoomListingsService());

        // Act
        var page = await service.GetRoomListingsAsync(1, 50, RoomSortOption.DistanceAsc);

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(page.Items, Is.Not.Empty);
            Assert.That(page.Items.All(r => !r.IsVerified), Is.True);
        });
    }

    [Test]
    public async Task GetRoomListingsAsync_WhenSearchProvided_CallsV1RoomsWithKeywordQuery()
    {
        // Arrange
        string? capturedEndpoint = null;
        var fakeApiClient = new FakeApiClient(endpoint =>
        {
            capturedEndpoint = endpoint;
            return new PagedResponse<RoomListingApiDto>([], 1, 6, 0);
        });
        var service = new RoomListingsService(fakeApiClient);

        // Act
        await service.GetRoomListingsAsync(1, 6, RoomSortOption.DistanceAsc, search: "  air conditioner & loft  ");

        // Assert
        Assert.That(capturedEndpoint, Is.EqualTo(
            "api/v1/rooms?campusId=campus-ictu&page=1&pageSize=6&sortBy=distance&sortOrder=asc&keyword=air%20conditioner%20%26%20loft"));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    public async Task GetRoomListingsAsync_WhenSearchEmpty_OmitsSearchQuery(string? search)
    {
        // Arrange
        string? capturedEndpoint = null;
        var fakeApiClient = new FakeApiClient(endpoint =>
        {
            capturedEndpoint = endpoint;
            return new PagedResponse<RoomListingApiDto>([], 1, 6, 0);
        });
        var service = new RoomListingsService(fakeApiClient);

        // Act
        await service.GetRoomListingsAsync(1, 6, RoomSortOption.DistanceAsc, search);

        // Assert
        Assert.That(capturedEndpoint, Is.EqualTo("api/v1/rooms?campusId=campus-ictu&page=1&pageSize=6&sortBy=distance&sortOrder=asc"));
    }

    [Test]
    public async Task GetRoomListingsAsync_WhenFallbackSearch_FiltersWholeCatalogBeforePaging()
    {
        // Arrange
        var fakeApiClient = new FakeApiClient(_ => throw new HttpRequestException("Backend offline"));
        var service = new FallbackRoomListingsService(
            new RoomListingsService(fakeApiClient),
            new MockRoomListingsService());

        // Act: page size 1 forces matches beyond the first page to be reachable only via paging
        var page1 = await service.GetRoomListingsAsync(1, 1, RoomSortOption.DistanceAsc, "Air conditioner");
        var page2 = await service.GetRoomListingsAsync(2, 1, RoomSortOption.DistanceAsc, "Air conditioner");

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(page1.TotalCount, Is.GreaterThan(1));
            Assert.That(page1.Items, Has.Count.EqualTo(1));
            Assert.That(page2.Items, Has.Count.EqualTo(1));
            Assert.That(page2.Items[0].Id, Is.Not.EqualTo(page1.Items[0].Id));
            Assert.That(page1.Items.Concat(page2.Items).All(r =>
                r.Title.Contains("Air conditioner", StringComparison.OrdinalIgnoreCase) ||
                r.Address.Contains("Air conditioner", StringComparison.OrdinalIgnoreCase) ||
                r.Amenities.Any(a => a.Contains("Air conditioner", StringComparison.OrdinalIgnoreCase))), Is.True);
        });
    }

    [Test]
    public async Task GetRoomListingsAsync_WhenFilterProvided_CallsV1RoomsWithUnifiedFilterParamsAndPreservesServerOrder()
    {
        // Arrange
        string? capturedEndpoint = null;
        var fakeApiClient = new FakeApiClient(endpoint =>
        {
            capturedEndpoint = endpoint;
            return new PagedResponse<RoomListingApiDto>(
                Items:
                [
                    new RoomListingApiDto { Id = "room-1", Title = "Room 1", MonthlyRent = 1_400_000m, AreaSquareMeters = 18, DistanceToCampusKm = 0.4, IsVerified = true },
                    new RoomListingApiDto { Id = "room-2", Title = "Room 2", MonthlyRent = 1_900_000m, AreaSquareMeters = 20, DistanceToCampusKm = 0.9, IsVerified = true }
                ],
                Page: 1,
                PageSize: 6,
                TotalCount: 2);
        });
        var service = new RoomListingsService(fakeApiClient);
        var filter = new RoomFilterCriteria
        {
            MinPrice = 1_000_000m,
            MaxPrice = 2_000_000m,
            RoomType = "private",
            Amenities = ["aircon", "wifi"]
        };

        // Act
        var result = await service.GetRoomListingsAsync(1, 6, RoomSortOption.PriceAsc, search: "z115", filter: filter);

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(
                capturedEndpoint,
                Is.EqualTo("api/v1/rooms?campusId=campus-ictu&page=1&pageSize=6&sortBy=price&sortOrder=asc&keyword=z115&minPrice=1000000&maxPrice=2000000&roomType=private&amenities=aircon&amenities=wifi"));
            Assert.That(result.Items.Select(r => r.Id), Is.EqualTo(new[] { "room-1", "room-2" }));
            Assert.That(result.TotalCount, Is.EqualTo(2));
        });
    }

    [Test]
    public async Task SearchRoomsAsync_CallsUnifiedV1RoomsEndpointAndMapsUnifiedDto()
    {
        // Arrange
        string? capturedEndpoint = null;
        var fakeApiClient = new FakeApiClient(endpoint =>
        {
            capturedEndpoint = endpoint;
            return new PagedResponse<RoomListingApiDto>(
                Items:
                [
                    new RoomListingApiDto
                    {
                        Id = "room-u1",
                        Title = "Phòng trọ mới",
                        MonthlyRent = 2_200_000m,
                        AreaSquareMeters = 24,
                        Address = "99 Z115, Thái Nguyên",
                        ThumbnailUrl = "https://cdn.test/u1.jpg",
                        DistanceToCampusKm = null,
                        RoomType = "private",
                        IsVerified = true,
                        Amenities = ["wifi"]
                    }
                ],
                Page: 1,
                PageSize: 10,
                TotalCount: 1);
        });
        var service = new RoomListingsService(fakeApiClient);
        var criteria = new RoomSearchCriteria
        {
            MinPrice = 1_500_000m,
            MaxPrice = 2_500_000m,
            MinArea = 20,
            RoomType = "private",
            PageNumber = 1,
            PageSize = 10
        };

        // Act
        var result = await service.SearchRoomsAsync(criteria);

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(capturedEndpoint, Does.StartWith("api/v1/rooms?"));
            Assert.That(capturedEndpoint, Does.Not.Contain("api/rooms?"));
            Assert.That(result.TotalCount, Is.EqualTo(1));
            Assert.That(result.Items, Has.Count.EqualTo(1));
            Assert.That(result.Items[0].Price, Is.EqualTo(2_200_000m));
            Assert.That(result.Items[0].Area, Is.EqualTo(24));
            Assert.That(result.Items[0].Address, Is.EqualTo("99 Z115, Thái Nguyên"));
            Assert.That(result.Items[0].ThumbnailUrl, Is.EqualTo("https://cdn.test/u1.jpg"));
            Assert.That(result.Items[0].DistanceInKm, Is.Null);
        });
    }

    [Test]
    public async Task GetRoomListingsAsync_WhenFallbackFilter_FiltersBeforePagingAndUpdatesTotalCount()
    {
        // Arrange
        var fakeApiClient = new FakeApiClient(_ => throw new HttpRequestException("Backend offline"));
        var service = new FallbackRoomListingsService(
            new RoomListingsService(fakeApiClient),
            new MockRoomListingsService());
        var filter = new RoomFilterCriteria
        {
            MinPrice = 1_000_000m,
            MaxPrice = 2_000_000m,
            RoomType = "private",
            Amenities = ["aircon"]
        };

        // Act
        var page1 = await service.GetRoomListingsAsync(1, 2, RoomSortOption.PriceAsc, filter: filter);
        var page2 = await service.GetRoomListingsAsync(2, 2, RoomSortOption.PriceAsc, filter: filter);

        // Assert
        var allFilteredItems = page1.Items.Concat(page2.Items).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(page1.TotalCount, Is.EqualTo(allFilteredItems.Count));
            Assert.That(page1.TotalCount, Is.GreaterThan(2));
            Assert.That(allFilteredItems.All(r =>
                r.Price is >= 1_000_000m and <= 2_000_000m &&
                string.Equals(r.RoomType, "private", StringComparison.OrdinalIgnoreCase) &&
                r.Amenities.Any(a => a.Contains("Air conditioner", StringComparison.OrdinalIgnoreCase))), Is.True);
        });
    }

    [TestCase(RoomSortOption.DistanceAsc, "distance", "asc")]
    [TestCase(RoomSortOption.PriceAsc, "price", "asc")]
    [TestCase(RoomSortOption.PriceDesc, "price", "desc")]
    public async Task GetRoomListingsAsync_WithSortOption_MapsToExpectedSortByAndSortOrder(
        RoomSortOption sortOption,
        string expectedSortBy,
        string expectedSortOrder)
    {
        // Arrange
        string? capturedEndpoint = null;
        var fakeApiClient = new FakeApiClient(endpoint =>
        {
            capturedEndpoint = endpoint;
            return new PagedResponse<RoomListingApiDto>([], 1, 6, 0);
        });
        var service = new RoomListingsService(fakeApiClient);

        // Act
        await service.GetRoomListingsAsync(1, 6, sortOption);

        // Assert
        Assert.That(
            capturedEndpoint,
            Is.EqualTo($"api/v1/rooms?campusId=campus-ictu&page=1&pageSize=6&sortBy={expectedSortBy}&sortOrder={expectedSortOrder}"));
    }

    [Test]
    public async Task GetRoomByIdAsync_WhenApiSucceeds_MapsDtoToModel()
    {
        // Arrange
        string? capturedEndpoint = null;
        var dto = new RoomListingApiDto
        {
            Id = "room-v1-99",
            Title = "Phòng trọ sinh viên chất lượng cao",
            MonthlyRent = 2_100_000m,
            AreaSquareMeters = 25,
            DistanceToCampusKm = 0.4,
            Address = "Đường Z115, Quyết Thắng",
            ThumbnailUrl = "https://example.com/room99.jpg",
            IsVerified = true,
            Amenities = ["Điều hòa", "Nóng lạnh"]
        };

        var fakeApiClient = new FakeApiClient(endpoint =>
        {
            capturedEndpoint = endpoint;
            return dto;
        });
        var service = new RoomListingsService(fakeApiClient);

        // Act
        var result = await service.GetRoomByIdAsync("room-v1-99");

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(capturedEndpoint, Is.EqualTo("api/rooms/room-v1-99"));
            Assert.That(result, Is.Not.Null);
            Assert.That(result!.Id, Is.EqualTo("room-v1-99"));
            Assert.That(result.Price, Is.EqualTo(2_100_000m));
            Assert.That(result.AreaSqm, Is.EqualTo(25));
            Assert.That(result.DistanceToCampusKm, Is.EqualTo(0.4));
            Assert.That(result.IsVerified, Is.True);
            Assert.That(result.Amenities, Is.EqualTo(new[] { "Điều hòa", "Nóng lạnh" }));
        });
    }

    [Test]
    public async Task GetRoomListingsAsync_WhenApiReturnsPublishedUnverifiedAndLegacyVerifiedRooms_PreservesAllItemsAndVerificationFlag()
    {
        // Arrange (T1.4 / US01: Explore shows publicly published listings without requiring a verification badge)
        var apiResponse = new PagedResponse<RoomListingApiDto>(
            Items:
            [
                new RoomListingApiDto
                {
                    Id = "room-published-unverified",
                    Title = "Phòng mới đăng gần ICTU",
                    MonthlyRent = 1_650_000m,
                    AreaSquareMeters = 20,
                    DistanceToCampusKm = 0.35,
                    IsVerified = false,
                    Address = "Ngõ 15, Đường Z115",
                    ThumbnailUrl = "https://cdn.roomradar.vn/pub-1.jpg",
                    IsAvailable = true
                },
                new RoomListingApiDto
                {
                    Id = "room-legacy-verified",
                    Title = "Phòng đã xác thực cũ",
                    MonthlyRent = 1_800_000m,
                    AreaSquareMeters = 22,
                    DistanceToCampusKm = 0.8,
                    IsVerified = true,
                    Address = "Đường Z115, Quyết Thắng",
                    ThumbnailUrl = "https://cdn.roomradar.vn/ver-1.jpg",
                    IsAvailable = true
                }
            ],
            Page: 1,
            PageSize: 10,
            TotalCount: 2);

        var fakeApiClient = new FakeApiClient(_ => apiResponse);
        var service = new RoomListingsService(fakeApiClient);

        // Act
        var result = await service.GetRoomListingsAsync(1, 10, RoomSortOption.DistanceAsc);

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(result.TotalCount, Is.EqualTo(2));
            Assert.That(result.Items, Has.Count.EqualTo(2));

            Assert.That(result.Items[0].Id, Is.EqualTo("room-published-unverified"));
            Assert.That(result.Items[0].Title, Is.EqualTo("Phòng mới đăng gần ICTU"));
            Assert.That(result.Items[0].Price, Is.EqualTo(1_650_000m));
            Assert.That(result.Items[0].AreaSqm, Is.EqualTo(20));
            Assert.That(result.Items[0].DistanceToCampusKm, Is.EqualTo(0.35));
            Assert.That(result.Items[0].IsVerified, Is.False);
            Assert.That(result.Items[0].IsAvailable, Is.True);

            Assert.That(result.Items[1].Id, Is.EqualTo("room-legacy-verified"));
            Assert.That(result.Items[1].IsVerified, Is.True);
        });
    }

    [TestCase(true, 0)]
    [TestCase(false, 1)]
    public async Task SearchRoomsAsync_WhenPrimaryThrowsTaskCanceledException_DistinguishesCancellationFromTimeout(
        bool isCallerCanceled,
        int expectedFallbackCalls)
    {
        // Arrange
        using var cts = new CancellationTokenSource();
        if (isCallerCanceled)
        {
            cts.Cancel();
        }

        var fakeApiClient = new FakeApiClient(_ => throw new TaskCanceledException("Simulated timeout or cancel"));
        var primary = new RoomListingsService(fakeApiClient);
        var fallbackSpy = new CountingFallbackRoomListingsService(new MockRoomListingsService());
        var service = new FallbackRoomListingsService(primary, fallbackSpy);
        var criteria = new RoomSearchCriteria { Keyword = "Air conditioner", PageNumber = 1, PageSize = 5 };

        // Act & Assert
        if (isCallerCanceled)
        {
            Assert.ThrowsAsync<TaskCanceledException>(() => service.SearchRoomsAsync(criteria, cts.Token));
            Assert.That(fallbackSpy.SearchCalls, Is.EqualTo(expectedFallbackCalls));
        }
        else
        {
            var result = await service.SearchRoomsAsync(criteria, cts.Token);
            Assert.Multiple(() =>
            {
                Assert.That(fallbackSpy.SearchCalls, Is.EqualTo(expectedFallbackCalls));
                Assert.That(result.TotalCount, Is.GreaterThan(0));
                Assert.That(result.Items, Is.Not.Empty);
            });
        }
    }

    private sealed class CountingFallbackRoomListingsService(IRoomListingsService inner) : IRoomListingsService
    {
        public int SearchCalls { get; private set; }

        public Task<PagedResponse<RoomListItemModel>> GetRoomListingsAsync(
            int page,
            int pageSize,
            RoomSortOption sortBy = RoomSortOption.DistanceAsc,
            string? search = null,
            RoomFilterCriteria? filter = null,
            CancellationToken cancellationToken = default) =>
            inner.GetRoomListingsAsync(page, pageSize, sortBy, search, filter, cancellationToken);

        public Task<RoomListItemModel?> GetRoomByIdAsync(string roomId, CancellationToken cancellationToken = default) =>
            inner.GetRoomByIdAsync(roomId, cancellationToken);

        public Task<SearchRoomsResult> SearchRoomsAsync(
            RoomSearchCriteria criteria,
            CancellationToken cancellationToken = default)
        {
            SearchCalls++;
            return inner.SearchRoomsAsync(criteria, cancellationToken);
        }
    }

    private sealed class FakeApiClient(Func<string, object?> handler) : IApiClient
    {
        public Task<TResponse?> GetAsync<TResponse>(string endpoint, CancellationToken cancellationToken = default)
        {
            var result = handler(endpoint);
            return Task.FromResult((TResponse?)result);
        }

        public Task<TResponse?> PutAsync<TRequest, TResponse>(string endpoint, TRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult<TResponse?>(default);
    }
}
