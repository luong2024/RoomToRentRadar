using RoomToRentRadar.Models;
using RoomToRentRadar.Services.Api;
using RoomToRentRadar.Shared.Nearby;
using RoomToRentRadar.ViewModels;

namespace RoomToRentRadarUnitTests;

[TestFixture]
public class MapAmenitiesControllerTests
{
    private const double CentreLat = 10.703;
    private const double CentreLng = 106.703;
    private const double ViewportRadiusKm = 3d;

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
                AmenityCategory.Health,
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
                "Giáo dục", "Mua sắm", "Giao thông", "Y tế", "Hành chính", "Ăn uống & giải trí"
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

        await controller.RequestRefreshAsync(CentreLat, CentreLng, ViewportRadiusKm);

        Assert.Multiple(() =>
        {
            Assert.That(client.Calls, Has.Count.EqualTo(1));
            Assert.That(client.Calls[0].Lat, Is.EqualTo(CentreLat));
            Assert.That(client.Calls[0].Lng, Is.EqualTo(CentreLng));
            Assert.That(client.Calls[0].RadiusKm, Is.EqualTo(ViewportRadiusKm));
            Assert.That(client.Calls[0].Categories, Is.EqualTo(new[]
            {
                AmenityCategory.Education,
                AmenityCategory.Shopping,
                AmenityCategory.Transport,
                AmenityCategory.Health,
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
    public async Task ViewportRadius_IsClampedToTheSupportedRange()
    {
        var controller = CreateController(out var client);
        client.Result = Found(Group(AmenityCategory.Shopping, 1d, Item("Chợ", AmenityCategory.Shopping, 0.4)));

        await controller.RequestRefreshAsync(CentreLat, CentreLng, 0.05);
        await controller.RequestRefreshAsync(CentreLat, CentreLng, 20d);

        Assert.Multiple(() =>
        {
            Assert.That(client.Calls, Has.Count.EqualTo(2));
            Assert.That(client.Calls[0].RadiusKm, Is.EqualTo(MapAmenitiesController.MinRadiusKm));
            Assert.That(client.Calls[1].RadiusKm, Is.EqualTo(MapAmenitiesController.MaxRadiusKm));
        });
    }

    [Test]
    public async Task UpdateViewport_RefreshesWithTheClampedRadius()
    {
        var controller = CreateController(out var client);
        client.Result = Found(Group(AmenityCategory.Shopping, 1d, Item("Chợ", AmenityCategory.Shopping, 0.4)));

        controller.UpdateViewport(CentreLat, CentreLng, 7.5);
        await controller.PendingRefresh;

        Assert.Multiple(() =>
        {
            Assert.That(client.Calls, Has.Count.EqualTo(1));
            Assert.That(client.Calls[0].RadiusKm, Is.EqualTo(MapAmenitiesController.MaxRadiusKm));
        });
    }

    [Test]
    public async Task RapidViewportUpdates_DebounceIntoASingleRequestForTheLatestCentre()
    {
        var controller = CreateController(out var client, TimeSpan.FromMilliseconds(80));
        client.Result = Found(Group(AmenityCategory.Shopping, 1d, Item("Chợ", AmenityCategory.Shopping, 0.4)));

        var first = controller.RequestRefreshAsync(10.70, 106.70, 1d);
        var second = controller.RequestRefreshAsync(10.72, 106.72, 2d);
        await controller.PendingRefresh;
        await first;

        Assert.Multiple(() =>
        {
            Assert.That(client.Calls, Has.Count.EqualTo(1));
            Assert.That(client.Calls[0].Lat, Is.EqualTo(10.72));
            Assert.That(client.Calls[0].Lng, Is.EqualTo(106.72));
            Assert.That(client.Calls[0].RadiusKm, Is.EqualTo(2d));
        });
    }

    [Test]
    public async Task TogglingCategory_RefreshesWithTheRemainingCategories()
    {
        var controller = CreateController(out var client);
        client.Result = Found(Group(AmenityCategory.Shopping, 1d, Item("Chợ", AmenityCategory.Shopping, 0.4)));
        await controller.RequestRefreshAsync(CentreLat, CentreLng, ViewportRadiusKm);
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
        await controller.RequestRefreshAsync(CentreLat, CentreLng, ViewportRadiusKm);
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
        await controller.RequestRefreshAsync(CentreLat, CentreLng, ViewportRadiusKm);
        client.Exception = new HttpRequestException("offline");

        await controller.RequestRefreshAsync(10.75, 106.75, ViewportRadiusKm);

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
    public async Task HttpTimeout_WithoutCancellation_ReportsFailureAndKeepsMarkers()
    {
        var controller = CreateController(out var client);
        client.Result = Found(
            Group(AmenityCategory.Education, 3d,
                Item("Trường A", AmenityCategory.Education, 0.3)));
        await controller.RequestRefreshAsync(CentreLat, CentreLng, ViewportRadiusKm);
        client.Exception = new TaskCanceledException(
            "The request was canceled due to the configured HttpClient.Timeout elapsing.");

        await controller.RequestRefreshAsync(10.75, 106.75, ViewportRadiusKm);

        Assert.Multiple(() =>
        {
            Assert.That(controller.Markers, Has.Count.EqualTo(1));
            Assert.That(controller.HasMarkers, Is.True);
            Assert.That(controller.StatusMessage,
                Is.EqualTo("Không tải được tiện ích quanh khu vực này. Kiểm tra kết nối rồi thử lại."));
            Assert.That(controller.HasStatus, Is.True);
            Assert.That(controller.IsLoading, Is.False);
        });
    }

    [Test]
    public async Task UnavailableResponse_KeepsMarkersAndFlagsIncompleteData()
    {
        var controller = CreateController(out var client);
        client.Result = Found(
            Group(AmenityCategory.Transport, 1.5d, Item("Ga xe buýt", AmenityCategory.Transport, 0.9)));
        await controller.RequestRefreshAsync(CentreLat, CentreLng, ViewportRadiusKm);
        client.Result = new NearbyAmenitiesFetchResult(
            NearbyAmenitiesFetchOutcome.Found,
            new NearbyAmenitiesDto(
                new DateTime(2026, 11, 30, 8, 0, 0, DateTimeKind.Utc),
                Stale: true,
                Unavailable: true,
                "Powered by Google",
                []));

        await controller.RequestRefreshAsync(CentreLat, CentreLng, ViewportRadiusKm);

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
        client.Result = new NearbyAmenitiesFetchResult(
            NearbyAmenitiesFetchOutcome.RateLimited, null, TimeSpan.FromSeconds(45));

        await controller.RequestRefreshAsync(CentreLat, CentreLng, ViewportRadiusKm);

        Assert.Multiple(() =>
        {
            Assert.That(controller.Markers, Is.Empty);
            Assert.That(controller.StatusMessage, Is.EqualTo("Hệ thống đang nhận nhiều yêu cầu. Thử lại sau 45 giây."));
        });
    }

    [Test]
    public async Task MissingCoordinatesResponse_ExplainsTheLocationProblem()
    {
        var controller = CreateController(out var client);
        client.Result = new NearbyAmenitiesFetchResult(
            NearbyAmenitiesFetchOutcome.MissingCoordinates, null, null);

        await controller.RequestRefreshAsync(CentreLat, CentreLng, ViewportRadiusKm);

        Assert.Multiple(() =>
        {
            Assert.That(controller.Markers, Is.Empty);
            Assert.That(controller.StatusMessage,
                Is.EqualTo("Không xác định được vị trí trên bản đồ để tải tiện ích."));
        });
    }

    [Test]
    public async Task EmptyResult_ClearsMarkersAndShowsTheEmptyMessage()
    {
        var controller = CreateController(out var client);
        client.Result = Found(
            Group(AmenityCategory.Education, 3d),
            Group(AmenityCategory.Shopping, 1d));

        await controller.RequestRefreshAsync(CentreLat, CentreLng, ViewportRadiusKm);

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
        await controller.RequestRefreshAsync(CentreLat, CentreLng, ViewportRadiusKm);
        await controller.RequestRefreshAsync(CentreLat, CentreLng, ViewportRadiusKm);

        Assert.That(client.Calls, Has.Count.EqualTo(2));
    }

    [Test]
    public async Task Cancel_DuringDebounce_SkipsTheProviderCall()
    {
        var controller = CreateController(out var client, TimeSpan.FromMilliseconds(120));

        var pending = controller.RequestRefreshAsync(CentreLat, CentreLng, ViewportRadiusKm);
        controller.Cancel();
        await pending;

        Assert.That(client.Calls, Is.Empty);
    }

    [Test]
    public async Task Cancel_WhileLoading_DoesNotApplyTheLateResponse()
    {
        var controller = CreateController(out var client, TimeSpan.Zero);
        var gate = new TaskCompletionSource<NearbyAmenitiesFetchResult>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        client.ResultTask = gate.Task;

        var pending = controller.RequestRefreshAsync(CentreLat, CentreLng, ViewportRadiusKm);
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

        var pending = controller.RequestRefreshAsync(CentreLat, CentreLng, ViewportRadiusKm);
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
        controller.UpdateViewport(CentreLat, CentreLng, ViewportRadiusKm);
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

    private static NearbyAmenityItemDto Item(string name, AmenityCategory category, double distanceKm)
        => new(
            name,
            category,
            (int)Math.Round(distanceKm * 1000d, MidpointRounding.AwayFromZero),
            10.7 + distanceKm / 100,
            106.7 + distanceKm / 100,
            null,
            null);

    private static NearbyAmenityGroupDto Group(
        AmenityCategory category,
        double radiusKm,
        params NearbyAmenityItemDto[] items)
        => new(category, radiusKm, items);

    private static NearbyAmenitiesDto Response(params NearbyAmenityGroupDto[] groups)
        => new(new DateTime(2026, 11, 30, 8, 0, 0, DateTimeKind.Utc), false, false, "Powered by Google", groups);

    private static NearbyAmenitiesFetchResult Found(params NearbyAmenityGroupDto[] groups)
        => new(NearbyAmenitiesFetchOutcome.Found, Response(groups), null);

    private sealed class FakeAmenitiesClient : INearbyAmenitiesClient
    {
        public NearbyAmenitiesFetchResult Result { get; set; } = Found();

        public Exception? Exception { get; set; }

        public Task<NearbyAmenitiesFetchResult>? ResultTask { get; set; }

        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public List<AreaCall> Calls { get; } = [];

        public async Task<NearbyAmenitiesFetchResult> GetForAreaAsync(
            double latitude,
            double longitude,
            double radiusKm,
            IReadOnlyList<AmenityCategory>? categories = null,
            CancellationToken cancellationToken = default)
        {
            Calls.Add(new AreaCall(latitude, longitude, radiusKm, categories?.ToArray() ?? []));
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

        public Task<NearbyAmenitiesFetchResult> GetForListingAsync(
            Guid listingId,
            CancellationToken cancellationToken = default)
            => Task.FromResult(Result);
    }

    private sealed record AreaCall(
        double Lat,
        double Lng,
        double RadiusKm,
        IReadOnlyList<AmenityCategory> Categories);
}
