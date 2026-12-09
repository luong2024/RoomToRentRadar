using Moq;
using NUnit.Framework;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Models.RoomGallery;
using RoomToRentRadar.Models.RoomListings;
using RoomToRentRadar.Services.RoomGallery;
using RoomToRentRadar.Services.RoomListings;
using RoomToRentRadar.ViewModels.RoomListings;

namespace RoomToRentRadarUnitTests.RoomListings;

[TestFixture]
public class ListingUploadPublishAndExploreRefreshTests
{
    [Test]
    public async Task CreateListing_PerPhotoUploadWithFailureAndRetry_SkipsAlreadyUploadedPhotosAndPublishesWithSelectedCover()
    {
        var createCalls = 0;
        var uploadCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var failStd3Once = true;
        string? publishedListingId = null;
        string? publishedCoverId = null;

        var createService = new Mock<ICreateListingService>();
        createService
            .Setup(s => s.CreateListingAsync(It.IsAny<CreateListingRequest>(), It.IsAny<CancellationToken>()))
            .Callback(() => createCalls++)
            .ReturnsAsync(CreateListingResult.Success("draft-listing-1"));

        var mediaService = new Mock<IRoomMediaManagementService>();
        mediaService
            .Setup(s => s.UploadPhotoAsync(
                "draft-listing-1",
                It.IsAny<Stream>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<bool>(),
                It.IsAny<string?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((string _, Stream _, string fileName, string _, bool is360, string? _, CancellationToken _) =>
            {
                uploadCounts[fileName] = uploadCounts.GetValueOrDefault(fileName) + 1;
                if (fileName == "std3.jpg" && failStd3Once)
                {
                    failStd3Once = false;
                    return RoomMediaOperationResult<RoomPhotoModel>.Failure("Transient network timeout.");
                }

                return RoomMediaOperationResult<RoomPhotoModel>.Success(new RoomPhotoModel
                {
                    Id = $"photo-{Path.GetFileNameWithoutExtension(fileName)}",
                    RoomId = "draft-listing-1",
                    Url = $"https://cdn.test/{fileName}",
                    ThumbnailUrl = $"https://cdn.test/thumb_{fileName}",
                    Is360 = is360
                });
            });

        var managementService = new Mock<ILandlordListingManagementService>();
        managementService
            .Setup(s => s.PublishListingAsync("draft-listing-1", It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Callback<string, string?, CancellationToken>((id, cover, _) =>
            {
                publishedListingId = id;
                publishedCoverId = cover;
            })
            .ReturnsAsync(ListingManagementOperationResult.Success("draft-listing-1", isPublished: true, coverImageId: "photo-std2"));

        var exploreNotifier = new ExploreRefreshNotifier();
        var vm = new CreateListingViewModel(
            createService.Object,
            Mock.Of<IMediaPickerService>(),
            sessionService: null,
            mediaManagementService: mediaService.Object,
            listingManagementService: managementService.Object,
            exploreRefreshNotifier: exploreNotifier)
        {
            NavigationBackHandler = () => Task.CompletedTask,
            ResultPopupHandler = (_, _, _) => Task.CompletedTask,
            LocationPickerHandler = _ => Task.FromResult(new ListingLocationPickerResult(
                ListingLocationPickerOutcome.Confirmed,
                new RoomToRentRadar.Models.MapSearch.GeoCoordinate(21.5852, 105.8073))),
            Title = "Spacious ICTU Studio Room",
            SelectedRoomType = "MiniApartment",
            AreaText = "25",
            Address = "10 Z115 Street, Thai Nguyen",
            PriceText = "2500000",
            DepositText = "2500000",
            Description = "Bright studio near campus"
        };

        await vm.OpenLocationPickerCommand.ExecuteAsync(null);

        var std1 = CreatePhoto("std1.jpg", is360: false);
        var std2 = CreatePhoto("std2.jpg", is360: false);
        var std3 = CreatePhoto("std3.jpg", is360: false);
        var pano1 = CreatePhoto("pano1.jpg", is360: true);
        vm.Photos.Add(std1);
        vm.Photos.Add(std2);
        vm.Photos.Add(std3);
        vm.PanoramaPhotos.Add(pano1);

        // User chooses photo #2 as Cover
        vm.SelectCoverPhotoCommand.Execute(std2);
        Assert.Multiple(() =>
        {
            Assert.That(std1.IsCover, Is.False);
            Assert.That(std2.IsCover, Is.True);
            Assert.That(std3.IsCover, Is.False);
        });

        // First submit: std3 fails -> listing remains unpublished, retry is enabled
        await vm.SubmitListingCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(createCalls, Is.EqualTo(1));
            Assert.That(vm.HasFailedUploads, Is.True);
            Assert.That(vm.IsSuccess, Is.False);
            Assert.That(std1.IsUploaded, Is.True);
            Assert.That(std2.IsUploaded, Is.True);
            Assert.That(std3.IsFailed, Is.True);
            Assert.That(pano1.IsUploaded, Is.True);
            Assert.That(publishedListingId, Is.Null);
            Assert.That(exploreNotifier.HasPendingRefresh, Is.False);
        });

        // Retry failed photos: only std3 is uploaded; succeeded photos are NOT re-uploaded
        await vm.RetryFailedUploadsCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(createCalls, Is.EqualTo(1));
            Assert.That(uploadCounts["std1.jpg"], Is.EqualTo(1));
            Assert.That(uploadCounts["std2.jpg"], Is.EqualTo(1));
            Assert.That(uploadCounts["pano1.jpg"], Is.EqualTo(1));
            Assert.That(uploadCounts["std3.jpg"], Is.EqualTo(2));
            Assert.That(vm.HasFailedUploads, Is.False);
            Assert.That(vm.IsSuccess, Is.True);
            Assert.That(vm.PublishedStatusText, Is.EqualTo("Published"));
            Assert.That(publishedListingId, Is.EqualTo("draft-listing-1"));
            Assert.That(publishedCoverId, Is.EqualTo("photo-std2"));
            Assert.That(exploreNotifier.HasPendingRefresh, Is.True);
        });
    }

    [Test]
    public async Task EditListing_ReopeningPreservesSelectedCoverAndRefreshesExploreOnPublishedUpdate()
    {
        UpdateListingRequest? capturedRequest = null;
        var managementService = new Mock<ILandlordListingManagementService>();
        managementService
            .Setup(s => s.GetListingDetailAsync("room-cover-1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LandlordListingDetailModel(
                ListingId: "room-cover-1",
                Title: "ICTU Room With Cover",
                Address: "Z115 Street, Thai Nguyen",
                MonthlyRentVnd: 2_400_000,
                DepositVnd: 2_400_000,
                AreaM2: 24,
                RoomType: "MiniApartment",
                Description: "Clean room",
                Status: "Available",
                ModerationState: "Verified",
                IsVerified: true,
                IsPubliclyVisible: true,
                ImageUrls: ["https://cdn.test/1.jpg", "https://cdn.test/2.jpg", "https://cdn.test/3.jpg"],
                CreatedAtUtc: DateTime.UtcNow.AddDays(-3),
                LastUpdatedUtc: DateTime.UtcNow.AddDays(-1),
                Latitude: 21.5852,
                Longitude: 105.8073,
                Images:
                [
                    new ListingImageModel("img-1", "https://cdn.test/1.jpg", Is360: false, IsCover: false, DisplayOrder: 0),
                    new ListingImageModel("img-2", "https://cdn.test/2.jpg", Is360: false, IsCover: true, DisplayOrder: 1),
                    new ListingImageModel("img-3", "https://cdn.test/3.jpg", Is360: false, IsCover: false, DisplayOrder: 2)
                ],
                CoverImageId: "img-2",
                CoverImageUrl: "https://cdn.test/2.jpg"));

        managementService
            .Setup(s => s.UpdateListingAsync(It.IsAny<UpdateListingRequest>(), It.IsAny<CancellationToken>()))
            .Callback<UpdateListingRequest, CancellationToken>((req, _) => capturedRequest = req)
            .ReturnsAsync(ListingManagementOperationResult.Success(
                "room-cover-1",
                ["https://cdn.test/1.jpg", "https://cdn.test/2.jpg", "https://cdn.test/3.jpg"],
                isPublished: true,
                coverImageId: "img-3"));

        var exploreNotifier = new ExploreRefreshNotifier();
        var vm = new EditListingViewModel(
            managementService.Object,
            Mock.Of<IMediaPickerService>(),
            Mock.Of<INavigationService>(),
            sessionState: null,
            mediaManagementService: null,
            exploreRefreshNotifier: exploreNotifier)
        {
            NavigationBackHandler = () => Task.CompletedTask,
            ResultPopupHandler = (_, _, _) => Task.CompletedTask
        };

        await vm.LoadListingAsync("room-cover-1");

        // Reopening Edit preserves server-selected cover (img-2)
        Assert.Multiple(() =>
        {
            Assert.That(vm.Photos, Has.Count.EqualTo(3));
            Assert.That(vm.Photos[0].IsCover, Is.False);
            Assert.That(vm.Photos[1].IsCover, Is.True);
            Assert.That(vm.Photos[2].IsCover, Is.False);
        });

        // Switch cover to img-3 and save
        vm.SelectCoverPhotoCommand.Execute(vm.Photos[2]);
        await vm.SaveListingCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(capturedRequest, Is.Not.Null);
            Assert.That(capturedRequest!.CoverImageId, Is.EqualTo("img-3"));
            Assert.That(vm.IsSuccess, Is.True);
            Assert.That(vm.CurrentStatusSummary, Is.EqualTo("Current status: Published"));
            Assert.That(exploreNotifier.HasPendingRefresh, Is.True);
        });
    }

    [Test]
    public async Task ExploreRefresh_RoomListingsViewModel_ReloadsWhenListingPublished()
    {
        var getRoomsCalls = 0;
        var listingsService = new Mock<IRoomListingsService>();
        listingsService
            .Setup(s => s.GetRoomListingsAsync(
                It.IsAny<int>(),
                It.IsAny<int>(),
                It.IsAny<RoomSortOption>(),
                It.IsAny<string?>(),
                It.IsAny<RoomFilterCriteria?>(),
                It.IsAny<CancellationToken>()))
            .Callback(() => getRoomsCalls++)
            .ReturnsAsync(new PagedResponse<RoomListItemModel>([], 1, 6, 0));

        var sessionService = new Mock<IAuthenticationSessionService>();
        sessionService.SetupGet(s => s.IsInitialized).Returns(true);
        sessionService.SetupGet(s => s.IsAuthenticated).Returns(false);

        var favService = new Mock<IFavouritesService>();
        var coordinator = new Mock<IFavouritesCoordinator>();
        var favStore = new FavouritesListStore(favService.Object, sessionService.Object, coordinator.Object, new FavouritesCache());
        var exploreNotifier = new ExploreRefreshNotifier();

        var exploreVm = new RoomListingsViewModel(
            listingsService.Object,
            Mock.Of<IErrorHandler>(),
            Mock.Of<INavigationService>(),
            sessionService.Object,
            Mock.Of<IFavoriteFeedbackService>(),
            coordinator.Object,
            favStore,
            exploreNotifier);

        await exploreVm.InitializeCommand.ExecuteAsync(null);
        Assert.That(getRoomsCalls, Is.EqualTo(1));

        // Simulate publishing a listing
        exploreNotifier.NotifyListingPublished();
        Assert.That(exploreNotifier.HasPendingRefresh, Is.True);

        // Returning to Explore triggers a refresh and consumes the signal
        await exploreVm.InitializeCommand.ExecuteAsync(null);
        Assert.Multiple(() =>
        {
            Assert.That(getRoomsCalls, Is.EqualTo(2));
            Assert.That(exploreNotifier.HasPendingRefresh, Is.False);
        });
    }

    private static ListingPhotoItem CreatePhoto(string fileName, bool is360) => new()
    {
        FilePath = $"C:\\temp\\{fileName}",
        FileName = fileName,
        FileSizeBytes = 4096,
        ContentType = "image/jpeg",
        ContentBytes = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10],
        Is360 = is360
    };
}
