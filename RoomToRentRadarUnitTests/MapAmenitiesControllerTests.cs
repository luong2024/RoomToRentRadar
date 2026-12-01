using RoomToRentRadar.Models;
using RoomToRentRadar.Services.Api;
using RoomToRentRadar.Shared.Amenities;
using RoomToRentRadar.ViewModels;

namespace RoomToRentRadarUnitTests;

[TestFixture]
public class MapAmenitiesControllerTests
{
    private const double CentreLat = 10.703;
    private const double CentreLng = 106.703;

    [Test]
    public void NewController_EnablesAllSixCategoryChips()
    {
        var controller = CreateController(out _);

        Assert.Multiple(() =>
        {
            Assert.That(controller.Chips.Select(chip => chip.Category), Is.EqualTo(new[]
            {
                AmenityCategory.Education,
                AmenityCategory.Shopping,
                AmenityCategory.Transport,
                AmenityCategory.Healthcare,
                AmenityCategory.Administration,
                AmenityCategory.FoodLeisure
            }));
            Assert.That(controller.Chips.All(chip => chip.IsSelected), Is.True);
            Assert.That(controller.IsEnabled, Is.True);
            Assert.That(controller.Markers, Is.Empty);
            Assert.That(controller.HasMarkers, Is.False);
            Assert.That(controller.HasStatus, Is.False);
            Assert.That(controller.PendingRefresh.IsCompleted, Is.True);
        });
    }

    [Test]
    public void ChipLabels_UseVietnameseCategoryTitles()
    {
        var controller = CreateController(out _);

        Assert.That(
            controller.Chips.Select(chip => chip.Label),
            Is.EqualTo(new[]
            {
                "Giáo dục", "Mua sắm", "Giao thông", "Y tế", "Hành chính & an ninh", "Ăn uống & giải trí"
            }));
    }

    [Test]
    public async Task ViewportRefresh_LoadsMarkersOrderedByDistanceAndCapped()
    {
        var items = Enumerable.Range(0, 70)
            .Select(index => Item($"Điểm {index:00}", AmenityCategory.Education, 0.1 + index * 0.01))
            .ToArray();
        var controller = CreateController(out var client);
        client.Result = Found(Group(AmenityCategory.Education, 3d, items));

        await controller.RequestRefreshAsync(CentreLat, CentreLng);

        Assert.Multiple(() =>
        {
            Assert.That(client.Calls, Has.Count.EqualTo(1));
            Assert.That(client.Calls[0].Lat, Is.EqualTo(CentreLat));
            Assert.That(client.Calls[0].Lng, Is.EqualTo(CentreLng));
            Assert.That(client.Calls[0].Categories, Is.EqualTo(new[]
            {
                AmenityCategory.Education,
                AmenityCategory.Shopping,
                AmenityCategory.Transport,
                AmenityCategory.Healthcare,
                AmenityCategory.Administration,
                AmenityCategory.FoodLeisure
            }));
            Assert.That(controller.Markers, Has.Count.EqualTo(MapAmenitiesController.MaximumMarkers));
            Assert.That(controller.HasMarkers, Is.True);
            Assert.That(
                controller.Markers.Select(marker => marker.DistanceKm),
                Is.Ordered.Ascending);
            Assert.That(controller.Markers[0].Name, Is.EqualTo("Điểm 00"));
            Assert.That(controller.Attribution, Is.EqualTo("Powered by Google"));
            Assert.That(controller.HasAttribution, Is.True);
            Assert.That(controller.IsStale, Is.False);
            Assert.That(controller.StatusMessage, Is.Null);
            Assert.That(controller.IsLoading, Is.False);
        });
    }

    [Test]
    public async Task RapidViewportUpdates_DebounceIntoASingleRequestForTheLatestCentre()
    {
        var controller = CreateController(out var client, TimeSpan.FromMilliseconds(80));
        client.Result = Found(Group(AmenityCategory.Shopping, 1d, Item("Chợ", AmenityCategory.Shopping, 0.4)));

        var first = controller.RequestRefreshAsync(10.70, 106.70);
        var second = controller.RequestRefreshAsync(10.72, 106.72);
        await controller.PendingRefresh;
        await first;

        Assert.Multiple(() =>
        {
            Assert.That(client.Calls, Has.Count.EqualTo(1));
            Assert.That(client.Calls[0].Lat, Is.EqualTo(10.72));
            Assert.That(client.Calls[0].Lng, Is.EqualTo(106.72));
        });
    }

    [Test]
    public async Task TogglingCategory_RefreshesWithTheRemainingCategories()
    {
        var controller = CreateController(out var client);
        client.Result = Found(Group(AmenityCategory.Shopping, 1d, Item("Chợ", AmenityCategory.Shopping, 0.4)));
        await controller.RequestRefreshAsync(CentreLat, CentreLng);
        client.Calls.Clear();

        controller.ToggleCategory(AmenityCategory.Shopping);
        await controller.PendingRefresh;

        Assert.Multiple(() =>
        {
            Assert.That(controller.IsCategorySelected(AmenityCategory.Shopping), Is.False);
            Assert.That(client.Calls, Has.Count.EqualTo(1));
            Assert.That(client.Calls[0].Categories, Does.Not.Contain(AmenityCategory.Shopping));
            Assert.That(client.Calls[0].Categories, Has.Count.EqualTo(5));
        });
    }

    [Test]
    public async Task TogglingTheLastSelectedCategory_IsRefusedAndKeepsTheLayerVisible()
    {
        var controller = CreateController(out var client);
        await controller.RequestRefreshAsync(CentreLat, CentreLng);
        client.Calls.Clear();
        foreach (var category in controller.Chips
                     .Select(chip => chip.Category)
                     .Where(category => category != AmenityCategory.FoodLeisure))
        {
            controller.ToggleCategory(category);
        }
        await controller.PendingRefresh;
        client.Calls.Clear();

        controller.ToggleCategory(AmenityCategory.FoodLeisure);

        Assert.Multiple(() =>
        {
            Assert.That(controller.IsCategorySelected(AmenityCategory.FoodLeisure), Is.True);
            Assert.That(controller.StatusMessage, Is.EqualTo("Chọn ít nhất một nhóm tiện ích."));
            Assert.That(controller.HasStatus, Is.True);
            Assert.That(client.Calls, Is.Empty);
        });
    }

    [Test]
    public async Task FailedRefresh_KeepsPreviousMarkersAndExplainsTheFailure()
    {
        var controller = CreateController(out var client);
        client.Result = Found(
            Group(AmenityCategory.Education, 3d,
                Item("Trường A", AmenityCategory.Education, 0.3),
                Item("Trường B", AmenityCategory.Education, 0.5)));
        await controller.RequestRefreshAsync(CentreLat, CentreLng);
        client.Exception = new HttpRequestException("offline");

        await controller.RequestRefreshAsync(10.75, 106.75);

        Assert.Multiple(() =>
        {
            Assert.That(controller.Markers, Has.Count.EqualTo(2));
            Assert.That(controller.HasMarkers, Is.True);
            Assert.That(controller.StatusMessage,
                Is.EqualTo("Không tải được tiện ích quanh khu vực này. Kiểm tra kết nối rồi thử lại."));
            Assert.That(controller.IsLoading, Is.False);
        });
    }

    [Test]
    public async Task UnavailableResponse_KeepsMarkersAndFlagsIncompleteData()
    {
        var controller = CreateController(out var client);
        client.Result = Found(
            Group(AmenityCategory.Transport, 1.5d, Item("Ga xe buýt", AmenityCategory.Transport, 0.9)));
        await controller.RequestRefreshAsync(CentreLat, CentreLng);
        client.Result = new AmenitiesFetchResult(
            AmenitiesFetchOutcome.Found,
            new NearbyAmenitiesResponse(
                new DateTime(2026, 11, 30, 8, 0, 0, DateTimeKind.Utc),
                Stale: true,
                Unavailable: true,
                "Powered by Google",
                []));

        await controller.RequestRefreshAsync(CentreLat, CentreLng);

        Assert.Multiple(() =>
        {
            Assert.That(controller.Markers, Has.Count.EqualTo(1));
            Assert.That(controller.Markers[0].Name, Is.EqualTo("Ga xe buýt"));
            Assert.That(controller.IsStale, Is.True);
            Assert.That(controller.StatusMessage,
                Is.EqualTo("Một phần tiện ích quanh đây chưa tải được. Các điểm đang hiển thị có thể chưa đầy đủ."));
        });
    }

    [Test]
    public async Task RateLimitedResponse_ReportsRetryDelay()
    {
        var controller = CreateController(out var client);
        client.Result = new AmenitiesFetchResult(
            AmenitiesFetchOutcome.RateLimited, null, TimeSpan.FromSeconds(45));

        await controller.RequestRefreshAsync(CentreLat, CentreLng);

        Assert.Multiple(() =>
        {
            Assert.That(controller.Markers, Is.Empty);
            Assert.That(controller.StatusMessage, Is.EqualTo("Hệ thống đang nhận nhiều yêu cầu. Thử lại sau 45 giây."));
        });
    }

    [Test]
    public async Task EmptyResult_ClearsMarkersAndShowsTheEmptyMessage()
    {
        var controller = CreateController(out var client);
        client.Result = Found(
            Group(AmenityCategory.Education, 3d),
            Group(AmenityCategory.Shopping, 1d));

        await controller.RequestRefreshAsync(CentreLat, CentreLng);

        Assert.Multiple(() =>
        {
            Assert.That(controller.Markers, Is.Empty);
            Assert.That(controller.HasMarkers, Is.False);
            Assert.That(controller.StatusMessage,
                Is.EqualTo("Không tìm thấy tiện ích nào quanh khu vực này."));
        });
    }

    [Test]
    public async Task ReturningToTheSameViewport_RequestsAgainSoProvidersCanRefresh()
    {
        var controller = CreateController(out var client);
        await controller.RequestRefreshAsync(CentreLat, CentreLng);
        await controller.RequestRefreshAsync(CentreLat, CentreLng);

        Assert.That(client.Calls, Has.Count.EqualTo(2));
    }

    [Test]
    public async Task Cancel_DuringDebounce_SkipsTheProviderCall()
    {
        var controller = CreateController(out var client, TimeSpan.FromMilliseconds(120));

        var pending = controller.RequestRefreshAsync(CentreLat, CentreLng);
        controller.Cancel();
        await pending;

        Assert.That(client.Calls, Is.Empty);
    }

    [Test]
    public async Task Cancel_WhileLoading_DoesNotApplyTheLateResponse()
    {
        var controller = CreateController(out var client, TimeSpan.Zero);
        var gate = new TaskCompletionSource<AmenitiesFetchResult>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        client.ResultTask = gate.Task;

        var pending = controller.RequestRefreshAsync(CentreLat, CentreLng);
        await client.Started.Task;
        controller.Cancel();
        gate.SetResult(Found(
            Group(AmenityCategory.Education, 3d, Item("Trường muộn", AmenityCategory.Education, 0.3))));
        await pending;

        Assert.Multiple(() =>
        {
            Assert.That(controller.Markers, Is.Empty);
            Assert.That(controller.IsLoading, Is.False);
        });
    }

    [Test]
    public async Task DisablingTheLayer_CancelsWorkAndSignalsARedraw()
    {
        var controller = CreateController(out var client, TimeSpan.FromMilliseconds(120));
        var redraws = 0;
        controller.MarkersChanged += (_, _) => redraws++;

        var pending = controller.RequestRefreshAsync(CentreLat, CentreLng);
        controller.SetEnabled(false);
        await pending;

        Assert.Multiple(() =>
        {
            Assert.That(controller.IsEnabled, Is.False);
            Assert.That(redraws, Is.EqualTo(1));
            Assert.That(client.Calls, Is.Empty);
        });

        controller.SetEnabled(true);
        await controller.PendingRefresh;

        Assert.Multiple(() =>
        {
            Assert.That(controller.IsEnabled, Is.True);
            Assert.That(client.Calls, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task DisabledLayer_DoesNotRefreshOnCategoryOrViewportChanges()
    {
        var controller = CreateController(out var client);
        controller.SetEnabled(false);

        controller.ToggleCategory(AmenityCategory.Shopping);
        controller.UpdateViewport(CentreLat, CentreLng);
        await controller.PendingRefresh;

        Assert.Multiple(() =>
        {
            Assert.That(client.Calls, Is.Empty);
            Assert.That(controller.IsCategorySelected(AmenityCategory.Shopping), Is.False);
        });
    }

    private static MapAmenitiesController CreateController(
        out FakeAmenitiesClient client,
        TimeSpan? debounceDelay = null)
    {
        client = new FakeAmenitiesClient();
        return new MapAmenitiesController(client, debounceDelay ?? TimeSpan.Zero);
    }

    private static NearbyAmenityDto Item(string name, AmenityCategory category, double distanceKm)
        => new(
            $"place-{name}",
            name,
            category,
            10.7 + distanceKm / 100,
            106.7 + distanceKm / 100,
            distanceKm,
            null,
            null);

    private static AmenityGroupDto Group(
        AmenityCategory category,
        double radiusKm,
        params NearbyAmenityDto[] items)
        => new(category, radiusKm, items);

    private static NearbyAmenitiesResponse Response(params AmenityGroupDto[] groups)
        => new(new DateTime(2026, 11, 30, 8, 0, 0, DateTimeKind.Utc), false, false, "Powered by Google", groups);

    private static AmenitiesFetchResult Found(params AmenityGroupDto[] groups)
        => new(AmenitiesFetchOutcome.Found, Response(groups), null);

    private sealed class FakeAmenitiesClient : IAmenitiesApiClient
    {
        public AmenitiesFetchResult Result { get; set; } = new(
            AmenitiesFetchOutcome.Found,
            Response(),
            null);

        public Exception? Exception { get; set; }

        public Task<AmenitiesFetchResult>? ResultTask { get; set; }

        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public List<AreaCall> Calls { get; } = [];

        public Task<AmenitiesFetchResult> GetForListingAsync(
            Guid listingId,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public async Task<AmenitiesFetchResult> GetForAreaAsync(
            double lat,
            double lng,
            IReadOnlyList<AmenityCategory>? categories = null,
            CancellationToken cancellationToken = default)
        {
            Calls.Add(new AreaCall(lat, lng, categories?.ToArray() ?? []));
            Started.TrySetResult();

            if (ResultTask is { } task)
            {
                return await task.WaitAsync(cancellationToken);
            }

            if (Exception is { } exception)
            {
                throw exception;
            }

            return Result;
        }
    }

    private sealed record AreaCall(double Lat, double Lng, IReadOnlyList<AmenityCategory> Categories);
}
