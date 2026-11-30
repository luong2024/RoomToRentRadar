using Moq;
using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Models.RoomGallery;
using RoomToRentRadar.Services.RoomGallery;
using RoomToRentRadar.ViewModels.RoomGallery;

namespace RoomToRentRadarUnitTests.RoomGallery;

[TestFixture]
public class RoomGalleryViewModelTests
{
    [Test]
    public async Task LoadAsync_AC1_SupportsAtLeast8PhotosAndSyncsSelectionAndCounter()
    {
        var photos = Enumerable.Range(0, 9).Select(i => new RoomPhotoModel
        {
            Id = $"photo-{i}",
            RoomId = "room-001",
            Url = $"https://cdn.test/photo-{i}.jpg",
            ThumbnailUrl = $"https://cdn.test/photo-{i}_thumb.jpg",
            Is360 = i == 8,
            IsCover = i == 0,
            DisplayOrder = i
        }).ToList();

        var serviceMock = new Mock<IRoomGalleryService>();
        serviceMock
            .Setup(s => s.GetGalleryAsync("room-001", false, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RoomGalleryModel
            {
                RoomId = "room-001",
                TotalCount = photos.Count,
                HasPhotos = true,
                Has360Photos = true,
                Photos = photos
            });

        var vm = new RoomGalleryViewModel(serviceMock.Object);
        await vm.LoadAsync("room-001", isRoomAvailable: true, roomTitle: "ICTU Studio");

        Assert.Multiple(() =>
        {
            Assert.That(vm.Photos, Has.Count.EqualTo(9));
            Assert.That(vm.HasPhotos, Is.True);
            Assert.That(vm.ShowPlaceholder, Is.False);
            Assert.That(vm.Has360Photos, Is.True);
            Assert.That(vm.PhotoCounterText, Is.EqualTo("1 / 9"));
            Assert.That(vm.Photos[0].IsSelected, Is.True);
        });

        vm.SelectPhoto(vm.Photos[8]);

        Assert.Multiple(() =>
        {
            Assert.That(vm.SelectedIndex, Is.EqualTo(8));
            Assert.That(vm.PhotoCounterText, Is.EqualTo("9 / 9"));
            Assert.That(vm.IsSelectedPhoto360, Is.True);
            Assert.That(vm.Photos[0].IsSelected, Is.False);
            Assert.That(vm.Photos[8].IsSelected, Is.True);
        });
    }

    [Test]
    public async Task Open360ViewerAsync_AC2_NavigatesToPanoramaViewerWith360Photos()
    {
        string? navigatedRoute = null;
        IDictionary<string, object>? navigatedParams = null;

        var serviceMock = new Mock<IRoomGalleryService>();
        serviceMock
            .Setup(s => s.GetGalleryAsync("room-001", false, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RoomGalleryModel
            {
                RoomId = "room-001",
                TotalCount = 2,
                HasPhotos = true,
                Has360Photos = true,
                Photos =
                [
                    new RoomPhotoModel { Id = "std", Url = "https://cdn.test/std.jpg", Is360 = false },
                    new RoomPhotoModel { Id = "pano", Url = "https://cdn.test/pano.jpg", Is360 = true }
                ]
            });

        var vm = new RoomGalleryViewModel(serviceMock.Object, (route, parameters) =>
        {
            navigatedRoute = route;
            navigatedParams = parameters;
            return Task.CompletedTask;
        });

        await vm.LoadAsync("room-001", isRoomAvailable: true, roomTitle: "Panorama Room");
        await vm.Open360ViewerCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(navigatedRoute, Is.EqualTo(AppRoutes.PanoramaViewer));
            Assert.That(navigatedParams, Is.Not.Null);
            var passedPanoramas = navigatedParams![RoomGalleryViewModel.PhotosQueryKey] as List<RoomPhotoModel>;
            Assert.That(passedPanoramas, Has.Count.EqualTo(1));
            Assert.That(passedPanoramas![0].Id, Is.EqualTo("pano"));
        });
    }

    [Test]
    public async Task LoadAsync_AC4_WhenRoomHasNoPhotos_ShowsPlaceholder()
    {
        var serviceMock = new Mock<IRoomGalleryService>();
        serviceMock
            .Setup(s => s.GetGalleryAsync("room-empty", false, It.IsAny<CancellationToken>()))
            .ReturnsAsync(RoomGalleryModel.Empty("room-empty"));

        var vm = new RoomGalleryViewModel(serviceMock.Object);
        await vm.LoadAsync("room-empty", isRoomAvailable: true);

        Assert.Multiple(() =>
        {
            Assert.That(vm.HasPhotos, Is.False);
            Assert.That(vm.ShowPlaceholder, Is.True);
            Assert.That(vm.Has360Photos, Is.False);
            Assert.That(vm.PhotoCounterText, Is.Empty);
        });
    }

    [Test]
    public async Task LoadAsync_WhenRoomIsUnavailable_HidesPhotosAndShowsUnavailableMessage()
    {
        var serviceMock = new Mock<IRoomGalleryService>();
        var vm = new RoomGalleryViewModel(serviceMock.Object);

        await vm.LoadAsync("room-rented", isRoomAvailable: false, fallbackImageUrls: ["https://cdn.test/old.jpg"]);

        Assert.Multiple(() =>
        {
            Assert.That(vm.HasPhotos, Is.False);
            Assert.That(vm.ShowPlaceholder, Is.True);
            Assert.That(vm.EmptyMessage, Does.Contain("unavailable"));
        });
        serviceMock.Verify(s => s.GetGalleryAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task LoadAsync_WhenGalleryEndpointThrows_FallsBackToRoomDetailImageUrls()
    {
        var serviceMock = new Mock<IRoomGalleryService>();
        serviceMock
            .Setup(s => s.GetGalleryAsync("room-001", false, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("Offline"));

        var vm = new RoomGalleryViewModel(serviceMock.Object);
        await vm.LoadAsync("room-001", isRoomAvailable: true, fallbackImageUrls: ["https://cdn.test/fallback1.jpg", "https://cdn.test/fallback2.jpg"]);

        Assert.Multiple(() =>
        {
            Assert.That(vm.Photos, Has.Count.EqualTo(2));
            Assert.That(vm.HasPhotos, Is.True);
            Assert.That(vm.PhotoCounterText, Is.EqualTo("1 / 2"));
        });
    }
}
