using RoomToRentRadar.Models;
using RoomToRentRadar.Services.Api;
using RoomToRentRadar.Shared.Nearby;
using RoomToRentRadar.ViewModels;

namespace RoomToRentRadarUnitTests;

public partial class MapSearchViewModelTests
{
    [Test]
    public void AmenityLayer_WithoutClient_StaysHiddenAndEmpty()
    {
        var model = CreateModel(out _, out _, out _);

        Assert.Multiple(() =>
        {
            Assert.That(model.Amenities, Is.Null);
            Assert.That(model.AmenityChips, Is.Empty);
            Assert.That(model.AmenityLayerEnabled, Is.False);
            Assert.That(model.ShowAmenityFilters, Is.False);
            Assert.That(model.SelectedAmenity, Is.Null);
            Assert.That(model.HasSelectedAmenity, Is.False);
            Assert.That(model.ShowAmenityPreview, Is.False);
            Assert.That(model.IsAmenityLoading, Is.False);
            Assert.That(model.HasAmenityStatus, Is.False);
            Assert.That(model.HasAmenityAttribution, Is.False);
            Assert.That(model.IsAmenityDataStale, Is.False);
        });
    }

    [Test]
    public void AmenityLayer_WithClient_ExposesSixChipsAndTheFilters()
    {
        var model = CreateModelWithAmenities(out _, out _);

        Assert.Multiple(() =>
        {
            Assert.That(model.Amenities, Is.Not.Null);
            Assert.That(model.AmenityChips, Has.Count.EqualTo(6));
            Assert.That(model.AmenityLayerEnabled, Is.True);
            Assert.That(model.ShowAmenityFilters, Is.True);
        });
    }

    [Test]
    public void SelectingAmenity_ClearsListingAndShowsPreviewOnlyWithoutOpenPanels()
    {
        var model = CreateModelWithAmenities(out _, out _);
        var listing = new MapListingItem(Listing("Phòng gần", 10.3, 106.6), 0.5);
        var marker = Marker("Trường ĐH", 0.3);
        model.Listings.Add(listing);

        model.SelectListing(listing);
        Assert.That(model.ShowPreviewCard, Is.True);

        model.SelectAmenity(marker);

        Assert.Multiple(() =>
        {
            Assert.That(model.SelectedListing, Is.Null);
            Assert.That(model.SelectedAmenity, Is.SameAs(marker));
            Assert.That(model.HasSelectedAmenity, Is.True);
            Assert.That(model.IsAmenitySelected(marker), Is.True);
            Assert.That(model.ShowAmenityPreview, Is.True);
            Assert.That(model.ShowPreviewCard, Is.False);
        });

        model.IsSavedPanelOpen = true;
        Assert.That(model.ShowAmenityPreview, Is.False);

        model.IsSavedPanelOpen = false;
        Assert.That(model.ShowAmenityPreview, Is.True);

        model.ClearAmenitySelectionCommand.Execute(null);

        Assert.Multiple(() =>
        {
            Assert.That(model.SelectedAmenity, Is.Null);
            Assert.That(model.HasSelectedAmenity, Is.False);
            Assert.That(model.ShowAmenityPreview, Is.False);
        });
    }

    [Test]
    public void SelectingListing_ClearsTheAmenitySelection()
    {
        var model = CreateModelWithAmenities(out _, out _);
        var listing = new MapListingItem(Listing("Phòng gần", 10.3, 106.6), 0.5);
        model.Listings.Add(listing);
        model.SelectAmenity(Marker("Trường ĐH", 0.3));

        model.SelectListing(listing);

        Assert.Multiple(() =>
        {
            Assert.That(model.SelectedAmenity, Is.Null);
            Assert.That(model.HasSelectedAmenity, Is.False);
            Assert.That(model.SelectedListing, Is.SameAs(listing));
            Assert.That(model.ShowPreviewCard, Is.True);
        });
    }

    [Test]
    public void SelectingAmenity_RaisesMapDataChanged()
    {
        var model = CreateModelWithAmenities(out _, out _);
        var redraws = 0;
        model.MapDataChanged += (_, _) => redraws++;
        var marker = Marker("Trường ĐH", 0.3);

        model.SelectAmenity(marker);
        model.ClearAmenitySelectionCommand.Execute(null);

        Assert.That(redraws, Is.EqualTo(2));
    }

    [Test]
    public void ToggleAmenityLayerCommand_DisablesTheLayerAndClearsSelection()
    {
        var model = CreateModelWithAmenities(out _, out _);
        model.SelectAmenity(Marker("Trường ĐH", 0.3));

        model.ToggleAmenityLayerCommand.Execute(null);

        Assert.Multiple(() =>
        {
            Assert.That(model.AmenityLayerEnabled, Is.False);
            Assert.That(model.ShowAmenityFilters, Is.False);
            Assert.That(model.SelectedAmenity, Is.Null);
            Assert.That(model.Amenities!.IsEnabled, Is.False);
        });

        model.ToggleAmenityLayerCommand.Execute(null);

        Assert.Multiple(() =>
        {
            Assert.That(model.AmenityLayerEnabled, Is.True);
            Assert.That(model.ShowAmenityFilters, Is.True);
        });
    }

    [Test]
    public void ToggleAmenityLayerCommand_WithoutClient_DoesNothing()
    {
        var model = CreateModel(out _, out _, out _);

        model.ToggleAmenityLayerCommand.Execute(null);

        Assert.That(model.AmenityLayerEnabled, Is.False);
    }

    [Test]
    public void ToggleAmenityCategoryCommand_TogglesTheChipAndIgnoresNull()
    {
        var model = CreateModelWithAmenities(out _, out _);
        var chip = model.AmenityChips[0];

        model.ToggleAmenityCategoryCommand.Execute(chip);
        model.ToggleAmenityCategoryCommand.Execute(null);

        Assert.That(chip.IsSelected, Is.False);
    }

    [Test]
    public void StartingToDraw_HidesTheAmenityFilters()
    {
        var model = CreateModelWithAmenities(out _, out _);

        model.StartDrawingCommand.Execute(null);

        Assert.That(model.ShowAmenityFilters, Is.False);

        model.CancelDrawingCommand.Execute(null);

        Assert.That(model.ShowAmenityFilters, Is.True);
    }

    [Test]
    public async Task ControllerResults_ForwardAttributionAndStaleFlag()
    {
        var model = CreateModelWithAmenities(out var client, out _);
        client.Result = new NearbyAmenitiesFetchResult(
            NearbyAmenitiesFetchOutcome.Found,
            new NearbyAmenitiesDto(
                new DateTime(2026, 11, 30, 8, 0, 0, DateTimeKind.Utc),
                Stale: true,
                Unavailable: false,
                "Powered by Google",
                [
                    new NearbyAmenityGroupDto(
                        AmenityCategory.Education,
                        3d,
                        [new NearbyAmenityItemDto("Trường A", AmenityCategory.Education, 400, 10.7, 106.7, null, null)])
                ]),
            null);

        model.RefreshAmenitiesForViewport(10.7, 106.7, 3d);
        await model.Amenities!.PendingRefresh;

        Assert.Multiple(() =>
        {
            Assert.That(model.Amenities.Markers, Has.Count.EqualTo(1));
            Assert.That(model.AmenityAttribution, Is.EqualTo("Powered by Google"));
            Assert.That(model.HasAmenityAttribution, Is.True);
            Assert.That(model.IsAmenityDataStale, Is.True);
            Assert.That(model.HasAmenityStatus, Is.False);
        });
    }

    [Test]
    public async Task RefreshingMarkersThatNoLongerContainTheSelectedAmenity_ClearsTheSelection()
    {
        var model = CreateModelWithAmenities(out var client, out _);
        client.Result = FoundResult(
            Group(
                AmenityCategory.Education,
                3d,
                new NearbyAmenityItemDto("Trường A", AmenityCategory.Education, 300, 10.7, 106.7, null, null)));
        model.RefreshAmenitiesForViewport(10.7, 106.7, 3d);
        await model.Amenities!.PendingRefresh;

        var marker = model.Amenities.Markers.Single();
        model.SelectAmenity(marker);
        Assert.That(model.HasSelectedAmenity, Is.True);

        client.Result = FoundResult();
        model.RefreshAmenitiesForViewport(10.7, 106.7, 3d);
        await model.Amenities.PendingRefresh;

        Assert.Multiple(() =>
        {
            Assert.That(model.SelectedAmenity, Is.Null);
            Assert.That(model.HasSelectedAmenity, Is.False);
            Assert.That(model.ShowAmenityPreview, Is.False);
        });
    }

    [Test]
    public void DeselectingTheSelectedAmenitysCategory_ClearsTheSelection()
    {
        var model = CreateModelWithAmenities(out _, out _);
        var marker = Marker("Trường ĐH", 0.3);
        model.SelectAmenity(marker);

        model.ToggleAmenityCategoryCommand.Execute(
            model.AmenityChips.First(chip => chip.Category == AmenityCategory.Education));

        Assert.Multiple(() =>
        {
            Assert.That(model.SelectedAmenity, Is.Null);
            Assert.That(model.HasSelectedAmenity, Is.False);
        });
    }

    [Test]
    public void DrawingHidesTheAmenityPreview()
    {
        var model = CreateModelWithAmenities(out _, out _);
        model.SelectAmenity(Marker("Trường ĐH", 0.3));
        Assert.That(model.ShowAmenityPreview, Is.True);

        model.IsDrawing = true;
        Assert.That(model.ShowAmenityPreview, Is.False);

        model.IsDrawing = false;
        Assert.That(model.ShowAmenityPreview, Is.True);
    }

    [Test]
    public void CancelAmenityRefresh_WithoutClient_IsSafe()
    {
        var model = CreateModel(out _, out _, out _);

        Assert.DoesNotThrow(() => model.CancelAmenityRefresh());
    }

    private static MapSearchViewModel CreateModelWithAmenities(
        out FakeAmenitiesApiClient amenitiesClient,
        out FakeErrorHandler errors)
    {
        var apiClient = new FakeApiClient { Result = Result([]) };
        var store = new FakeSavedAreaStore([]);
        amenitiesClient = new FakeAmenitiesApiClient();
        errors = new FakeErrorHandler();
        return new MapSearchViewModel(
            apiClient,
            apiClient,
            apiClient,
            store,
            errors,
            null,
            amenitiesClient);
    }

    private static MapAmenityMarkerItem Marker(string name, double distanceKm)
        => new(new NearbyAmenityItemDto(
            name,
            AmenityCategory.Education,
            (int)Math.Round(distanceKm * 1000d, MidpointRounding.AwayFromZero),
            10.7,
            106.7,
            null,
            null));

    private static NearbyAmenityGroupDto Group(
        AmenityCategory category,
        double radiusKm,
        params NearbyAmenityItemDto[] items)
        => new(category, radiusKm, items);

    private static NearbyAmenitiesFetchResult FoundResult(params NearbyAmenityGroupDto[] groups)
        => new(
            NearbyAmenitiesFetchOutcome.Found,
            new NearbyAmenitiesDto(
                new DateTime(2026, 11, 30, 8, 0, 0, DateTimeKind.Utc),
                false,
                false,
                "Powered by Google",
                groups),
            null);

    private sealed class FakeAmenitiesApiClient : INearbyAmenitiesClient
    {
        public NearbyAmenitiesFetchResult Result { get; set; } = FoundResult();

        public Task<NearbyAmenitiesFetchResult> GetForAreaAsync(
            double latitude,
            double longitude,
            double radiusKm,
            IReadOnlyList<AmenityCategory>? categories = null,
            CancellationToken cancellationToken = default)
            => Task.FromResult(Result);

        public Task<NearbyAmenitiesFetchResult> GetForListingAsync(
            Guid listingId,
            CancellationToken cancellationToken = default)
            => Task.FromResult(Result);
    }
}
