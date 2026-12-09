using Moq;
using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Models.RoomGallery;
using RoomToRentRadar.Services.RoomGallery;
using RoomToRentRadar.ViewModels.RoomGallery;

namespace RoomToRentRadarUnitTests.RoomGallery;

[TestFixture]
public sealed class ManageRoomMediaViewModelTests
{
    [Test]
    public async Task LoadAsync_FiltersOnly360Photos()
    {
        var mediaService = new Mock<IRoomMediaManagementService>();
        mediaService.Setup(s => s.GetManagedGalleryAsync("room-1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(RoomMediaOperationResult<RoomGalleryModel>.Success(new RoomGalleryModel
            {
                RoomId = "room-1",
                HasPhotos = true,
                Has360Photos = true,
                Photos =
                [
                    new RoomPhotoModel { Id = "p-std", Url = "http://localhost/std.jpg", Is360 = false },
                    new RoomPhotoModel { Id = "p-360", Url = "http://localhost/pano.jpg", Is360 = true, Caption = "Main 360" }
                ]
            }));

        var vm = new ManageRoomMediaViewModel(mediaService.Object, Mock.Of<IRoomMediaFilePicker>())
        {
            RoomId = "room-1",
            RoomTitle = "Demo Room"
        };

        await vm.LoadAsync();

        Assert.Multiple(() =>
        {
            Assert.That(vm.HasError, Is.False);
            Assert.That(vm.PanoramaPhotos, Has.Count.EqualTo(1));
            Assert.That(vm.PanoramaPhotos[0].Id, Is.EqualTo("p-360"));
            Assert.That(vm.HasPanoramaPhotos, Is.True);
        });
    }

    [Test]
    public async Task Upload360PhotoAsync_ValidImage_UploadsAndAppendsToList()
    {
        var picked = new PickedRoomMediaFile(
            "pano.jpg",
            "image/jpeg",
            1024,
            () => Task.FromResult<Stream>(new MemoryStream([1, 2, 3, 4])));

        var picker = new Mock<IRoomMediaFilePicker>();
        picker.Setup(p => p.PickPanoramaImageAsync(It.IsAny<CancellationToken>())).ReturnsAsync(picked);

        var mediaService = new Mock<IRoomMediaManagementService>();
        mediaService.Setup(s => s.UploadPhotoAsync("room-1", It.IsAny<Stream>(), "pano.jpg", "image/jpeg", true, "Bedroom 360", It.IsAny<CancellationToken>(), It.IsAny<string?>()))
            .ReturnsAsync(RoomMediaOperationResult<RoomPhotoModel>.Success(new RoomPhotoModel
            {
                Id = "p-new",
                Url = "http://localhost:49966/uploads/room-media/rooms/room-1/p-new.jpg",
                ThumbnailUrl = "http://localhost:49966/uploads/room-media/rooms/room-1/p-new_thumb.jpg",
                Is360 = true,
                Caption = "Bedroom 360"
            }));

        var vm = new ManageRoomMediaViewModel(mediaService.Object, picker.Object)
        {
            RoomId = "room-1",
            PanoramaCaption = "Bedroom 360"
        };

        await vm.Upload360PhotoAsync();

        Assert.Multiple(() =>
        {
            Assert.That(vm.HasError, Is.False);
            Assert.That(vm.HasStatus, Is.True);
            Assert.That(vm.PanoramaPhotos, Has.Count.EqualTo(1));
            Assert.That(vm.PanoramaCaption, Is.Empty);
        });
    }

    [Test]
    public async Task PreviewPanoramaAsync_NavigatesToPanorama360ViewerWithQueryKeys()
    {
        string? navigatedRoute = null;
        IDictionary<string, object>? navigatedParams = null;

        var vm = new ManageRoomMediaViewModel(
            Mock.Of<IRoomMediaManagementService>(),
            Mock.Of<IRoomMediaFilePicker>(),
            navigateAsync: (route, parameters) =>
            {
                navigatedRoute = route;
                navigatedParams = parameters;
                return Task.CompletedTask;
            })
        {
            RoomId = "room-1",
            RoomTitle = "Room 101"
        };

        var pano = new RoomPhotoModel
        {
            Id = "p-360",
            Url = "http://localhost:49966/uploads/room-media/rooms/room-1/p-360.jpg",
            Is360 = true
        };
        vm.PanoramaPhotos.Add(pano);

        await vm.PreviewPanoramaCommand.ExecuteAsync(pano);

        Assert.Multiple(() =>
        {
            Assert.That(navigatedRoute, Is.EqualTo(AppRoutes.PanoramaViewer));
            Assert.That(navigatedParams?[RoomGalleryViewModel.RoomTitleQueryKey], Is.EqualTo("Room 101"));
            Assert.That(navigatedParams?[RoomGalleryViewModel.StartIndexQueryKey], Is.EqualTo(0));
        });
    }

    [Test]
    public async Task Upload360PhotoAsync_RejectsWebpExtensionBeforeCallingApi()
    {
        var mediaService = new Mock<IRoomMediaManagementService>(MockBehavior.Strict);
        var picker = new Mock<IRoomMediaFilePicker>();
        picker
            .Setup(p => p.PickPanoramaImageAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PickedRoomMediaFile(
                FileName: "pano.webp",
                ContentType: "image/webp",
                SizeBytes: 2048,
                OpenReadStreamAsync: () => Task.FromResult<Stream>(new MemoryStream([0x52, 0x49, 0x46, 0x46]))));

        var vm = new ManageRoomMediaViewModel(mediaService.Object, picker.Object)
        {
            RoomId = "room-1"
        };

        await vm.Upload360PhotoAsync();

        Assert.Multiple(() =>
        {
            Assert.That(vm.HasError, Is.True);
            Assert.That(vm.ErrorMessage, Does.Contain("JPG or PNG"));
        });
    }

    [Test]
    public async Task Upload360PhotoAsync_WhenOpenReadStreamThrows_SetsErrorAndResetsBusy()
    {
        var mediaService = new Mock<IRoomMediaManagementService>(MockBehavior.Strict);
        var picker = new Mock<IRoomMediaFilePicker>();
        picker
            .Setup(p => p.PickPanoramaImageAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PickedRoomMediaFile(
                FileName: "pano.jpg",
                ContentType: "image/jpeg",
                SizeBytes: 2048,
                OpenReadStreamAsync: () => Task.FromException<Stream>(new FileNotFoundException("Cached file was removed."))));

        var vm = new ManageRoomMediaViewModel(mediaService.Object, picker.Object)
        {
            RoomId = "room-1"
        };

        await vm.Upload360PhotoAsync();

        Assert.Multiple(() =>
        {
            Assert.That(vm.IsBusy, Is.False);
            Assert.That(vm.HasError, Is.True);
            Assert.That(vm.ErrorMessage, Does.Contain("Cached file was removed."));
        });
    }
}
