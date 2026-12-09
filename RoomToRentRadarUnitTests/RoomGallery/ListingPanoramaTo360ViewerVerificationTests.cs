using Moq;
using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Infrastructure.Api;
using RoomToRentRadar.Models.RoomGallery;
using RoomToRentRadar.Models.RoomListings;
using RoomToRentRadar.Services.RoomGallery;
using RoomToRentRadar.Services.RoomListings;
using RoomToRentRadar.ViewModels.RoomGallery;
using RoomToRentRadar.ViewModels.RoomListings;

namespace RoomToRentRadarUnitTests.RoomGallery;

/// <summary>
/// End-to-end client verification tests ensuring that 360° panoramas uploaded from
/// Create Listing and Edit Listing are sent as "panoramaPhotos", invalidate gallery caches,
/// and open cleanly in the interactive 360° WebGL viewer.
/// </summary>
[TestFixture]
public sealed class ListingPanoramaTo360ViewerVerificationTests
{
    [Test]
    public async Task CreateListing_WithPanoramaPhotos_UploadsPanoramaFieldInvalidatesCacheAndOpensIn360Viewer()
    {
        var capturedFields = new List<(string FieldName, string? FileName)>();

        var apiClient = new Mock<IApiClient>();
        apiClient
            .Setup(c => c.PostMultipartAsync<CreateListingApiResponse>(
                "api/v1/landlord/listings",
                It.IsAny<MultipartFormDataContent>(),
                It.IsAny<CancellationToken>()))
            .Callback<string, MultipartFormDataContent, CancellationToken>((_, content, _) =>
            {
                foreach (var part in content)
                {
                    var name = part.Headers.ContentDisposition?.Name?.Trim('"') ?? string.Empty;
                    var fileName = part.Headers.ContentDisposition?.FileName?.Trim('"');
                    capturedFields.Add((name, fileName));
                }
            })
            .ReturnsAsync(new CreateListingApiResponse
            {
                ListingId = "room-created-360",
                Status = "Pending"
            });

        var galleryService = new Mock<IRoomGalleryService>();
        var createService = new CreateListingService(apiClient.Object, galleryService.Object);

        var request = new CreateListingRequest(
            Title: "ICTU Studio with 360 View",
            Address: "Z115 Street, Thai Nguyen",
            MonthlyRentVnd: 2_200_000,
            DepositVnd: 2_200_000,
            AreaM2: 24,
            RoomType: "MiniApartment",
            Description: "Bright studio with panorama view",
            Photos:
            [
                CreateTestPhoto("std1.jpg", is360: false),
                CreateTestPhoto("std2.jpg", is360: false),
                CreateTestPhoto("std3.jpg", is360: false)
            ])
        {
            PanoramaPhotos =
            [
                CreateTestPhoto("living_360.jpg", is360: true)
            ]
        };

        var createResult = await createService.CreateListingAsync(request);

        Assert.Multiple(() =>
        {
            Assert.That(createResult.IsSuccess, Is.True);
            Assert.That(createResult.ListingId, Is.EqualTo("room-created-360"));
            Assert.That(capturedFields.Count(f => f.FieldName == "photos"), Is.EqualTo(3));
            Assert.That(capturedFields.Count(f => f.FieldName == "panoramaPhotos" && f.FileName == "living_360.jpg"), Is.EqualTo(1));
        });

        galleryService.Verify(g => g.InvalidateCache("room-created-360"), Times.Once);

        // Now verify the uploaded panorama returned by GET gallery opens in the interactive 360° viewer.
        var uploadedPanoramaUrl = "https://cdn.roomtorentradar.test/rooms/room-created-360/living_360.jpg";
        galleryService
            .Setup(g => g.GetGalleryAsync("room-created-360", false, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RoomGalleryModel
            {
                RoomId = "room-created-360",
                TotalCount = 2,
                HasPhotos = true,
                Has360Photos = true,
                Photos =
                [
                    new RoomPhotoModel { Id = "p1", RoomId = "room-created-360", Url = "https://cdn.roomtorentradar.test/std1.jpg", Is360 = false, DisplayOrder = 0 },
                    new RoomPhotoModel { Id = "p-360", RoomId = "room-created-360", Url = uploadedPanoramaUrl, Is360 = true, Caption = "Living 360", DisplayOrder = 1 }
                ]
            });

        string? navigatedRoute = null;
        IDictionary<string, object>? navigatedParams = null;
        var nav = new Mock<INavigationService>();
        nav.Setup(n => n.GoToAsync(It.IsAny<string>(), It.IsAny<IDictionary<string, object>>()))
            .Callback<string, IDictionary<string, object>>((route, parameters) =>
            {
                navigatedRoute = route;
                navigatedParams = parameters;
            })
            .Returns(Task.CompletedTask);

        var galleryVm = new RoomGalleryViewModel(nav.Object, galleryService.Object);
        await galleryVm.LoadAsync("room-created-360", isRoomAvailable: true, roomTitle: "ICTU Studio with 360 View");
        await galleryVm.Open360ViewerCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(galleryVm.Has360Photos, Is.True);
            Assert.That(navigatedRoute, Is.EqualTo(AppRoutes.PanoramaViewer));
            Assert.That(navigatedParams, Is.Not.Null);
        });

        var viewerVm = new Panorama360ViewerViewModel(new PanoramaViewerHtmlBuilder(), nav.Object);
        viewerVm.ApplyQueryAttributes(navigatedParams!);

        Assert.Multiple(() =>
        {
            Assert.That(viewerVm.HasError, Is.False);
            Assert.That(viewerVm.IsViewerVisible, Is.True);
            Assert.That(viewerVm.ViewerHtml, Does.Contain(uploadedPanoramaUrl));
            Assert.That(viewerVm.ViewerHtml, Does.Contain("window.resetView"));
        });
    }

    [Test]
    public async Task EditListing_RetainsExistingAndUploadsNewPanorama_InvalidatesCacheAndOpensBothIn360Viewer()
    {
        const string existingPanoUrl = "https://cdn.roomtorentradar.test/rooms/room-edit-1/existing_360.jpg";
        const string newPanoUrl = "https://cdn.roomtorentradar.test/rooms/room-edit-1/new_360.jpg";

        var capturedFields = new List<(string FieldName, string? FileName, string? Value)>();
        var apiClient = new Mock<IApiClient>();
        var multipartPut = new Mock<IMultipartPutApiClient>();
        multipartPut
            .Setup(c => c.PutMultipartAsync<LandlordListingManagementService.UpdateListingApiResponse>(
                "api/v1/landlord/listings/room-edit-1",
                It.IsAny<MultipartFormDataContent>(),
                It.IsAny<CancellationToken>()))
            .Callback<string, MultipartFormDataContent, CancellationToken>((_, content, _) =>
            {
                foreach (var part in content)
                {
                    var name = part.Headers.ContentDisposition?.Name?.Trim('"') ?? string.Empty;
                    var fileName = part.Headers.ContentDisposition?.FileName?.Trim('"');
                    string? textVal = fileName is null ? part.ReadAsStringAsync().GetAwaiter().GetResult() : null;
                    capturedFields.Add((name, fileName, textVal));
                }
            })
            .ReturnsAsync(new LandlordListingManagementService.UpdateListingApiResponse
            {
                ListingId = "room-edit-1",
                Status = "Pending",
                ImageUrls = ["https://cdn.roomtorentradar.test/std1.jpg", "https://cdn.roomtorentradar.test/std2.jpg", "https://cdn.roomtorentradar.test/std3.jpg"]
            });

        var galleryService = new Mock<IRoomGalleryService>();
        var managementService = new LandlordListingManagementService(apiClient.Object, multipartPut.Object, galleryService.Object);

        apiClient
            .Setup(c => c.GetAsync<LandlordListingDetailModel>("api/v1/landlord/listings/room-edit-1/detail", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LandlordListingDetailModel(
                ListingId: "room-edit-1",
                Title: "Edited ICTU Room",
                Address: "Z115 Street, Thai Nguyen",
                MonthlyRentVnd: 2_500_000,
                DepositVnd: 2_500_000,
                AreaM2: 26,
                RoomType: "MiniApartment",
                Description: "Updated description",
                Status: "Available",
                ModerationState: "Verified",
                IsVerified: true,
                IsPubliclyVisible: true,
                ImageUrls: ["https://cdn.roomtorentradar.test/std1.jpg", "https://cdn.roomtorentradar.test/std2.jpg", "https://cdn.roomtorentradar.test/std3.jpg", existingPanoUrl],
                CreatedAtUtc: DateTime.UtcNow.AddDays(-5),
                LastUpdatedUtc: DateTime.UtcNow.AddDays(-1),
                Latitude: 21.5852,
                Longitude: 105.8073,
                Images:
                [
                    new ListingImageModel("i1", "https://cdn.roomtorentradar.test/std1.jpg", Is360: false, IsCover: true, DisplayOrder: 0),
                    new ListingImageModel("i2", "https://cdn.roomtorentradar.test/std2.jpg", Is360: false, IsCover: false, DisplayOrder: 1),
                    new ListingImageModel("i3", "https://cdn.roomtorentradar.test/std3.jpg", Is360: false, IsCover: false, DisplayOrder: 2),
                    new ListingImageModel("i4", existingPanoUrl, Is360: true, IsCover: false, DisplayOrder: 3)
                ]));

        var mediaPicker = new Mock<IMediaPickerService>();
        mediaPicker
            .Setup(p => p.PickPhotosAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([CreateTestPhoto("new_360.jpg", is360: false)]);

        var nav = new Mock<INavigationService>();
        var editVm = new EditListingViewModel(managementService, mediaPicker.Object, nav.Object)
        {
            NavigationBackHandler = () => Task.CompletedTask
        };

        await editVm.LoadListingAsync("room-edit-1");

        Assert.Multiple(() =>
        {
            Assert.That(editVm.Photos, Has.Count.EqualTo(3));
            Assert.That(editVm.PanoramaPhotos, Has.Count.EqualTo(1));
            Assert.That(editVm.PanoramaPhotos[0].RemoteUrl, Is.EqualTo(existingPanoUrl));
        });

        await editVm.PickPanoramaPhotosCommand.ExecuteAsync(null);
        Assert.That(editVm.PanoramaPhotos, Has.Count.EqualTo(2));

        await editVm.SaveListingCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(editVm.IsSuccess, Is.True);
            Assert.That(capturedFields.Any(f => f.FieldName == "imageUrlsToRetain" && f.Value == existingPanoUrl), Is.False);
            Assert.That(capturedFields.Any(f => f.FieldName == "imageUrlsToRetain" && f.Value == "https://cdn.roomtorentradar.test/std1.jpg"), Is.True);
            Assert.That(capturedFields.Any(f => f.FieldName == "panoramaUrlsToRetain" && f.Value == existingPanoUrl), Is.True);
            Assert.That(capturedFields.Any(f => f.FieldName == "replacePanoramas"), Is.False);
            Assert.That(capturedFields.Any(f => f.FieldName == "panoramaPhotos" && f.FileName == "new_360.jpg"), Is.True);
        });

        galleryService.Verify(g => g.InvalidateCache("room-edit-1"), Times.Once);

        // Verify both retained and newly uploaded panoramas open in the 360° viewer.
        var viewerVm = new Panorama360ViewerViewModel(new PanoramaViewerHtmlBuilder(), nav.Object);
        viewerVm.ApplyQueryAttributes(new Dictionary<string, object>
        {
            [RoomGalleryViewModel.PhotosQueryKey] = new List<RoomPhotoModel>
            {
                new() { Id = "i4", Url = existingPanoUrl, Is360 = true },
                new() { Id = "i5", Url = newPanoUrl, Is360 = true }
            },
            [RoomGalleryViewModel.StartIndexQueryKey] = 0,
            [RoomGalleryViewModel.RoomTitleQueryKey] = "Edited ICTU Room"
        });

        Assert.Multiple(() =>
        {
            Assert.That(viewerVm.HasError, Is.False);
            Assert.That(viewerVm.HasMultiplePanoramas, Is.True);
            Assert.That(viewerVm.CounterText, Is.EqualTo("360° (1 / 2)"));
            Assert.That(viewerVm.ViewerHtml, Does.Contain(existingPanoUrl));
        });

        viewerVm.NextPanoramaCommand.Execute(null);
        Assert.That(viewerVm.ViewerHtml, Does.Contain(newPanoUrl));
    }

    [Test]
    public async Task EditListing_RemovingAllExistingPanoramas_SendsReplacePanoramasTrue()
    {
        const string existingPanoUrl = "https://cdn.roomtorentradar.test/pano-old.jpg";
        var capturedFields = new List<(string FieldName, string? Value)>();

        var apiClient = new Mock<IApiClient>();
        var multipartPut = new Mock<IMultipartPutApiClient>();
        multipartPut
            .Setup(c => c.PutMultipartAsync<LandlordListingManagementService.UpdateListingApiResponse>(
                "api/v1/landlord/listings/room-edit-remove-pano",
                It.IsAny<MultipartFormDataContent>(),
                It.IsAny<CancellationToken>()))
            .Callback<string, MultipartFormDataContent, CancellationToken>((_, content, _) =>
            {
                foreach (var part in content)
                {
                    var name = part.Headers.ContentDisposition?.Name?.Trim('"') ?? string.Empty;
                    var value = part is StringContent ? part.ReadAsStringAsync().GetAwaiter().GetResult() : null;
                    capturedFields.Add((name, value));
                }
            })
            .ReturnsAsync(new LandlordListingManagementService.UpdateListingApiResponse
            {
                ListingId = "room-edit-remove-pano",
                Status = "Pending",
                ImageUrls = ["https://cdn.roomtorentradar.test/std1.jpg", "https://cdn.roomtorentradar.test/std2.jpg", "https://cdn.roomtorentradar.test/std3.jpg"]
            });

        apiClient
            .Setup(c => c.GetAsync<LandlordListingDetailModel>("api/v1/landlord/listings/room-edit-remove-pano/detail", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LandlordListingDetailModel(
                ListingId: "room-edit-remove-pano",
                Title: "Edited Room",
                Address: "Z115 Street, Thai Nguyen",
                MonthlyRentVnd: 2_500_000,
                DepositVnd: 2_500_000,
                AreaM2: 26,
                RoomType: "MiniApartment",
                Description: "Updated description",
                Status: "Available",
                ModerationState: "Verified",
                IsVerified: true,
                IsPubliclyVisible: true,
                ImageUrls: ["https://cdn.roomtorentradar.test/std1.jpg", "https://cdn.roomtorentradar.test/std2.jpg", "https://cdn.roomtorentradar.test/std3.jpg"],
                CreatedAtUtc: DateTime.UtcNow.AddDays(-5),
                LastUpdatedUtc: DateTime.UtcNow.AddDays(-1),
                Latitude: 21.5852,
                Longitude: 105.8073,
                Images:
                [
                    new ListingImageModel("i1", "https://cdn.roomtorentradar.test/std1.jpg", Is360: false, IsCover: true, DisplayOrder: 0),
                    new ListingImageModel("i2", "https://cdn.roomtorentradar.test/std2.jpg", Is360: false, IsCover: false, DisplayOrder: 1),
                    new ListingImageModel("i3", "https://cdn.roomtorentradar.test/std3.jpg", Is360: false, IsCover: false, DisplayOrder: 2),
                    new ListingImageModel("i4", existingPanoUrl, Is360: true, IsCover: false, DisplayOrder: 3)
                ]));

        var managementService = new LandlordListingManagementService(apiClient.Object, multipartPut.Object, Mock.Of<IRoomGalleryService>());
        var editVm = new EditListingViewModel(managementService, Mock.Of<IMediaPickerService>(), Mock.Of<INavigationService>())
        {
            NavigationBackHandler = () => Task.CompletedTask
        };

        await editVm.LoadListingAsync("room-edit-remove-pano");
        Assert.That(editVm.PanoramaPhotos, Has.Count.EqualTo(1));

        editVm.RemovePanoramaPhotoCommand.Execute(editVm.PanoramaPhotos[0]);
        Assert.That(editVm.PanoramaPhotos, Is.Empty);

        await editVm.SaveListingCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(editVm.IsSuccess, Is.True);
            Assert.That(capturedFields.Any(f => f.FieldName == "replacePanoramas" && f.Value == "true"), Is.True);
            Assert.That(capturedFields.Any(f => f.FieldName == "panoramaUrlsToRetain"), Is.False);
        });
    }

    [Test]
    public async Task EditListing_AfterRejectedOversizedPanoramaPick_StillSavesValidListing()
    {
        var apiClient = new Mock<IApiClient>();
        var multipartPut = new Mock<IMultipartPutApiClient>();
        multipartPut
            .Setup(c => c.PutMultipartAsync<LandlordListingManagementService.UpdateListingApiResponse>(
                "api/v1/landlord/listings/room-edit-stale-error",
                It.IsAny<MultipartFormDataContent>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LandlordListingManagementService.UpdateListingApiResponse
            {
                ListingId = "room-edit-stale-error",
                Status = "Pending",
                ImageUrls = ["https://cdn.roomtorentradar.test/std1.jpg", "https://cdn.roomtorentradar.test/std2.jpg", "https://cdn.roomtorentradar.test/std3.jpg"]
            });

        apiClient
            .Setup(c => c.GetAsync<LandlordListingDetailModel>("api/v1/landlord/listings/room-edit-stale-error/detail", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LandlordListingDetailModel(
                ListingId: "room-edit-stale-error",
                Title: "Valid Room",
                Address: "Z115 Street, Thai Nguyen",
                MonthlyRentVnd: 2_500_000,
                DepositVnd: 2_500_000,
                AreaM2: 26,
                RoomType: "MiniApartment",
                Description: "Description",
                Status: "Available",
                ModerationState: "Verified",
                IsVerified: true,
                IsPubliclyVisible: true,
                ImageUrls: ["https://cdn.roomtorentradar.test/std1.jpg", "https://cdn.roomtorentradar.test/std2.jpg", "https://cdn.roomtorentradar.test/std3.jpg"],
                CreatedAtUtc: DateTime.UtcNow.AddDays(-5),
                LastUpdatedUtc: DateTime.UtcNow.AddDays(-1),
                Latitude: 21.5852,
                Longitude: 105.8073));

        var mediaPicker = new Mock<IMediaPickerService>();
        mediaPicker
            .Setup(p => p.PickPhotosAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(
            [
                new ListingPhotoItem
                {
                    FilePath = "C:\\temp\\huge_pano.jpg",
                    FileName = "huge_pano.jpg",
                    FileSizeBytes = 12L * 1024 * 1024, // > 10 MB
                    ContentType = "image/jpeg",
                    ContentBytes = [0xFF, 0xD8, 0xFF, 0xE0]
                }
            ]);

        var managementService = new LandlordListingManagementService(apiClient.Object, multipartPut.Object, Mock.Of<IRoomGalleryService>());
        var editVm = new EditListingViewModel(managementService, mediaPicker.Object, Mock.Of<INavigationService>())
        {
            NavigationBackHandler = () => Task.CompletedTask
        };

        await editVm.LoadListingAsync("room-edit-stale-error");
        await editVm.PickPanoramaPhotosCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(editVm.PanoramaPhotos, Is.Empty);
            Assert.That(editVm.PanoramaPhotosError, Is.Not.Null.And.Not.Empty);
        });

        editVm.Title = "Updated Valid Room Title";
        await editVm.SaveListingCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(editVm.PanoramaPhotosError, Is.Null);
            Assert.That(editVm.IsSuccess, Is.True);
        });
    }

    private static ListingPhotoItem CreateTestPhoto(string fileName, bool is360) =>
        new()
        {
            FilePath = $"C:\\temp\\{fileName}",
            FileName = fileName,
            FileSizeBytes = 4096,
            ContentType = "image/jpeg",
            ContentBytes = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10],
            Is360 = is360
        };
}
