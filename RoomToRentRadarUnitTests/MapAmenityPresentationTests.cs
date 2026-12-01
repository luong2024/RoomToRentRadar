using RoomToRentRadar.Models;
using RoomToRentRadar.Services.Api;
using RoomToRentRadar.Shared.Amenities;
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
        client.Result = new AmenitiesFetchResult(
            AmenitiesFetchOutcome.Found,
            new NearbyAmenitiesResponse(
                new DateTime(2026, 11, 30, 8, 0, 0, DateTimeKind.Utc),
                Stale: true,
                Unavailable: false,
                "Powered by Google",
                [
                    new AmenityGroupDto(
                        AmenityCategory.Education,
                        3d,
                        [new NearbyAmenityDto("p1", "Trường A", AmenityCategory.Education, 10.7, 106.7, 0.4, null, null)])
                ]),
            null);

        model.RefreshAmenitiesForViewport(10.7, 106.7);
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
        => new(new NearbyAmenityDto(
            $"place-{name}",
            name,
            AmenityCategory.Education,
            10.7,
            106.7,
            distanceKm,
            null,
            null));

    private sealed class FakeAmenitiesApiClient : IAmenitiesApiClient
    {
        public AmenitiesFetchResult Result { get; set; } = new(
            AmenitiesFetchOutcome.Found,
            new NearbyAmenitiesResponse(
                new DateTime(2026, 11, 30, 8, 0, 0, DateTimeKind.Utc),
                false,
                false,
                "Powered by Google",
                []),
            null);

        public Task<AmenitiesFetchResult> GetForListingAsync(
            Guid listingId,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<AmenitiesFetchResult> GetForAreaAsync(
            double lat,
            double lng,
            IReadOnlyList<AmenityCategory>? categories = null,
            CancellationToken cancellationToken = default)
            => Task.FromResult(Result);
    }
}
