using Moq;
using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Models.RoomDetails;
using RoomToRentRadar.Models.RoomGallery;
using RoomToRentRadar.Services.RoomDetails;
using RoomToRentRadar.Services.RoomGallery;
using RoomToRentRadar.Services.RoomListings;
using RoomToRentRadar.ViewModels.RoomDetails;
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

        var vm = new RoomGalleryViewModel(new FakeNavigationService(), serviceMock.Object);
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
    public async Task OpenFullScreenAsync_WhenOpenedAtSpecificPhoto_PassesExactStartIndex()
    {
        var navigation = new FakeNavigationService();
        var serviceMock = new Mock<IRoomGalleryService>();
        serviceMock
            .Setup(s => s.GetGalleryAsync("room-001", false, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RoomGalleryModel
            {
                RoomId = "room-001",
                TotalCount = 3,
                HasPhotos = true,
                Has360Photos = false,
                Photos =
                [
                    new RoomPhotoModel { Id = "p0", Url = "https://cdn.test/p0.jpg" },
                    new RoomPhotoModel { Id = "p1", Url = "https://cdn.test/p1.jpg" },
                    new RoomPhotoModel { Id = "p2", Url = "https://cdn.test/p2.jpg" }
                ]
            });

        var vm = new RoomGalleryViewModel(navigation, serviceMock.Object);
        await vm.LoadAsync("room-001", isRoomAvailable: true, roomTitle: "ICTU Room");

        await vm.OpenFullScreenCommand.ExecuteAsync(vm.Photos[2]);

        Assert.Multiple(() =>
        {
            Assert.That(navigation.LastRoute, Is.EqualTo(AppRoutes.PhotoViewer));
            Assert.That(navigation.LastParameters, Is.Not.Null);
            Assert.That(navigation.LastParameters![RoomGalleryViewModel.StartIndexQueryKey], Is.EqualTo(2));
            Assert.That(navigation.LastParameters![RoomGalleryViewModel.RoomTitleQueryKey], Is.EqualTo("ICTU Room"));
        });
    }

    [Test]
    public async Task Open360ViewerAsync_AC2_NavigatesToPanoramaViewerWith360Photos()
    {
        var navigation = new FakeNavigationService();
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

        var vm = new RoomGalleryViewModel(navigation, serviceMock.Object);

        await vm.LoadAsync("room-001", isRoomAvailable: true, roomTitle: "Panorama Room");
        await vm.Open360ViewerCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(navigation.LastRoute, Is.EqualTo(AppRoutes.PanoramaViewer));
            Assert.That(navigation.LastParameters, Is.Not.Null);
            var passedPanoramas = navigation.LastParameters![RoomGalleryViewModel.PhotosQueryKey] as List<RoomPhotoModel>;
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

        var vm = new RoomGalleryViewModel(new FakeNavigationService(), serviceMock.Object);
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
    public async Task LoadAsync_WhenGalleryApiReturnsValidEmptyList_DoesNotFallbackToStaleRoomDetailImageUrls()
    {
        var serviceMock = new Mock<IRoomGalleryService>();
        serviceMock
            .Setup(s => s.GetGalleryAsync("room-empty", false, It.IsAny<CancellationToken>()))
            .ReturnsAsync(RoomGalleryModel.Empty("room-empty"));

        var vm = new RoomGalleryViewModel(new FakeNavigationService(), serviceMock.Object);
        await vm.LoadAsync(
            "room-empty",
            isRoomAvailable: true,
            fallbackImageUrls: ["https://cdn.test/deleted-or-hidden.jpg"]);

        Assert.Multiple(() =>
        {
            Assert.That(vm.Photos, Is.Empty);
            Assert.That(vm.HasPhotos, Is.False);
            Assert.That(vm.ShowPlaceholder, Is.True);
        });
    }

    [Test]
    public async Task LoadAsync_WhenRoomIsUnavailable_HidesPhotosAndShowsUnavailableMessage()
    {
        var serviceMock = new Mock<IRoomGalleryService>();
        var vm = new RoomGalleryViewModel(new FakeNavigationService(), serviceMock.Object);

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

        var vm = new RoomGalleryViewModel(new FakeNavigationService(), serviceMock.Object);
        await vm.LoadAsync("room-001", isRoomAvailable: true, fallbackImageUrls: ["https://cdn.test/fallback1.jpg", "https://cdn.test/fallback2.jpg"]);

        Assert.Multiple(() =>
        {
            Assert.That(vm.Photos, Has.Count.EqualTo(2));
            Assert.That(vm.HasPhotos, Is.True);
            Assert.That(vm.PhotoCounterText, Is.EqualTo("1 / 2"));
        });
    }

    [Test]
    public async Task LoadRoomDetailsAsync_WhenGalleryTimesOutWithTaskCanceledException_PreservesRoomDetailAndFallsBack()
    {
        var detailServiceMock = new Mock<IRoomDetailService>();
        detailServiceMock
            .Setup(s => s.GetRoomDetailAsync("room-001", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RoomDetailModel
            {
                Id = "room-001",
                Title = "Phòng gần ICTU",
                Status = ListingStatus.Available,
                ImageUrls = ["https://cdn.test/detail-fallback.jpg"]
            });

        var galleryServiceMock = new Mock<IRoomGalleryService>();
        galleryServiceMock
            .Setup(s => s.GetGalleryAsync("room-001", false, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TaskCanceledException("HttpClient timeout"));

        var sessionMock = new Mock<IAuthenticationSessionService>();
        sessionMock.SetupGet(s => s.IsAuthenticated).Returns(false);

        var errorHandlerMock = new Mock<IErrorHandler>();
        var galleryVm = new RoomGalleryViewModel(new FakeNavigationService(), galleryServiceMock.Object);
        var detailVm = new RoomDetailViewModel(
            detailServiceMock.Object,
            errorHandlerMock.Object,
            sessionMock.Object,
            Mock.Of<IFavouritesCoordinator>(),
            Mock.Of<IFavouriteIdsReader>(),
            galleryViewModel: galleryVm)
        {
            RoomId = "room-001"
        };

        await detailVm.LoadRoomDetailsAsync();

        Assert.Multiple(() =>
        {
            Assert.That(detailVm.Room, Is.Not.Null);
            Assert.That(detailVm.HasLoadError, Is.False);
            Assert.That(detailVm.Gallery.Photos, Has.Count.EqualTo(1));
            Assert.That(detailVm.Gallery.Photos[0].Url, Is.EqualTo("https://cdn.test/detail-fallback.jpg"));
        });
    }

    [Test]
    public async Task LoadAsync_WhenSupersededByNewerRequest_KeepsIsLoadingTrueUntilNewerRequestCompletes()
    {
        var firstTcs = new TaskCompletionSource<RoomGalleryModel>(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondTcs = new TaskCompletionSource<RoomGalleryModel>(TaskCreationOptions.RunContinuationsAsynchronously);

        var serviceMock = new Mock<IRoomGalleryService>();
        serviceMock
            .Setup(s => s.GetGalleryAsync("room-old", false, It.IsAny<CancellationToken>()))
            .Returns(firstTcs.Task);
        serviceMock
            .Setup(s => s.GetGalleryAsync("room-new", false, It.IsAny<CancellationToken>()))
            .Returns(secondTcs.Task);

        var vm = new RoomGalleryViewModel(new FakeNavigationService(), serviceMock.Object);

        var firstLoad = vm.LoadAsync("room-old", isRoomAvailable: true);
        var secondLoad = vm.LoadAsync("room-new", isRoomAvailable: true);

        firstTcs.SetResult(new RoomGalleryModel
        {
            RoomId = "room-old",
            TotalCount = 1,
            HasPhotos = true,
            Photos = [new RoomPhotoModel { Id = "old-photo", Url = "https://cdn.test/old.jpg" }]
        });
        await firstLoad;

        Assert.Multiple(() =>
        {
            Assert.That(vm.IsLoading, Is.True);
            Assert.That(vm.ShowPlaceholder, Is.False);
            Assert.That(vm.Photos, Is.Empty);
        });

        secondTcs.SetResult(new RoomGalleryModel
        {
            RoomId = "room-new",
            TotalCount = 1,
            HasPhotos = true,
            Photos = [new RoomPhotoModel { Id = "new-photo", Url = "https://cdn.test/new.jpg" }]
        });
        await secondLoad;

        Assert.Multiple(() =>
        {
            Assert.That(vm.IsLoading, Is.False);
            Assert.That(vm.Photos, Has.Count.EqualTo(1));
            Assert.That(vm.Photos[0].Id, Is.EqualTo("new-photo"));
        });
    }

    private sealed class FakeNavigationService : INavigationService
    {
        public string? LastRoute { get; private set; }

        public IDictionary<string, object>? LastParameters { get; private set; }

        public Task GoToAsync(string route)
        {
            LastRoute = route;
            LastParameters = null;
            return Task.CompletedTask;
        }

        public Task GoToAsync(string route, IDictionary<string, object> parameters)
        {
            LastRoute = route;
            LastParameters = parameters;
            return Task.CompletedTask;
        }

        public void OpenFlyout()
        {
        }
    }
}
