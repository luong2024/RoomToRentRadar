using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using RoomToRentRadar.Models;
using RoomToRentRadar.Models.Contracts;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.Services;
using RoomToRentRadar.Utilities;

namespace RoomToRentRadarUnitTests;

public class RoomListViewModelTests
{
    private sealed class FakeListingsService : IListingsService
    {
        public int CallCount { get; private set; }
        public bool ShouldThrowNetworkError { get; set; }
        public TaskCompletionSource<bool>? Gate { get; set; }

        public async Task<PagedResult<RoomListingItemModel>> GetListingsAsync(
            string campusId,
            int pageIndex,
            int pageSize,
            string sortBy,
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            if (Gate is not null)
            {
                await Gate.Task;
            }

            if (ShouldThrowNetworkError)
            {
                throw new HttpRequestException("Simulated network disconnect");
            }

            // Giả lập tổng 25 phòng: Trang 1 = 20 phòng, Trang 2 = 5 phòng (< pageSize)
            int start = (pageIndex - 1) * pageSize + 1;
            int end = System.Math.Min(25, start + pageSize - 1);
            var items = new List<RoomListingItemModel>();

            for (int i = start; i <= end; i++)
            {
                items.Add(new RoomListingItemModel
                {
                    Id = $"room-{i:000}",
                    Title = $"Phòng #{i}",
                    Rent = 1_500_000m,
                    Area = 20,
                    DistanceMeters = i * 100,
                    IsVerified = true,
                    Status = "Available"
                });
            }

            return new PagedResult<RoomListingItemModel>
            {
                Items = items,
                PageIndex = pageIndex,
                PageSize = pageSize,
                TotalCount = 25,
                HasNextPage = pageIndex * pageSize < 25
            };
        }
    }

    private sealed class FakeQuickSearch : ISearchFilterService
    {
        public List<SearchListingsQueryContract> Requests { get; } = [];
        public TaskCompletionSource<SearchFilterFetchResult> NearResults { get; } = new();

        public Task<SearchFilterFetchResult> SearchAsync(
            SearchListingsQueryContract query, CancellationToken cancellationToken = default)
        {
            Requests.Add(query);
            return query.MaxDistanceMeters.HasValue
                ? NearResults.Task
                : Task.FromResult(Result($"price-{query.PageIndex}", query.PageIndex == 1));
        }

        public static SearchFilterFetchResult Result(string id, bool hasNext = false) => new(
            new SearchListingsResponseContract
            {
                Items = Enumerable.Range(0, hasNext ? RoomListViewModel.DefaultPageSize : 1)
                    .Select(index => new ListingCardDto { Id = $"{id}-{index}" }).ToList(),
                TotalCount = hasNext ? RoomListViewModel.DefaultPageSize + 1 : 1,
                HasNextPage = hasNext
            }, true);
    }

    [Test]
    public async Task QuickCategoryChange_DiscardsPreviousResponseAndKeepsFilterOnNextPage()
    {
        var search = new FakeQuickSearch();
        var vm = new RoomListViewModel(new FakeListingsService(), searchFilters: search);

        var nearby = vm.SelectQuickCategoryCommand.ExecuteAsync("near-ictu");
        await vm.SelectQuickCategoryCommand.ExecuteAsync("under-1.5");
        search.NearResults.SetResult(FakeQuickSearch.Result("near"));
        await nearby;
        await vm.LoadMoreListingsAsync();

        Assert.Multiple(() =>
        {
            Assert.That(search.Requests[0].MaxDistanceMeters, Is.EqualTo(500));
            Assert.That(search.Requests.Skip(1).Select(query => query.MaxRent), Is.All.EqualTo(1_500_000m));
            Assert.That(search.Requests.Select(query => query.PageIndex), Is.EqualTo(new[] { 1, 1, 2 }));
            Assert.That(vm.Listings.All(room => room.Id.StartsWith("price-")), Is.True);
            Assert.That(vm.Listings.Count, Is.EqualTo(RoomListViewModel.DefaultPageSize + 1));
        });
    }

    [Test]
    public async Task MockListingsService_Generates45VerifiedAvailableRoomsSortedByDistance()
    {
        var mockService = new MockListingsService();

        var page1 = await mockService.GetListingsAsync("ictu-main", 1, 20, "distance");
        var page2 = await mockService.GetListingsAsync("ictu-main", 2, 20, "distance");
        var page3 = await mockService.GetListingsAsync("ictu-main", 3, 20, "distance");

        Assert.Multiple(() =>
        {
            Assert.That(page1.TotalCount, Is.EqualTo(45));
            Assert.That(page1.Items.Count, Is.EqualTo(20));
            Assert.That(page1.HasNextPage, Is.True);

            Assert.That(page2.Items.Count, Is.EqualTo(20));
            Assert.That(page2.HasNextPage, Is.True);

            Assert.That(page3.Items.Count, Is.EqualTo(5));
            Assert.That(page3.HasNextPage, Is.False);

            // US01 AC4 & AC1: Tất cả đều Available + IsVerified và sắp xếp khoảng cách tăng dần
            var allItems = page1.Items.Concat(page2.Items).Concat(page3.Items).ToList();
            Assert.That(allItems.All(r => r.IsVerified && r.Status == "Available"), Is.True);
            Assert.That(allItems.Select(r => r.DistanceMeters), Is.Ordered.Ascending);
        });
    }

    [Test]
    public async Task LoadInitialThenLoadMore_SetsHasReachedEndWhenLessThanPageSize()
    {
        var fake = new FakeListingsService();
        var vm = new RoomListViewModel(fake);

        await vm.LoadInitialListingsAsync();
        Assert.That(vm.Listings.Count, Is.EqualTo(20));
        Assert.That(vm.HasReachedEnd, Is.False);

        await vm.LoadMoreListingsAsync();
        Assert.That(vm.Listings.Count, Is.EqualTo(25));
        Assert.That(vm.HasReachedEnd, Is.True);

        // Khi HasReachedEnd == true, gọi LoadMore tiếp sẽ bị chặn ngay, không gọi thêm API
        await vm.LoadMoreListingsAsync();
        Assert.That(fake.CallCount, Is.EqualTo(2));
    }

    [Test]
    public async Task LoadMoreListingsAsync_PreventsDuplicateConcurrentRequests()
    {
        var fake = new FakeListingsService();
        var vm = new RoomListViewModel(fake);
        await vm.LoadInitialListingsAsync();

        fake.Gate = new TaskCompletionSource<bool>();
        var firstMore = vm.LoadMoreListingsAsync();
        var duplicateMore = vm.LoadMoreListingsAsync(); // Bị chặn bởi khóa IsLoadingMore

        fake.Gate.SetResult(true);
        await Task.WhenAll(firstMore, duplicateMore);

        Assert.That(fake.CallCount, Is.EqualTo(2)); // 1 lần trang đầu + 1 lần trang 2
    }

    [Test]
    public async Task LoadInitialAndLoadMore_HandleNetworkErrorGracefully()
    {
        var fake = new FakeListingsService { ShouldThrowNetworkError = true };
        var vm = new RoomListViewModel(fake);

        await vm.LoadInitialListingsAsync();

        Assert.Multiple(() =>
        {
            Assert.That(vm.HasError, Is.True);
            Assert.That(vm.ErrorMessage, Is.Not.Empty);
            Assert.That(vm.IsLoading, Is.False);
            Assert.That(vm.IsRefreshing, Is.False);
        });
    }

    [Test]
    public void ThaiNguyenCampusCatalog_HasNineDistinctThaiNguyenUniversities()
    {
        var campuses = ThaiNguyenCampusCatalog.AllCampuses;

        Assert.Multiple(() =>
        {
            Assert.That(campuses.Count, Is.EqualTo(9));
            Assert.That(campuses.Select(c => c.CampusId).Distinct().Count(), Is.EqualTo(9));
            Assert.That(campuses.Select(c => c.CampusId), Does.Contain("ictu-main"));
            Assert.That(campuses.Select(c => c.CampusId), Does.Contain("tnut-main"));
            Assert.That(campuses.Select(c => c.CampusId), Does.Contain("tump-main"));
        });
    }

    [Test]
    public async Task SelectedCampusOption_UpdatesCampusIdSubtitleAndReloadsListings()
    {
        var listings = new MockListingsService();
        var vm = new RoomListViewModel(listings);
        await vm.LoadInitialListingsAsync();

        var tnut = ThaiNguyenCampusCatalog.FindByIdOrDefault("tnut-main");
        vm.SelectedCampusOption = tnut;
        await Task.Delay(350);

        Assert.Multiple(() =>
        {
            Assert.That(vm.SelectedCampusId, Is.EqualTo("tnut-main"));
            Assert.That(vm.SelectedCampusSubtitle, Is.EqualTo("Đã xác minh quanh TNUT"));
            Assert.That(vm.SortOptions[0].DisplayName, Is.EqualTo("Gần trường nhất"));
            Assert.That(vm.Listings, Is.Not.Empty);
            Assert.That(vm.Listings.All(r => r.CampusId == "tnut-main"), Is.True);
        });
    }

    [TestCase("near-campus", 500)]
    [TestCase("near-supermarket", 1200)]
    [TestCase("near-market", 1000)]
    [TestCase("near-square", 2000)]
    public async Task UnlockedQuickCategories_PassExpectedDistanceFilterAndUpdateActiveState(
        string category, int expectedMaxDistance)
    {
        var listings = new MockListingsService();
        var search = new MockSearchFilterService(listings);
        var vm = new RoomListViewModel(listings, searchFilters: search);

        await vm.SelectQuickCategoryCommand.ExecuteAsync(category);

        Assert.Multiple(() =>
        {
            Assert.That(vm.ActiveQuickCategory, Is.EqualTo(category));
            Assert.That(ThaiNguyenCampusCatalog.GetMaxDistanceMeters(category), Is.EqualTo(expectedMaxDistance));
            Assert.That(vm.Listings, Is.Not.Empty);
            Assert.That(vm.Listings.All(r => r.DistanceMeters <= expectedMaxDistance), Is.True);
        });
    }

    [Test]
    public async Task MockListingsService_ReturnsVerifiedAvailableRoomsForNonIctuCampus()
    {
        var mockService = new MockListingsService();

        var page = await mockService.GetListingsAsync("tnut-main", 1, 20, "distance");

        Assert.Multiple(() =>
        {
            Assert.That(page.TotalCount, Is.EqualTo(45));
            Assert.That(page.Items.Count, Is.EqualTo(20));
            Assert.That(page.Items.All(r => r.CampusId == "tnut-main" && r.IsVerified && r.Status == "Available"), Is.True);
            Assert.That(page.Items.Select(r => r.DistanceMeters), Is.Ordered.Ascending);
        });
    }

    [Test]
    public void MapFromLiveCampuses_DeduplicatesExtractsShortNameAndFallsBackWhenEmpty()
    {
        var live = ThaiNguyenCampusCatalog.MapFromLiveCampuses(
        [
            ("ictu-main", "ĐH CNTT & Truyền thông (ICTU)", 21.5850, 105.8066),
            ("ICTU-MAIN", "Duplicate ICTU", 21.5850, 105.8066),
            ("custom-tn", "Cao đẳng Kỹ thuật Thái Nguyên (TCT)", 21.5700, 105.8300),
            ("", "Invalid Campus", 0, 0)
        ]);
        var fallback = ThaiNguyenCampusCatalog.MapFromLiveCampuses([]);

        Assert.Multiple(() =>
        {
            Assert.That(live.Select(c => c.CampusId), Is.EqualTo(new[] { "ictu-main", "custom-tn" }));
            Assert.That(live[1].ShortName, Is.EqualTo("TCT"));
            Assert.That(fallback.Count, Is.EqualTo(9));
        });
    }

    [Test]
    public void ShouldFallbackEmptyCampus_OnlyTriggersForKnownNonDefaultCampusOnFirstEmptyPage()
    {
        Assert.Multiple(() =>
        {
            Assert.That(ThaiNguyenCampusCatalog.ShouldFallbackEmptyCampus("tnut-main", 1, 0, 0), Is.True);
            Assert.That(ThaiNguyenCampusCatalog.ShouldFallbackEmptyCampus("ictu-main", 1, 0, 0), Is.False);
            Assert.That(ThaiNguyenCampusCatalog.ShouldFallbackEmptyCampus("tnut-main", 2, 0, 0), Is.False);
            Assert.That(ThaiNguyenCampusCatalog.ShouldFallbackEmptyCampus("tnut-main", 1, 5, 0), Is.False);
            Assert.That(ThaiNguyenCampusCatalog.ShouldFallbackEmptyCampus("unknown-campus", 1, 0, 0), Is.False);
        });
    }

    [Test]
    public async Task LoadInitialListingsAsync_RefreshesCampusOptionsFromLiveProviderAndPreservesSelection()
    {
        var tnut = ThaiNguyenCampusCatalog.FindByIdOrDefault("tnut-main");
        var customLive = new[]
        {
            new CampusOptionItem("tnut-main", "TNUT", "ĐH Kỹ thuật Công nghiệp (TNUT)", 21.5536, 105.8473),
            new CampusOptionItem("new-campus", "NEW", "Cơ sở mới Thái Nguyên (NEW)", 21.5800, 105.8200)
        };
        var vm = new RoomListViewModel(
            new MockListingsService(),
            loadCampusesAsync: _ => Task.FromResult<IReadOnlyList<CampusOptionItem>>(customLive))
        {
            SelectedCampusId = tnut.CampusId
        };

        await vm.LoadInitialListingsAsync();

        Assert.Multiple(() =>
        {
            Assert.That(vm.CampusOptions.Select(c => c.CampusId), Is.EqualTo(new[] { "tnut-main", "new-campus" }));
            Assert.That(vm.SelectedCampusId, Is.EqualTo("tnut-main"));
            Assert.That(vm.SelectedCampusOption.ShortName, Is.EqualTo("TNUT"));
            Assert.That(vm.SelectedCampusSubtitle, Is.EqualTo("Đã xác minh quanh TNUT"));
        });
    }
}
