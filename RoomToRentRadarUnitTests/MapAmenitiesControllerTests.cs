using RoomToRentRadar.Models;
using RoomToRentRadar.Services.Api;
using RoomToRentRadar.Shared.Nearby;
using RoomToRentRadar.ViewModels;

namespace RoomToRentRadarUnitTests;

[TestFixture]
public class MapAmenitiesControllerTests
{
    private const double AnchorLat = 10.703;
    private const double AnchorLng = 106.703;

    [Test]
    public async Task Refresh_LoadsGroupsIntoMarkers()
    {
        var client = new FakeNearbyAmenitiesClient
        {
            Result = FoundResult(
                new NearbyAmenityGroupDto(AmenityCategory.Education, 3,
                    [Item("ĐH Bách Khoa", AmenityCategory.Education, 400, 10.704, 106.704)]),
                new NearbyAmenityGroupDto(AmenityCategory.Shopping, 2,
                    [Item("Co.opmart", AmenityCategory.Shopping, 900, 10.702, 106.702, "123 Nguyễn Trãi")]))
        };
        var controller = new MapAmenitiesController(client);

        controller.UpdateView(AnchorLat, AnchorLng, radiusKm: 2, clusterPrecision: 7);
        await controller.RefreshAsync();

        Assert.Multiple(() =>
        {
            Assert.That(controller.HasLoadedItems, Is.True);
            Assert.That(controller.HasMarkers, Is.True);
            Assert.That(controller.Markers, Has.Count.EqualTo(2));
            Assert.That(controller.Markers[0].Title, Is.EqualTo("ĐH Bách Khoa"));
            Assert.That(controller.Markers[0].Detail, Is.EqualTo("Giáo dục"));
            Assert.That(controller.Markers[0].Category, Is.EqualTo(AmenityCategory.Education));
            Assert.That(controller.Markers[0].Count, Is.EqualTo(1));
            Assert.That(controller.Markers[1].Detail, Is.EqualTo("123 Nguyễn Trãi"));
        });
    }

    [Test]
    public async Task Refresh_SameViewport_RequestsOnce()
    {
        var client = new FakeNearbyAmenitiesClient { Result = FoundResult(SchoolGroup()) };
        var controller = new MapAmenitiesController(client);

        controller.UpdateView(AnchorLat, AnchorLng, radiusKm: 2, clusterPrecision: 7);
        await controller.RefreshAsync();
        await controller.RefreshAsync();

        Assert.That(client.Calls, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task Refresh_NewViewport_ReplacesMarkers()
    {
        var client = new FakeNearbyAmenitiesClient { Result = FoundResult(SchoolGroup()) };
        var controller = new MapAmenitiesController(client);
        controller.UpdateView(AnchorLat, AnchorLng, radiusKm: 2, clusterPrecision: 7);
        await controller.RefreshAsync();

        client.Result = FoundResult(
            new NearbyAmenityGroupDto(AmenityCategory.Health, 3,
                [Item("Bệnh viện Đại học Y", AmenityCategory.Health, 1200, 10.71, 106.71)]));
        controller.UpdateView(10.79, 106.70, radiusKm: 2, clusterPrecision: 7);
        await controller.RefreshAsync();

        Assert.Multiple(() =>
        {
            Assert.That(client.Calls, Has.Count.EqualTo(2));
            Assert.That(controller.Markers, Has.Count.EqualTo(1));
            Assert.That(controller.Markers[0].Title, Is.EqualTo("Bệnh viện Đại học Y"));
        });
    }

    [Test]
    public async Task Refresh_WhenRateLimited_KeepsPreviousMarkers()
    {
        var client = new FakeNearbyAmenitiesClient { Result = FoundResult(SchoolGroup()) };
        var controller = new MapAmenitiesController(client);
        controller.UpdateView(AnchorLat, AnchorLng, radiusKm: 2, clusterPrecision: 7);
        await controller.RefreshAsync();

        client.Result = new NearbyAmenitiesFetchResult(
            NearbyAmenitiesFetchOutcome.RateLimited,
            null,
            TimeSpan.FromSeconds(30));
        controller.UpdateView(10.79, 106.70, radiusKm: 2, clusterPrecision: 7);
        await controller.RefreshAsync();

        Assert.Multiple(() =>
        {
            Assert.That(client.Calls, Has.Count.EqualTo(2));
            Assert.That(controller.Markers, Has.Count.EqualTo(1));
            Assert.That(controller.Markers[0].Title, Is.EqualTo("ĐH Bách Khoa"));
        });
    }

    [Test]
    public async Task Refresh_WhenClientFails_KeepsMarkersAndRetriesNextTime()
    {
        var client = new FakeNearbyAmenitiesClient { Exception = new HttpRequestException("network down") };
        var controller = new MapAmenitiesController(client);
        controller.UpdateView(AnchorLat, AnchorLng, radiusKm: 2, clusterPrecision: 7);

        await controller.RefreshAsync();

        client.Exception = null;
        client.Result = FoundResult(SchoolGroup());
        await controller.RefreshAsync();

        Assert.Multiple(() =>
        {
            Assert.That(client.Calls, Has.Count.EqualTo(2));
            Assert.That(controller.Markers, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task ToggleFilter_HidesAndRestoresCategory()
    {
        var client = new FakeNearbyAmenitiesClient
        {
            Result = FoundResult(
                SchoolGroup(),
                new NearbyAmenityGroupDto(AmenityCategory.Transport, 1.5,
                    [Item("Bến xe Chợ Lớn", AmenityCategory.Transport, 900, 10.702, 106.702)]))
        };
        var controller = new MapAmenitiesController(client);
        controller.UpdateView(AnchorLat, AnchorLng, radiusKm: 2, clusterPrecision: 7);
        await controller.RefreshAsync();

        var schoolFilter = controller.Filters.Single(filter => filter.Category == AmenityCategory.Education);
        schoolFilter.ToggleCommand.Execute(null);

        Assert.Multiple(() =>
        {
            Assert.That(schoolFilter.IsEnabled, Is.False);
            Assert.That(controller.Markers, Has.Count.EqualTo(1));
            Assert.That(controller.Markers[0].Category, Is.EqualTo(AmenityCategory.Transport));
            Assert.That(client.Calls, Has.Count.EqualTo(1));
        });

        schoolFilter.ToggleCommand.Execute(null);
        Assert.That(controller.Markers, Has.Count.EqualTo(2));
    }

    [Test]
    public async Task LowPrecision_ClustersItemsInOneCell()
    {
        var first = Item("Trường A", AmenityCategory.Education, 100, 10.70310, 106.70310);
        var second = Item("Trường B", AmenityCategory.Education, 160, 10.70320, 106.70320);
        var client = new FakeNearbyAmenitiesClient
        {
            Result = FoundResult(new NearbyAmenityGroupDto(AmenityCategory.Education, 3, [first, second]))
        };
        var controller = new MapAmenitiesController(client);

        controller.UpdateView(AnchorLat, AnchorLng, radiusKm: 2, clusterPrecision: 6);
        await controller.RefreshAsync();

        Assert.Multiple(() =>
        {
            Assert.That(GeohashCell.Encode(first.Latitude, first.Longitude, 6),
                Is.EqualTo(GeohashCell.Encode(second.Latitude, second.Longitude, 6)));
            Assert.That(controller.Markers, Has.Count.EqualTo(1));
            Assert.That(controller.Markers[0].Count, Is.EqualTo(2));
            Assert.That(controller.Markers[0].Title, Is.EqualTo("2 địa điểm"));
            Assert.That(controller.Markers[0].Detail, Is.EqualTo("Trường A, Trường B"));
            Assert.That(controller.Markers[0].Category, Is.Null);
            Assert.That(controller.Markers[0].Latitude,
                Is.EqualTo((first.Latitude + second.Latitude) / 2).Within(1e-9));
        });

        controller.UpdateView(AnchorLat, AnchorLng, radiusKm: 2, clusterPrecision: 7);

        Assert.Multiple(() =>
        {
            Assert.That(client.Calls, Has.Count.EqualTo(1));
            Assert.That(controller.Markers, Has.Count.EqualTo(2));
            Assert.That(controller.Markers.Select(marker => marker.Title),
                Is.EqualTo(new[] { "Trường A", "Trường B" }));
        });
    }

    [Test]
    public async Task Refresh_CapsMarkersAtLimit()
    {
        var items = Enumerable.Range(0, MapAmenitiesController.MarkerLimit + 50)
            .Select(index => Item($"Trường {index}", AmenityCategory.Education, 100 + index, 10.703, 106.703))
            .ToList();
        var client = new FakeNearbyAmenitiesClient
        {
            Result = FoundResult(new NearbyAmenityGroupDto(AmenityCategory.Education, 3, items))
        };
        var controller = new MapAmenitiesController(client);

        controller.UpdateView(AnchorLat, AnchorLng, radiusKm: 2, clusterPrecision: 7);
        await controller.RefreshAsync();

        Assert.That(controller.Markers, Has.Count.EqualTo(MapAmenitiesController.MarkerLimit));
    }

    [Test]
    public async Task SelectingAMarker_ThenItsFilterOff_ClearsTheSelection()
    {
        var client = new FakeNearbyAmenitiesClient { Result = FoundResult(SchoolGroup()) };
        var controller = new MapAmenitiesController(client);
        controller.UpdateView(AnchorLat, AnchorLng, radiusKm: 2, clusterPrecision: 7);
        await controller.RefreshAsync();

        controller.Select(controller.Markers[0]);

        Assert.That(controller.HasSelectedAmenity, Is.True);

        var schoolFilter = controller.Filters.Single(filter => filter.Category == AmenityCategory.Education);
        schoolFilter.ToggleCommand.Execute(null);

        Assert.That(controller.HasSelectedAmenity, Is.False);
    }

    [Test]
    public async Task CloseCommand_ClearsTheSelection()
    {
        var client = new FakeNearbyAmenitiesClient { Result = FoundResult(SchoolGroup()) };
        var controller = new MapAmenitiesController(client);
        controller.UpdateView(AnchorLat, AnchorLng, radiusKm: 2, clusterPrecision: 7);
        await controller.RefreshAsync();
        controller.Select(controller.Markers[0]);

        controller.CloseCommand.Execute(null);

        Assert.That(controller.HasSelectedAmenity, Is.False);
    }

    [Test]
    public void Refresh_WhenCancelled_EndsQuietly()
    {
        var requestStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var client = new FakeNearbyAmenitiesClient
        {
            Handler = async (_, _, _, cancellationToken) =>
            {
                requestStarted.TrySetResult();
                await Task.Delay(Timeout.Infinite, cancellationToken);
                return FoundResult(SchoolGroup());
            }
        };
        var controller = new MapAmenitiesController(client);
        controller.UpdateView(AnchorLat, AnchorLng, radiusKm: 2, clusterPrecision: 7);
        using var cts = new CancellationTokenSource();

        var refresh = controller.RefreshAsync(cts.Token);
        requestStarted.Task.GetAwaiter().GetResult();
        cts.Cancel();

        Assert.DoesNotThrowAsync(async () => await refresh);
        Assert.That(client.Calls[0].CancellationToken.IsCancellationRequested, Is.True);
    }

    [Test]
    public void Refresh_WithoutClient_IsNoOp()
    {
        var controller = new MapAmenitiesController(client: null);
        controller.UpdateView(AnchorLat, AnchorLng, radiusKm: 2, clusterPrecision: 7);

        Assert.DoesNotThrowAsync(async () => await controller.RefreshAsync());
        Assert.That(controller.HasMarkers, Is.False);
    }

    [TestCase(0.1, 0.5)]
    [TestCase(9, 5)]
    public void UpdateView_ClampsTheRadiusToTheApiRange(double requested, double expected)
    {
        var controller = new MapAmenitiesController(client: null);

        controller.UpdateView(AnchorLat, AnchorLng, requested, clusterPrecision: 7);

        Assert.That(controller.RadiusKm, Is.EqualTo(expected));
    }

    private static NearbyAmenityGroupDto SchoolGroup()
        => new(AmenityCategory.Education, 3,
            [Item("ĐH Bách Khoa", AmenityCategory.Education, 400, 10.704, 106.704)]);

    private static NearbyAmenityItemDto Item(
        string name,
        AmenityCategory category,
        int distanceM,
        double latitude,
        double longitude,
        string? address = null)
        => new(name, category, distanceM, latitude, longitude, address, Rating: null);

    private static NearbyAmenitiesFetchResult FoundResult(params NearbyAmenityGroupDto[] groups)
        => new(
            NearbyAmenitiesFetchOutcome.Found,
            new NearbyAmenitiesDto(DateTime.UtcNow, Stale: false, Unavailable: false, "Powered by Google", groups));

    private sealed class FakeNearbyAmenitiesClient : INearbyAmenitiesClient
    {
        public Func<double, double, double, CancellationToken, Task<NearbyAmenitiesFetchResult>>? Handler { get; set; }

        public NearbyAmenitiesFetchResult? Result { get; set; }

        public Exception? Exception { get; set; }

        public List<Call> Calls { get; } = [];

        public Task<NearbyAmenitiesFetchResult> GetForAreaAsync(
            double latitude,
            double longitude,
            double radiusKm,
            IReadOnlyList<AmenityCategory>? categories = null,
            CancellationToken cancellationToken = default)
        {
            Calls.Add(new Call(latitude, longitude, radiusKm, categories, cancellationToken));

            if (Handler is { } handler)
            {
                return handler(latitude, longitude, radiusKm, cancellationToken);
            }

            return Exception is { } exception
                ? Task.FromException<NearbyAmenitiesFetchResult>(exception)
                : Task.FromResult(Result!);
        }

        public Task<NearbyAmenitiesFetchResult> GetForListingAsync(
            Guid listingId,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException("The map never queries the listing endpoint.");

        public sealed record Call(
            double Latitude,
            double Longitude,
            double RadiusKm,
            IReadOnlyList<AmenityCategory>? Categories,
            CancellationToken CancellationToken);
    }
}
