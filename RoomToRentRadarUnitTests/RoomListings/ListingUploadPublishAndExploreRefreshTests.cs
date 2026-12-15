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
                It.IsAny<CancellationToken>(),
                It.IsAny<string?>()))
            .ReturnsAsync((string _, Stream _, string fileName, string _, bool is360, string? _, CancellationToken _, string? _) =>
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

        FillRequiredExtendedFields(vm.Extended);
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

    [Test]
    public async Task CreateListing_EditPriceAndCoordinatesAfterUploadFailure_SyncsUpdatedDraftBeforePublish()
    {
        var failOnce = true;
        UpdateListingRequest? syncedDraftRequest = null;

        var createService = new Mock<ICreateListingService>();
        createService
            .Setup(s => s.CreateListingAsync(It.IsAny<CreateListingRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateListingResult.Success("draft-sync-1"));

        var mediaService = new Mock<IRoomMediaManagementService>();
        mediaService
            .Setup(s => s.UploadPhotoAsync(
                "draft-sync-1",
                It.IsAny<Stream>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<bool>(),
                It.IsAny<string?>(),
                It.IsAny<CancellationToken>(),
                It.IsAny<string?>()))
            .ReturnsAsync((string _, Stream _, string fileName, string _, bool is360, string? _, CancellationToken _, string? _) =>
            {
                if (fileName == "std3.jpg" && failOnce)
                {
                    failOnce = false;
                    return RoomMediaOperationResult<RoomPhotoModel>.Failure("Network hiccup");
                }

                return RoomMediaOperationResult<RoomPhotoModel>.Success(new RoomPhotoModel
                {
                    Id = $"id-{fileName}",
                    RoomId = "draft-sync-1",
                    Url = $"http://10.0.2.2:49966/uploads/{fileName}",
                    RawUrl = $"http://localhost:49966/uploads/{fileName}",
                    Is360 = is360
                });
            });

        var managementService = new Mock<ILandlordListingManagementService>();
        managementService
            .Setup(s => s.UpdateListingAsync(It.IsAny<UpdateListingRequest>(), It.IsAny<CancellationToken>()))
            .Callback<UpdateListingRequest, CancellationToken>((req, _) => syncedDraftRequest = req)
            .ReturnsAsync(ListingManagementOperationResult.Success("draft-sync-1"));
        managementService
            .Setup(s => s.PublishListingAsync("draft-sync-1", It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ListingManagementOperationResult.Success("draft-sync-1", isPublished: true));

        var locationToReturn = new RoomToRentRadar.Models.MapSearch.GeoCoordinate(21.5850, 105.8070);
        var vm = new CreateListingViewModel(
            createService.Object,
            Mock.Of<IMediaPickerService>(),
            sessionService: null,
            mediaManagementService: mediaService.Object,
            listingManagementService: managementService.Object,
            exploreRefreshNotifier: new ExploreRefreshNotifier())
        {
            NavigationBackHandler = () => Task.CompletedTask,
            ResultPopupHandler = (_, _, _) => Task.CompletedTask,
            LocationPickerHandler = _ => Task.FromResult(new ListingLocationPickerResult(ListingLocationPickerOutcome.Confirmed, locationToReturn)),
            Title = "Initial Title",
            SelectedRoomType = "MiniApartment",
            AreaText = "25",
            Address = "10 Z115 Street",
            PriceText = "2000000",
            DepositText = "2000000",
            Description = "Desc"
        };

        FillRequiredExtendedFields(vm.Extended);
        await vm.OpenLocationPickerCommand.ExecuteAsync(null);
        vm.Photos.Add(CreatePhoto("std1.jpg", false));
        vm.Photos.Add(CreatePhoto("std2.jpg", false));
        vm.Photos.Add(CreatePhoto("std3.jpg", false));

        // First attempt fails on std3
        await vm.SubmitListingCommand.ExecuteAsync(null);
        Assert.That(vm.HasFailedUploads, Is.True);

        // User edits price and updates map pin before retrying
        vm.PriceText = "2800000";
        locationToReturn = new RoomToRentRadar.Models.MapSearch.GeoCoordinate(21.5900, 105.8120);
        await vm.OpenLocationPickerCommand.ExecuteAsync(null);

        await vm.RetryFailedUploadsCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(vm.IsSuccess, Is.True);
            Assert.That(syncedDraftRequest, Is.Not.Null);
            Assert.That(syncedDraftRequest!.MonthlyRentVnd, Is.EqualTo(2_800_000m));
            Assert.That(syncedDraftRequest.Location?.Latitude, Is.EqualTo(21.5900));
            Assert.That(syncedDraftRequest.Location?.Longitude, Is.EqualTo(105.8120));
            Assert.That(syncedDraftRequest.RetainedImageUrls, Does.Contain("http://localhost:49966/uploads/std1.jpg"));
        });
    }

    [Test]
    public async Task CreateListing_DeleteAlreadyUploadedPhotoAfterPartialFailure_DeletesPhotoFromDraftBeforePublish()
    {
        var failStd4Once = true;
        var deletedPhotoIds = new List<string>();

        var createService = new Mock<ICreateListingService>();
        createService
            .Setup(s => s.CreateListingAsync(It.IsAny<CreateListingRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateListingResult.Success("draft-del-1"));

        var mediaService = new Mock<IRoomMediaManagementService>();
        mediaService
            .Setup(s => s.UploadPhotoAsync(
                "draft-del-1",
                It.IsAny<Stream>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<bool>(),
                It.IsAny<string?>(),
                It.IsAny<CancellationToken>(),
                It.IsAny<string?>()))
            .ReturnsAsync((string _, Stream _, string fileName, string _, bool is360, string? _, CancellationToken _, string? _) =>
            {
                if (fileName == "std4.jpg" && failStd4Once)
                {
                    failStd4Once = false;
                    return RoomMediaOperationResult<RoomPhotoModel>.Failure("Upload failed");
                }

                return RoomMediaOperationResult<RoomPhotoModel>.Success(new RoomPhotoModel
                {
                    Id = $"photo-{Path.GetFileNameWithoutExtension(fileName)}",
                    RoomId = "draft-del-1",
                    Url = $"https://cdn.test/{fileName}",
                    RawUrl = $"https://cdn.test/{fileName}",
                    Is360 = is360
                });
            });
        mediaService
            .Setup(s => s.DeletePhotoAsync("draft-del-1", It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback<string, string, CancellationToken>((_, id, _) => deletedPhotoIds.Add(id))
            .ReturnsAsync(RoomMediaOperationResult.Success());

        var managementService = new Mock<ILandlordListingManagementService>();
        managementService
            .Setup(s => s.PublishListingAsync("draft-del-1", It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ListingManagementOperationResult.Success("draft-del-1", isPublished: true));

        var vm = new CreateListingViewModel(
            createService.Object,
            Mock.Of<IMediaPickerService>(),
            sessionService: null,
            mediaManagementService: mediaService.Object,
            listingManagementService: managementService.Object,
            exploreRefreshNotifier: new ExploreRefreshNotifier())
        {
            NavigationBackHandler = () => Task.CompletedTask,
            ResultPopupHandler = (_, _, _) => Task.CompletedTask,
            LocationPickerHandler = _ => Task.FromResult(new ListingLocationPickerResult(
                ListingLocationPickerOutcome.Confirmed,
                new RoomToRentRadar.Models.MapSearch.GeoCoordinate(21.5852, 105.8073))),
            Title = "Room With Deleted Photo",
            SelectedRoomType = "MiniApartment",
            AreaText = "25",
            Address = "10 Z115 Street",
            PriceText = "2500000",
            DepositText = "2500000",
            Description = "Desc"
        };

        FillRequiredExtendedFields(vm.Extended);
        await vm.OpenLocationPickerCommand.ExecuteAsync(null);
        var std1 = CreatePhoto("std1.jpg", false);
        var std2 = CreatePhoto("std2.jpg", false);
        var std3 = CreatePhoto("std3.jpg", false);
        var std4 = CreatePhoto("std4.jpg", false);
        vm.Photos.Add(std1);
        vm.Photos.Add(std2);
        vm.Photos.Add(std3);
        vm.Photos.Add(std4);

        // First attempt: std1, std2, std3 upload; std4 fails
        await vm.SubmitListingCommand.ExecuteAsync(null);
        Assert.That(vm.HasFailedUploads, Is.True);
        Assert.That(std2.UploadedPhotoId, Is.EqualTo("photo-std2"));

        // User removes std2 (which was already uploaded!) and retries
        vm.RemovePhotoCommand.Execute(std2);
        await vm.RetryFailedUploadsCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(vm.IsSuccess, Is.True);
            Assert.That(deletedPhotoIds, Is.EquivalentTo(new[] { "photo-std2" }));
        });
    }

    [Test]
    public async Task CreateListing_RetryAfterLostResponse_ReusesStableClientUploadIdAndReceivesSamePhotoId()
    {
        var serverStoreByClientKey = new Dictionary<string, RoomPhotoModel>(StringComparer.Ordinal);
        var dropResponseOnceForStd3 = true;
        var seenKeysForStd3 = new List<string?>();

        var createService = new Mock<ICreateListingService>();
        createService
            .Setup(s => s.CreateListingAsync(It.IsAny<CreateListingRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateListingResult.Success("draft-idem-1"));

        var mediaService = new Mock<IRoomMediaManagementService>();
        mediaService
            .Setup(s => s.UploadPhotoAsync(
                "draft-idem-1",
                It.IsAny<Stream>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<bool>(),
                It.IsAny<string?>(),
                It.IsAny<CancellationToken>(),
                It.IsAny<string?>()))
            .ReturnsAsync((string _, Stream _, string fileName, string _, bool is360, string? _, CancellationToken _, string? clientUploadId) =>
            {
                if (fileName == "std3.jpg")
                {
                    seenKeysForStd3.Add(clientUploadId);
                }

                // Backend idempotent save by clientUploadId
                if (!string.IsNullOrWhiteSpace(clientUploadId) &&
                    serverStoreByClientKey.TryGetValue(clientUploadId, out var existing))
                {
                    return RoomMediaOperationResult<RoomPhotoModel>.Success(existing);
                }

                var created = new RoomPhotoModel
                {
                    Id = $"photo-{Guid.NewGuid():N}",
                    RoomId = "draft-idem-1",
                    Url = $"https://cdn.test/{fileName}",
                    RawUrl = $"https://cdn.test/{fileName}",
                    Is360 = is360
                };
                if (!string.IsNullOrWhiteSpace(clientUploadId))
                {
                    serverStoreByClientKey[clientUploadId] = created;
                }

                if (fileName == "std3.jpg" && dropResponseOnceForStd3)
                {
                    dropResponseOnceForStd3 = false;
                    return RoomMediaOperationResult<RoomPhotoModel>.Failure("Connection reset after server saved.");
                }

                return RoomMediaOperationResult<RoomPhotoModel>.Success(created);
            });

        var managementService = new Mock<ILandlordListingManagementService>();
        managementService
            .Setup(s => s.PublishListingAsync("draft-idem-1", It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ListingManagementOperationResult.Success("draft-idem-1", isPublished: true));

        var vm = new CreateListingViewModel(
            createService.Object,
            Mock.Of<IMediaPickerService>(),
            sessionService: null,
            mediaManagementService: mediaService.Object,
            listingManagementService: managementService.Object,
            exploreRefreshNotifier: new ExploreRefreshNotifier())
        {
            NavigationBackHandler = () => Task.CompletedTask,
            ResultPopupHandler = (_, _, _) => Task.CompletedTask,
            LocationPickerHandler = _ => Task.FromResult(new ListingLocationPickerResult(
                ListingLocationPickerOutcome.Confirmed,
                new RoomToRentRadar.Models.MapSearch.GeoCoordinate(21.5852, 105.8073))),
            Title = "Idempotent Room",
            SelectedRoomType = "MiniApartment",
            AreaText = "25",
            Address = "10 Z115 Street",
            PriceText = "2500000",
            DepositText = "2500000",
            Description = "Desc"
        };

        FillRequiredExtendedFields(vm.Extended);
        await vm.OpenLocationPickerCommand.ExecuteAsync(null);
        var std1 = CreatePhoto("std1.jpg", false);
        var std2 = CreatePhoto("std2.jpg", false);
        var std3 = CreatePhoto("std3.jpg", false);
        vm.Photos.Add(std1);
        vm.Photos.Add(std2);
        vm.Photos.Add(std3);

        await vm.SubmitListingCommand.ExecuteAsync(null);
        Assert.That(vm.HasFailedUploads, Is.True);
        var savedIdOnServer = serverStoreByClientKey[std3.Id].Id;

        await vm.RetryFailedUploadsCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(vm.IsSuccess, Is.True);
            Assert.That(seenKeysForStd3, Has.Count.EqualTo(2));
            Assert.That(seenKeysForStd3[0], Is.EqualTo(std3.Id));
            Assert.That(seenKeysForStd3[1], Is.EqualTo(std3.Id));
            Assert.That(std3.UploadedPhotoId, Is.EqualTo(savedIdOnServer));
            Assert.That(serverStoreByClientKey, Has.Count.EqualTo(3));
        });
    }

    [Test]
    public async Task EditListing_RejectedListingWithNewPhoto_UsesPutMultipartInsteadOfGalleryUpload()
    {
        UpdateListingRequest? capturedRequest = null;
        var managementService = new Mock<ILandlordListingManagementService>();
        managementService
            .Setup(s => s.GetListingDetailAsync("room-rejected-1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LandlordListingDetailModel(
                ListingId: "room-rejected-1",
                Title: "Rejected Room",
                Address: "Z115 Street",
                MonthlyRentVnd: 2_000_000,
                DepositVnd: 2_000_000,
                AreaM2: 22,
                RoomType: "BoardingRoom",
                Description: "Needs better photos",
                Status: "Pending",
                ModerationState: "Rejected",
                IsVerified: false,
                IsPubliclyVisible: false,
                ImageUrls: ["https://cdn.test/1.jpg", "https://cdn.test/2.jpg", "https://cdn.test/3.jpg"],
                CreatedAtUtc: DateTime.UtcNow.AddDays(-2),
                LastUpdatedUtc: DateTime.UtcNow.AddDays(-1),
                Latitude: 21.5852,
                Longitude: 105.8073));
        managementService
            .Setup(s => s.UpdateListingAsync(It.IsAny<UpdateListingRequest>(), It.IsAny<CancellationToken>()))
            .Callback<UpdateListingRequest, CancellationToken>((req, _) => capturedRequest = req)
            .ReturnsAsync(ListingManagementOperationResult.Success("room-rejected-1"));

        var strictMediaService = new Mock<IRoomMediaManagementService>(MockBehavior.Strict);
        var vm = new EditListingViewModel(
            managementService.Object,
            Mock.Of<IMediaPickerService>(),
            Mock.Of<INavigationService>(),
            sessionState: null,
            mediaManagementService: strictMediaService.Object)
        {
            NavigationBackHandler = () => Task.CompletedTask,
            ResultPopupHandler = (_, _, _) => Task.CompletedTask
        };

        await vm.LoadListingAsync("room-rejected-1");
        vm.Photos.Add(EditListingPhotoItem.FromLocalPhoto(CreatePhoto("replacement.jpg", false)));

        await vm.SaveListingCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(vm.IsSuccess, Is.True);
            Assert.That(capturedRequest, Is.Not.Null);
            Assert.That(capturedRequest!.NewPhotos, Has.Count.EqualTo(1));
            Assert.That(capturedRequest.NewPhotos[0].FileName, Is.EqualTo("replacement.jpg"));
        });
    }

    [Test]
    public async Task EditListing_ReplacePhotoAtFull12PhotoAnd3PanoramaQuota_UsesPutMultipartDirectly()
    {
        UpdateListingRequest? capturedRequest = null;
        var images = new List<ListingImageModel>();
        for (var i = 0; i < 9; i++)
        {
            images.Add(new ListingImageModel($"std-{i}", $"https://cdn.test/std-{i}.jpg", Is360: false, IsCover: i == 0, DisplayOrder: i));
        }
        for (var i = 0; i < 3; i++)
        {
            images.Add(new ListingImageModel($"pano-{i}", $"https://cdn.test/pano-{i}.jpg", Is360: true, IsCover: false, DisplayOrder: 9 + i));
        }

        var managementService = new Mock<ILandlordListingManagementService>();
        managementService
            .Setup(s => s.GetListingDetailAsync("room-full-12", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LandlordListingDetailModel(
                ListingId: "room-full-12",
                Title: "Full Gallery Room",
                Address: "Z115 Street",
                MonthlyRentVnd: 2_500_000,
                DepositVnd: 2_500_000,
                AreaM2: 26,
                RoomType: "MiniApartment",
                Description: "12 photos total (9 std + 3 pano)",
                Status: "Available",
                ModerationState: "Published",
                IsVerified: false,
                IsPubliclyVisible: true,
                ImageUrls: images.Where(i => !i.Is360).Select(i => i.Url).ToList(),
                CreatedAtUtc: DateTime.UtcNow.AddDays(-2),
                LastUpdatedUtc: DateTime.UtcNow.AddDays(-1),
                Latitude: 21.5852,
                Longitude: 105.8073,
                Images: images));
        managementService
            .Setup(s => s.UpdateListingAsync(It.IsAny<UpdateListingRequest>(), It.IsAny<CancellationToken>()))
            .Callback<UpdateListingRequest, CancellationToken>((req, _) => capturedRequest = req)
            .ReturnsAsync(ListingManagementOperationResult.Success("room-full-12", isPublished: true));

        var strictMediaService = new Mock<IRoomMediaManagementService>(MockBehavior.Strict);
        var vm = new EditListingViewModel(
            managementService.Object,
            Mock.Of<IMediaPickerService>(),
            Mock.Of<INavigationService>(),
            sessionState: null,
            mediaManagementService: strictMediaService.Object)
        {
            NavigationBackHandler = () => Task.CompletedTask,
            ResultPopupHandler = (_, _, _) => Task.CompletedTask
        };

        await vm.LoadListingAsync("room-full-12");

        // Replace 1 standard photo and 1 360° panorama while at 12 total / 3 panorama quota
        vm.RemovePhotoCommand.Execute(vm.Photos.Last());
        vm.RemovePanoramaPhotoCommand.Execute(vm.PanoramaPhotos.Last());
        vm.Photos.Add(EditListingPhotoItem.FromLocalPhoto(CreatePhoto("std-new.jpg", false)));
        vm.PanoramaPhotos.Add(EditListingPhotoItem.FromLocalPhoto(CreatePhoto("pano-new.jpg", true), is360: true));

        await vm.SaveListingCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(vm.IsSuccess, Is.True);
            Assert.That(capturedRequest, Is.Not.Null);
            Assert.That(capturedRequest!.RetainedImageUrls, Has.Count.EqualTo(8));
            Assert.That(capturedRequest.NewPhotos, Has.Count.EqualTo(1));
            Assert.That(capturedRequest.RetainedPanoramaUrls, Has.Count.EqualTo(2));
            Assert.That(capturedRequest.NewPanoramaPhotos, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task EditListing_WhenPutFailsWithNewPhotos_DoesNotMutatePublicGalleryViaGalleryApi()
    {
        var managementService = new Mock<ILandlordListingManagementService>();
        managementService
            .Setup(s => s.GetListingDetailAsync("room-atomic-1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LandlordListingDetailModel(
                ListingId: "room-atomic-1",
                Title: "Public Room",
                Address: "Z115 Street",
                MonthlyRentVnd: 2_500_000,
                DepositVnd: 2_500_000,
                AreaM2: 24,
                RoomType: "MiniApartment",
                Description: "Atomic edit test",
                Status: "Available",
                ModerationState: "Published",
                IsVerified: false,
                IsPubliclyVisible: true,
                ImageUrls:
                [
                    "http://localhost:49966/uploads/room-media/rooms/room-atomic-1/1.jpg",
                    "http://localhost:49966/uploads/room-media/rooms/room-atomic-1/2.jpg",
                    "http://localhost:49966/uploads/room-media/rooms/room-atomic-1/3.jpg"
                ],
                CreatedAtUtc: DateTime.UtcNow.AddDays(-2),
                LastUpdatedUtc: DateTime.UtcNow.AddDays(-1),
                Latitude: 21.5852,
                Longitude: 105.8073));
        managementService
            .Setup(s => s.UpdateListingAsync(It.IsAny<UpdateListingRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ListingManagementOperationResult.Failure("Server error (500). Please try again."));

        // Strict mock guarantees Edit never touches the live Gallery API before PUT commits.
        var strictMediaService = new Mock<IRoomMediaManagementService>(MockBehavior.Strict);
        var vm = new EditListingViewModel(
            managementService.Object,
            Mock.Of<IMediaPickerService>(),
            Mock.Of<INavigationService>(),
            sessionState: null,
            mediaManagementService: strictMediaService.Object)
        {
            NavigationBackHandler = () => Task.CompletedTask,
            ResultPopupHandler = (_, _, _) => Task.CompletedTask
        };

        await vm.LoadListingAsync("room-atomic-1");
        vm.Photos.Add(EditListingPhotoItem.FromLocalPhoto(CreatePhoto("new4.jpg", false)));

        await vm.SaveListingCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(vm.IsSuccess, Is.False);
            Assert.That(vm.HasError, Is.True);
            Assert.That(vm.IsUploadProgressVisible, Is.False);
            Assert.That(vm.UploadProgress, Is.EqualTo(0));
            Assert.That(vm.UploadProgressText, Is.Empty);
        });
    }

    [Test]
    public async Task CreateListing_EditOnlyExtendedFieldAndClearZaloBeforeRetry_SyncsUpdatePatchWithNullZalo()
    {
        var failOnce = true;
        UpdateListingRequest? syncedDraftRequest = null;

        var createService = new Mock<ICreateListingService>();
        createService
            .Setup(s => s.CreateListingAsync(It.IsAny<CreateListingRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateListingResult.Success("draft-ext-1"));

        var mediaService = new Mock<IRoomMediaManagementService>();
        mediaService
            .Setup(s => s.UploadPhotoAsync(
                "draft-ext-1",
                It.IsAny<Stream>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<bool>(),
                It.IsAny<string?>(),
                It.IsAny<CancellationToken>(),
                It.IsAny<string?>()))
            .ReturnsAsync((string _, Stream _, string fileName, string _, bool is360, string? _, CancellationToken _, string? _) =>
            {
                if (fileName == "std3.jpg" && failOnce)
                {
                    failOnce = false;
                    return RoomMediaOperationResult<RoomPhotoModel>.Failure("Transient error");
                }

                return RoomMediaOperationResult<RoomPhotoModel>.Success(new RoomPhotoModel
                {
                    Id = $"id-{fileName}",
                    RoomId = "draft-ext-1",
                    Url = $"http://10.0.2.2:49966/uploads/{fileName}",
                    RawUrl = $"http://localhost:49966/uploads/{fileName}",
                    Is360 = is360
                });
            });

        var managementService = new Mock<ILandlordListingManagementService>();
        managementService
            .Setup(s => s.UpdateListingAsync(It.IsAny<UpdateListingRequest>(), It.IsAny<CancellationToken>()))
            .Callback<UpdateListingRequest, CancellationToken>((req, _) => syncedDraftRequest = req)
            .ReturnsAsync(ListingManagementOperationResult.Success("draft-ext-1"));
        managementService
            .Setup(s => s.PublishListingAsync("draft-ext-1", It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ListingManagementOperationResult.Success("draft-ext-1", isPublished: true));

        var vm = new CreateListingViewModel(
            createService.Object,
            Mock.Of<IMediaPickerService>(),
            sessionService: null,
            mediaManagementService: mediaService.Object,
            listingManagementService: managementService.Object,
            exploreRefreshNotifier: new ExploreRefreshNotifier())
        {
            NavigationBackHandler = () => Task.CompletedTask,
            ResultPopupHandler = (_, _, _) => Task.CompletedTask,
            LocationPickerHandler = _ => Task.FromResult(new ListingLocationPickerResult(
                ListingLocationPickerOutcome.Confirmed,
                new RoomToRentRadar.Models.MapSearch.GeoCoordinate(21.5852, 105.8073))),
            Title = "Extended Draft Room",
            SelectedRoomType = "MiniApartment",
            AreaText = "25",
            Address = "10 Z115 Street",
            PriceText = "2500000",
            DepositText = "2500000",
            Description = "Desc"
        };

        vm.Extended.ContactName = "Nguyen Van A";
        vm.Extended.ContactPhone = "0912345678";
        vm.Extended.ContactZalo = "0912345678";
        vm.Extended.LandlordType = "Owner";
        vm.Extended.ElectricityFee.SelectedOption = vm.Extended.ElectricityFee.AllowedOptions.First(o =>
            o.Code != ListingFeeBillingOptions.NotSpecifiedCode &&
            o.Code != "Free" &&
            o.Code != "IncludedInRent");
        vm.Extended.ElectricityFee.AmountText = "3500";

        FillRequiredExtendedFields(vm.Extended);
        await vm.OpenLocationPickerCommand.ExecuteAsync(null);
        vm.Photos.Add(CreatePhoto("std1.jpg", false));
        vm.Photos.Add(CreatePhoto("std2.jpg", false));
        vm.Photos.Add(CreatePhoto("std3.jpg", false));

        await vm.SubmitListingCommand.ExecuteAsync(null);
        Assert.That(vm.HasFailedUploads, Is.True);

        // User changes ONLY extended fields (clears Zalo and updates electricity fee) without changing core price/title/coords
        vm.Extended.ContactZalo = string.Empty;
        vm.Extended.ElectricityFee.AmountText = "4000";

        await vm.RetryFailedUploadsCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(vm.IsSuccess, Is.True);
            Assert.That(syncedDraftRequest, Is.Not.Null);
            Assert.That(syncedDraftRequest!.ExtendedPayload, Is.Not.Null);
            Assert.That(syncedDraftRequest.ExtendedPayload!.Fields.TryGetValue("contactInformation", out var contactJson), Is.True);
            Assert.That(contactJson, Does.Contain("\"contactZalo\":null"));
            Assert.That(syncedDraftRequest.ExtendedPayload.Fields.TryGetValue("fees", out var feesJson), Is.True);
            Assert.That(feesJson, Does.Contain("4000"));
            Assert.That(syncedDraftRequest.RetainedImageUrls, Does.Contain("http://localhost:49966/uploads/std1.jpg"));
            Assert.That(syncedDraftRequest.RetainedImageUrls, Does.Not.Contain("http://10.0.2.2:49966/uploads/std1.jpg"));
        });
    }

    [Test]
    public async Task CreateListing_RemovedPhotoAfterLostUploadResponse_ReconcilesDraftGalleryAndDeletesOrphanBeforePublish()
    {
        var serverGalleryPhotos = new List<RoomPhotoModel>();
        var deletedIds = new List<string>();
        var loseResponseForStd4 = true;

        var createService = new Mock<ICreateListingService>();
        createService
            .Setup(s => s.CreateListingAsync(It.IsAny<CreateListingRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateListingResult.Success("draft-orphan-1"));

        var mediaService = new Mock<IRoomMediaManagementService>();
        mediaService
            .Setup(s => s.UploadPhotoAsync(
                "draft-orphan-1",
                It.IsAny<Stream>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<bool>(),
                It.IsAny<string?>(),
                It.IsAny<CancellationToken>(),
                It.IsAny<string?>()))
            .ReturnsAsync((string _, Stream _, string fileName, string _, bool is360, string? _, CancellationToken _, string? _) =>
            {
                var saved = new RoomPhotoModel
                {
                    Id = $"srv-{Path.GetFileNameWithoutExtension(fileName)}",
                    RoomId = "draft-orphan-1",
                    Url = $"https://cdn.test/{fileName}",
                    RawUrl = $"https://cdn.test/{fileName}",
                    Is360 = is360
                };
                serverGalleryPhotos.Add(saved);

                if (fileName == "std4.jpg" && loseResponseForStd4)
                {
                    loseResponseForStd4 = false;
                    return RoomMediaOperationResult<RoomPhotoModel>.Failure("Connection dropped after server saved.");
                }

                return RoomMediaOperationResult<RoomPhotoModel>.Success(saved);
            });
        mediaService
            .Setup(s => s.GetManagedGalleryAsync("draft-orphan-1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => RoomMediaOperationResult<RoomGalleryModel>.Success(new RoomGalleryModel
            {
                RoomId = "draft-orphan-1",
                TotalCount = serverGalleryPhotos.Count,
                HasPhotos = serverGalleryPhotos.Count > 0,
                Photos = serverGalleryPhotos.ToList()
            }));
        mediaService
            .Setup(s => s.DeletePhotoAsync("draft-orphan-1", It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback<string, string, CancellationToken>((_, id, _) =>
            {
                deletedIds.Add(id);
                serverGalleryPhotos.RemoveAll(p => p.Id == id);
            })
            .ReturnsAsync(RoomMediaOperationResult.Success());

        var managementService = new Mock<ILandlordListingManagementService>();
        managementService
            .Setup(s => s.PublishListingAsync("draft-orphan-1", It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ListingManagementOperationResult.Success("draft-orphan-1", isPublished: true));

        var vm = new CreateListingViewModel(
            createService.Object,
            Mock.Of<IMediaPickerService>(),
            sessionService: null,
            mediaManagementService: mediaService.Object,
            listingManagementService: managementService.Object,
            exploreRefreshNotifier: new ExploreRefreshNotifier())
        {
            NavigationBackHandler = () => Task.CompletedTask,
            ResultPopupHandler = (_, _, _) => Task.CompletedTask,
            LocationPickerHandler = _ => Task.FromResult(new ListingLocationPickerResult(
                ListingLocationPickerOutcome.Confirmed,
                new RoomToRentRadar.Models.MapSearch.GeoCoordinate(21.5852, 105.8073))),
            Title = "Orphan Reconcile Room",
            SelectedRoomType = "MiniApartment",
            AreaText = "25",
            Address = "10 Z115 Street",
            PriceText = "2500000",
            DepositText = "2500000",
            Description = "Desc"
        };

        FillRequiredExtendedFields(vm.Extended);
        await vm.OpenLocationPickerCommand.ExecuteAsync(null);
        var std1 = CreatePhoto("std1.jpg", false);
        var std2 = CreatePhoto("std2.jpg", false);
        var std3 = CreatePhoto("std3.jpg", false);
        var std4 = CreatePhoto("std4.jpg", false);
        vm.Photos.Add(std1);
        vm.Photos.Add(std2);
        vm.Photos.Add(std3);
        vm.Photos.Add(std4);

        // First attempt: server saves std4, but client loses response (so std4.UploadedPhotoId is null)
        await vm.SubmitListingCommand.ExecuteAsync(null);
        Assert.That(std4.UploadedPhotoId, Is.Null);
        Assert.That(serverGalleryPhotos, Has.Count.EqualTo(4));

        // User removes std4 from form and retries
        vm.RemovePhotoCommand.Execute(std4);
        await vm.RetryFailedUploadsCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(vm.IsSuccess, Is.True);
            Assert.That(deletedIds, Is.EquivalentTo(new[] { "srv-std4" }));
            Assert.That(serverGalleryPhotos, Has.Count.EqualTo(3));
        });
    }

    [Test]
    public async Task CreateListing_DeleteReturns404AfterLostDeleteResponse_TreatsPhotoAsDeletedAndContinuesPublish()
    {
        var failStd4Once = true;
        var deleteAttempts = 0;

        var createService = new Mock<ICreateListingService>();
        createService
            .Setup(s => s.CreateListingAsync(It.IsAny<CreateListingRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateListingResult.Success("draft-404-1"));

        var mediaService = new Mock<IRoomMediaManagementService>();
        mediaService
            .Setup(s => s.UploadPhotoAsync(
                "draft-404-1",
                It.IsAny<Stream>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<bool>(),
                It.IsAny<string?>(),
                It.IsAny<CancellationToken>(),
                It.IsAny<string?>()))
            .ReturnsAsync((string _, Stream _, string fileName, string _, bool is360, string? _, CancellationToken _, string? _) =>
            {
                if (fileName == "std4.jpg" && failStd4Once)
                {
                    failStd4Once = false;
                    return RoomMediaOperationResult<RoomPhotoModel>.Failure("Upload failed");
                }

                return RoomMediaOperationResult<RoomPhotoModel>.Success(new RoomPhotoModel
                {
                    Id = $"photo-{Path.GetFileNameWithoutExtension(fileName)}",
                    RoomId = "draft-404-1",
                    Url = $"https://cdn.test/{fileName}",
                    RawUrl = $"https://cdn.test/{fileName}",
                    Is360 = is360
                });
            });
        mediaService
            .Setup(s => s.DeletePhotoAsync("draft-404-1", "photo-std2", It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            {
                deleteAttempts++;
                return deleteAttempts == 1
                    ? RoomMediaOperationResult.Failure("Connection dropped after server deleted photo.")
                    : RoomMediaOperationResult.NotFound("Room Photo Not Found");
            });

        var managementService = new Mock<ILandlordListingManagementService>();
        managementService
            .Setup(s => s.PublishListingAsync("draft-404-1", It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ListingManagementOperationResult.Success("draft-404-1", isPublished: true));

        var vm = new CreateListingViewModel(
            createService.Object,
            Mock.Of<IMediaPickerService>(),
            sessionService: null,
            mediaManagementService: mediaService.Object,
            listingManagementService: managementService.Object,
            exploreRefreshNotifier: new ExploreRefreshNotifier())
        {
            NavigationBackHandler = () => Task.CompletedTask,
            ResultPopupHandler = (_, _, _) => Task.CompletedTask,
            LocationPickerHandler = _ => Task.FromResult(new ListingLocationPickerResult(
                ListingLocationPickerOutcome.Confirmed,
                new RoomToRentRadar.Models.MapSearch.GeoCoordinate(21.5852, 105.8073))),
            Title = "Delete 404 Room",
            SelectedRoomType = "MiniApartment",
            AreaText = "25",
            Address = "10 Z115 Street",
            PriceText = "2500000",
            DepositText = "2500000",
            Description = "Desc"
        };

        FillRequiredExtendedFields(vm.Extended);
        await vm.OpenLocationPickerCommand.ExecuteAsync(null);
        var std1 = CreatePhoto("std1.jpg", false);
        var std2 = CreatePhoto("std2.jpg", false);
        var std3 = CreatePhoto("std3.jpg", false);
        var std4 = CreatePhoto("std4.jpg", false);
        vm.Photos.Add(std1);
        vm.Photos.Add(std2);
        vm.Photos.Add(std3);
        vm.Photos.Add(std4);

        await vm.SubmitListingCommand.ExecuteAsync(null);
        vm.RemovePhotoCommand.Execute(std2);

        // First retry: DELETE loses response after server deleted photo
        await vm.RetryFailedUploadsCommand.ExecuteAsync(null);
        Assert.That(vm.IsSuccess, Is.False);
        Assert.That(deleteAttempts, Is.EqualTo(1));

        // Second retry: DELETE gets 404 NotFound -> treated as already deleted and publish succeeds!
        await vm.RetryFailedUploadsCommand.ExecuteAsync(null);
        Assert.Multiple(() =>
        {
            Assert.That(deleteAttempts, Is.EqualTo(2));
            Assert.That(vm.IsSuccess, Is.True);
        });
    }

    [Test]
    public async Task CreateListing_ReplaceOrphanedPhotoAt12PhotoQuota_ReconcilesBeforeUploadingReplacement()
    {
        var serverGalleryPhotos = new List<RoomPhotoModel>();
        var loseResponseFor12th = true;

        var createService = new Mock<ICreateListingService>();
        createService
            .Setup(s => s.CreateListingAsync(It.IsAny<CreateListingRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateListingResult.Success("draft-quota-12"));

        var mediaService = new Mock<IRoomMediaManagementService>();
        mediaService
            .Setup(s => s.UploadPhotoAsync(
                "draft-quota-12",
                It.IsAny<Stream>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<bool>(),
                It.IsAny<string?>(),
                It.IsAny<CancellationToken>(),
                It.IsAny<string?>()))
            .ReturnsAsync((string _, Stream _, string fileName, string _, bool is360, string? _, CancellationToken _, string? _) =>
            {
                // Enforce strict 12-photo backend quota on server
                if (serverGalleryPhotos.Count >= ListingFormValidator.MaxPhotosCount)
                {
                    return RoomMediaOperationResult<RoomPhotoModel>.Failure("Maximum 12 photos reached.");
                }

                var saved = new RoomPhotoModel
                {
                    Id = $"srv-{Path.GetFileNameWithoutExtension(fileName)}",
                    RoomId = "draft-quota-12",
                    Url = $"https://cdn.test/{fileName}",
                    RawUrl = $"https://cdn.test/{fileName}",
                    Is360 = is360
                };
                serverGalleryPhotos.Add(saved);

                if (fileName == "std12.jpg" && loseResponseFor12th)
                {
                    loseResponseFor12th = false;
                    return RoomMediaOperationResult<RoomPhotoModel>.Failure("Connection dropped after server saved 12th photo.");
                }

                return RoomMediaOperationResult<RoomPhotoModel>.Success(saved);
            });
        mediaService
            .Setup(s => s.GetManagedGalleryAsync("draft-quota-12", It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => RoomMediaOperationResult<RoomGalleryModel>.Success(new RoomGalleryModel
            {
                RoomId = "draft-quota-12",
                TotalCount = serverGalleryPhotos.Count,
                HasPhotos = serverGalleryPhotos.Count > 0,
                Photos = serverGalleryPhotos.ToList()
            }));
        mediaService
            .Setup(s => s.DeletePhotoAsync("draft-quota-12", It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback<string, string, CancellationToken>((_, id, _) => serverGalleryPhotos.RemoveAll(p => p.Id == id))
            .ReturnsAsync(RoomMediaOperationResult.Success());

        var managementService = new Mock<ILandlordListingManagementService>();
        managementService
            .Setup(s => s.PublishListingAsync("draft-quota-12", It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ListingManagementOperationResult.Success("draft-quota-12", isPublished: true));

        var vm = new CreateListingViewModel(
            createService.Object,
            Mock.Of<IMediaPickerService>(),
            sessionService: null,
            mediaManagementService: mediaService.Object,
            listingManagementService: managementService.Object,
            exploreRefreshNotifier: new ExploreRefreshNotifier())
        {
            NavigationBackHandler = () => Task.CompletedTask,
            ResultPopupHandler = (_, _, _) => Task.CompletedTask,
            LocationPickerHandler = _ => Task.FromResult(new ListingLocationPickerResult(
                ListingLocationPickerOutcome.Confirmed,
                new RoomToRentRadar.Models.MapSearch.GeoCoordinate(21.5852, 105.8073))),
            Title = "Full 12 Quota Orphan Room",
            SelectedRoomType = "MiniApartment",
            AreaText = "25",
            Address = "10 Z115 Street",
            PriceText = "2500000",
            DepositText = "2500000",
            Description = "Desc"
        };

        FillRequiredExtendedFields(vm.Extended);
        await vm.OpenLocationPickerCommand.ExecuteAsync(null);
        for (var i = 1; i <= 12; i++)
        {
            vm.Photos.Add(CreatePhoto($"std{i}.jpg", false));
        }

        // First submit: server stores all 12, but loses response for std12
        await vm.SubmitListingCommand.ExecuteAsync(null);
        Assert.That(serverGalleryPhotos, Has.Count.EqualTo(12));
        Assert.That(vm.HasFailedUploads, Is.True);

        // User removes std12 and adds replacement std13 -> reconcile must delete srv-std12 BEFORE uploading std13!
        vm.RemovePhotoCommand.Execute(vm.Photos.Last());
        vm.Photos.Add(CreatePhoto("std13.jpg", false));

        await vm.RetryFailedUploadsCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(vm.IsSuccess, Is.True);
            Assert.That(serverGalleryPhotos, Has.Count.EqualTo(12));
            Assert.That(serverGalleryPhotos.Any(p => p.Id == "srv-std12"), Is.False);
            Assert.That(serverGalleryPhotos.Any(p => p.Id == "srv-std13"), Is.True);
        });
    }

    [Test]
    public async Task CreateListing_UnconfirmedPutThenRevertToOldPrice_ReloadsDraftAndForcesPutBeforePublish()
    {
        var serverPriceVnd = 2_000_000m;
        var failFirstUploadOnce = true;
        var loseFirstPutResponse = true;
        var putPricesSent = new List<decimal>();
        decimal? publishedPriceVnd = null;

        var createService = new Mock<ICreateListingService>();
        createService
            .Setup(s => s.CreateListingAsync(It.IsAny<CreateListingRequest>(), It.IsAny<CancellationToken>()))
            .Callback<CreateListingRequest, CancellationToken>((req, _) => serverPriceVnd = req.MonthlyRentVnd)
            .ReturnsAsync(CreateListingResult.Success("draft-unconfirmed-put"));

        var mediaService = new Mock<IRoomMediaManagementService>();
        mediaService
            .Setup(s => s.UploadPhotoAsync(
                "draft-unconfirmed-put",
                It.IsAny<Stream>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<bool>(),
                It.IsAny<string?>(),
                It.IsAny<CancellationToken>(),
                It.IsAny<string?>()))
            .ReturnsAsync((string _, Stream _, string fileName, string _, bool is360, string? _, CancellationToken _, string? clientUploadId) =>
            {
                if (fileName == "std3.jpg" && failFirstUploadOnce)
                {
                    failFirstUploadOnce = false;
                    return RoomMediaOperationResult<RoomPhotoModel>.Failure("Transient upload error");
                }

                return RoomMediaOperationResult<RoomPhotoModel>.Success(new RoomPhotoModel
                {
                    Id = $"srv-{fileName}",
                    RoomId = "draft-unconfirmed-put",
                    Url = $"https://cdn.test/{fileName}",
                    RawUrl = $"https://cdn.test/{fileName}",
                    Is360 = is360,
                    ClientUploadId = clientUploadId
                });
            });

        var managementService = new Mock<ILandlordListingManagementService>();
        managementService
            .Setup(s => s.GetListingDetailAsync("draft-unconfirmed-put", It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new LandlordListingDetailModel(
                ListingId: "draft-unconfirmed-put",
                Title: "Revert Price Room",
                Address: "10 Z115 Street",
                MonthlyRentVnd: serverPriceVnd,
                DepositVnd: 2_000_000,
                AreaM2: 25,
                RoomType: "MiniApartment",
                Description: "Desc",
                Status: "Draft",
                ModerationState: "PendingReview",
                IsVerified: false,
                IsPubliclyVisible: false,
                ImageUrls: ["https://cdn.test/std1.jpg", "https://cdn.test/std2.jpg", "https://cdn.test/std3.jpg"],
                CreatedAtUtc: DateTime.UtcNow,
                LastUpdatedUtc: DateTime.UtcNow,
                Latitude: 21.5852,
                Longitude: 105.8073));
        managementService
            .Setup(s => s.UpdateListingAsync(It.IsAny<UpdateListingRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((UpdateListingRequest req, CancellationToken _) =>
            {
                putPricesSent.Add(req.MonthlyRentVnd);
                serverPriceVnd = req.MonthlyRentVnd;
                if (loseFirstPutResponse)
                {
                    loseFirstPutResponse = false;
                    return ListingManagementOperationResult.Failure("Connection dropped after server saved PUT.");
                }

                return ListingManagementOperationResult.Success("draft-unconfirmed-put");
            });
        managementService
            .Setup(s => s.PublishListingAsync("draft-unconfirmed-put", It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Callback(() => publishedPriceVnd = serverPriceVnd)
            .ReturnsAsync(ListingManagementOperationResult.Success("draft-unconfirmed-put", isPublished: true));

        var vm = new CreateListingViewModel(
            createService.Object,
            Mock.Of<IMediaPickerService>(),
            sessionService: null,
            mediaManagementService: mediaService.Object,
            listingManagementService: managementService.Object,
            exploreRefreshNotifier: new ExploreRefreshNotifier())
        {
            NavigationBackHandler = () => Task.CompletedTask,
            ResultPopupHandler = (_, _, _) => Task.CompletedTask,
            LocationPickerHandler = _ => Task.FromResult(new ListingLocationPickerResult(
                ListingLocationPickerOutcome.Confirmed,
                new RoomToRentRadar.Models.MapSearch.GeoCoordinate(21.5852, 105.8073))),
            Title = "Revert Price Room",
            SelectedRoomType = "MiniApartment",
            AreaText = "25",
            Address = "10 Z115 Street",
            PriceText = "2000000",
            DepositText = "2000000",
            Description = "Desc"
        };

        FillRequiredExtendedFields(vm.Extended);
        await vm.OpenLocationPickerCommand.ExecuteAsync(null);
        vm.Photos.Add(CreatePhoto("std1.jpg", false));
        vm.Photos.Add(CreatePhoto("std2.jpg", false));
        vm.Photos.Add(CreatePhoto("std3.jpg", false));

        // 1. Draft created with 2,000,000; std3 upload fails
        await vm.SubmitListingCommand.ExecuteAsync(null);
        Assert.That(vm.HasFailedUploads, Is.True);

        // 2. User edits price to 2,800,000 and retries -> std3 succeeds, PUT saves 2,800,000 on server, client loses PUT response
        vm.PriceText = "2800000";
        await vm.RetryFailedUploadsCommand.ExecuteAsync(null);
        Assert.That(vm.IsSuccess, Is.False);
        Assert.That(serverPriceVnd, Is.EqualTo(2_800_000m));

        // 3. User reverts price back to 2,000,000 (matching original draft snapshot) and retries
        vm.PriceText = "2000000";
        await vm.SubmitListingCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(vm.IsSuccess, Is.True);
            Assert.That(putPricesSent, Is.EqualTo(new[] { 2_800_000m, 2_000_000m }));
            Assert.That(publishedPriceVnd, Is.EqualTo(2_000_000m));
        });
        managementService.Verify(s => s.GetListingDetailAsync("draft-unconfirmed-put", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task CreateListing_TwoLostUploadResponsesRemoveOnlyA_DeletesAAndPreservesBServerId()
    {
        var serverGalleryPhotos = new List<RoomPhotoModel>();
        var deletedIds = new List<string>();
        var lostOnceKeys = new HashSet<string>(StringComparer.Ordinal);
        var bReadAttempts = 0;

        var createService = new Mock<ICreateListingService>();
        createService
            .Setup(s => s.CreateListingAsync(It.IsAny<CreateListingRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateListingResult.Success("draft-lost-ab"));

        var mediaService = new Mock<IRoomMediaManagementService>();
        mediaService
            .Setup(s => s.UploadPhotoAsync(
                "draft-lost-ab",
                It.IsAny<Stream>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<bool>(),
                It.IsAny<string?>(),
                It.IsAny<CancellationToken>(),
                It.IsAny<string?>()))
            .ReturnsAsync((string _, Stream _, string fileName, string _, bool is360, string? _, CancellationToken _, string? clientUploadId) =>
            {
                var saved = new RoomPhotoModel
                {
                    Id = $"srv-{Path.GetFileNameWithoutExtension(fileName)}",
                    RoomId = "draft-lost-ab",
                    Url = $"https://cdn.test/{fileName}",
                    RawUrl = $"https://cdn.test/{fileName}",
                    Is360 = is360,
                    ClientUploadId = clientUploadId
                };
                serverGalleryPhotos.Add(saved);

                if ((fileName == "photoA.jpg" || fileName == "photoB.jpg") && lostOnceKeys.Add(fileName))
                {
                    return RoomMediaOperationResult<RoomPhotoModel>.Failure("Lost response after server saved.");
                }

                return RoomMediaOperationResult<RoomPhotoModel>.Success(saved);
            });
        mediaService
            .Setup(s => s.GetManagedGalleryAsync("draft-lost-ab", It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => RoomMediaOperationResult<RoomGalleryModel>.Success(new RoomGalleryModel
            {
                RoomId = "draft-lost-ab",
                TotalCount = serverGalleryPhotos.Count,
                HasPhotos = serverGalleryPhotos.Count > 0,
                Photos = serverGalleryPhotos.ToList()
            }));
        mediaService
            .Setup(s => s.DeletePhotoAsync("draft-lost-ab", It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback<string, string, CancellationToken>((_, id, _) =>
            {
                deletedIds.Add(id);
                serverGalleryPhotos.RemoveAll(p => p.Id == id);
            })
            .ReturnsAsync(RoomMediaOperationResult.Success());

        var managementService = new Mock<ILandlordListingManagementService>();
        managementService
            .Setup(s => s.PublishListingAsync("draft-lost-ab", It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ListingManagementOperationResult.Success("draft-lost-ab", isPublished: true));

        var vm = new CreateListingViewModel(
            createService.Object,
            Mock.Of<IMediaPickerService>(),
            sessionService: null,
            mediaManagementService: mediaService.Object,
            listingManagementService: managementService.Object,
            exploreRefreshNotifier: new ExploreRefreshNotifier())
        {
            NavigationBackHandler = () => Task.CompletedTask,
            ResultPopupHandler = (_, _, _) => Task.CompletedTask,
            LocationPickerHandler = _ => Task.FromResult(new ListingLocationPickerResult(
                ListingLocationPickerOutcome.Confirmed,
                new RoomToRentRadar.Models.MapSearch.GeoCoordinate(21.5852, 105.8073))),
            Title = "Lost Two Responses Room",
            SelectedRoomType = "MiniApartment",
            AreaText = "25",
            Address = "10 Z115 Street",
            PriceText = "2500000",
            DepositText = "2500000",
            Description = "Desc"
        };

        FillRequiredExtendedFields(vm.Extended);
        await vm.OpenLocationPickerCommand.ExecuteAsync(null);
        var photoA = CreatePhoto("photoA.jpg", false);
        var photoB = new ListingPhotoItem
        {
            FilePath = "C:\\temp\\photoB.jpg",
            FileName = "photoB.jpg",
            FileSizeBytes = 4096,
            ContentType = "image/jpeg",
            StreamOpener = () =>
            {
                bReadAttempts++;
                if (bReadAttempts > 1)
                {
                    throw new FileNotFoundException("Cache file for photoB was evicted.");
                }

                return Task.FromResult<Stream>(new MemoryStream([0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10]));
            }
        };
        var photoC = CreatePhoto("photoC.jpg", false);
        var photoD = CreatePhoto("photoD.jpg", false);

        vm.Photos.Add(photoA);
        vm.Photos.Add(photoB);
        vm.Photos.Add(photoC);
        vm.Photos.Add(photoD);

        // First submit: server stores A, B, C, D, but client loses responses for both A and B
        await vm.SubmitListingCommand.ExecuteAsync(null);
        Assert.That(vm.HasFailedUploads, Is.True);
        Assert.That(photoA.UploadedPhotoId, Is.Null);
        Assert.That(photoB.UploadedPhotoId, Is.Null);
        Assert.That(serverGalleryPhotos, Has.Count.EqualTo(4));

        // User removes ONLY A, keeps B (whose local cache file is now unreadable!), C, D, and retries
        vm.RemovePhotoCommand.Execute(photoA);
        await vm.RetryFailedUploadsCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(vm.IsSuccess, Is.True);
            Assert.That(deletedIds, Is.EquivalentTo(new[] { "srv-photoA" }));
            Assert.That(serverGalleryPhotos.Select(p => p.Id), Is.EquivalentTo(new[] { "srv-photoB", "srv-photoC", "srv-photoD" }));
            Assert.That(bReadAttempts, Is.EqualTo(1), "Kept photo B should be hydrated by clientUploadId without re-reading or re-uploading.");
        });
    }

    [Test]
    public async Task CreateListing_PublishTwoListingsConsecutivelyOnSameViewModel_UploadsPhotosForSecondListing()
    {
        var draftCounter = 0;
        var uploadedByRoom = new Dictionary<string, List<string>>(StringComparer.Ordinal);

        var createService = new Mock<ICreateListingService>();
        createService
            .Setup(s => s.CreateListingAsync(It.IsAny<CreateListingRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => CreateListingResult.Success($"draft-seq-{++draftCounter}"));

        var mediaService = new Mock<IRoomMediaManagementService>();
        mediaService
            .Setup(s => s.UploadPhotoAsync(
                It.IsAny<string>(),
                It.IsAny<Stream>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<bool>(),
                It.IsAny<string?>(),
                It.IsAny<CancellationToken>(),
                It.IsAny<string?>()))
            .ReturnsAsync((string roomId, Stream _, string fileName, string _, bool is360, string? _, CancellationToken _, string? clientUploadId) =>
            {
                if (!uploadedByRoom.TryGetValue(roomId, out var list))
                {
                    list = [];
                    uploadedByRoom[roomId] = list;
                }

                list.Add(fileName);
                return RoomMediaOperationResult<RoomPhotoModel>.Success(new RoomPhotoModel
                {
                    Id = $"{roomId}-{fileName}",
                    RoomId = roomId,
                    Url = $"https://cdn.test/{roomId}/{fileName}",
                    RawUrl = $"https://cdn.test/{roomId}/{fileName}",
                    Is360 = is360,
                    ClientUploadId = clientUploadId
                });
            });

        var managementService = new Mock<ILandlordListingManagementService>();
        managementService
            .Setup(s => s.PublishListingAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string roomId, string? _, CancellationToken _) =>
                ListingManagementOperationResult.Success(roomId, isPublished: true));

        var vm = new CreateListingViewModel(
            createService.Object,
            Mock.Of<IMediaPickerService>(),
            sessionService: null,
            mediaManagementService: mediaService.Object,
            listingManagementService: managementService.Object,
            exploreRefreshNotifier: new ExploreRefreshNotifier())
        {
            NavigationBackHandler = () => Task.CompletedTask,
            ResultPopupHandler = (_, _, _) => Task.CompletedTask,
            LocationPickerHandler = _ => Task.FromResult(new ListingLocationPickerResult(
                ListingLocationPickerOutcome.Confirmed,
                new RoomToRentRadar.Models.MapSearch.GeoCoordinate(21.5852, 105.8073))),
            Title = "First Listing",
            SelectedRoomType = "MiniApartment",
            AreaText = "25",
            Address = "10 Z115 Street",
            PriceText = "2500000",
            DepositText = "2500000",
            Description = "Desc"
        };

        FillRequiredExtendedFields(vm.Extended);
        await vm.OpenLocationPickerCommand.ExecuteAsync(null);
        vm.Photos.Add(CreatePhoto("std1.jpg", false));
        vm.Photos.Add(CreatePhoto("std2.jpg", false));
        vm.Photos.Add(CreatePhoto("std3.jpg", false));

        // Publish listing #1
        await vm.SubmitListingCommand.ExecuteAsync(null);
        Assert.That(vm.IsSuccess, Is.True);
        Assert.That(uploadedByRoom["draft-seq-1"], Has.Count.EqualTo(3));

        // Reopen same ViewModel (Shell singleton/cached page) and publish listing #2 keeping the same photo items
        vm.Title = "Second Listing";
        await vm.SubmitListingCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(vm.IsSuccess, Is.True);
            Assert.That(draftCounter, Is.EqualTo(2));
            Assert.That(uploadedByRoom.ContainsKey("draft-seq-2"), Is.True);
            Assert.That(uploadedByRoom["draft-seq-2"], Has.Count.EqualTo(3));
        });
    }

    [Test]
    public async Task CreateListing_UnconfirmedPublishThenReplaceOneOfThreePhotos_UsesAtomicPutInsteadOfDelete()
    {
        var publishCalls = 0;
        var isServerPublished = false;
        UpdateListingRequest? atomicPutRequest = null;

        var createService = new Mock<ICreateListingService>();
        createService
            .Setup(s => s.CreateListingAsync(It.IsAny<CreateListingRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateListingResult.Success("room-sync-fail-1"));

        var mediaService = new Mock<IRoomMediaManagementService>();
        mediaService
            .Setup(s => s.UploadPhotoAsync(
                "room-sync-fail-1",
                It.IsAny<Stream>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<bool>(),
                It.IsAny<string?>(),
                It.IsAny<CancellationToken>(),
                It.IsAny<string?>()))
            .ReturnsAsync((string _, Stream _, string fileName, string _, bool is360, string? _, CancellationToken _, string? clientUploadId) =>
                RoomMediaOperationResult<RoomPhotoModel>.Success(new RoomPhotoModel
                {
                    Id = $"srv-{Path.GetFileNameWithoutExtension(fileName)}",
                    RoomId = "room-sync-fail-1",
                    Url = $"https://cdn.test/{fileName}",
                    RawUrl = $"https://cdn.test/{fileName}",
                    Is360 = is360,
                    ClientUploadId = clientUploadId
                }));
        mediaService
            .Setup(s => s.DeletePhotoAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(RoomMediaOperationResult.Failure("Published listings must keep at least 3 standard photos."));

        var managementService = new Mock<ILandlordListingManagementService>();
        managementService
            .Setup(s => s.GetListingDetailAsync("room-sync-fail-1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new LandlordListingDetailModel(
                ListingId: "room-sync-fail-1",
                Title: "Published Sync Retry Room",
                Address: "10 Z115 Street",
                MonthlyRentVnd: 2_500_000,
                DepositVnd: 2_500_000,
                AreaM2: 25,
                RoomType: "MiniApartment",
                Description: "Desc",
                Status: isServerPublished ? "Available" : "Draft",
                ModerationState: isServerPublished ? "Published" : "PendingReview",
                IsVerified: false,
                IsPubliclyVisible: isServerPublished,
                ImageUrls: ["https://cdn.test/std1.jpg", "https://cdn.test/std2.jpg", "https://cdn.test/std3.jpg"],
                CreatedAtUtc: DateTime.UtcNow,
                LastUpdatedUtc: DateTime.UtcNow,
                Latitude: 21.5852,
                Longitude: 105.8073));
        managementService
            .Setup(s => s.UpdateListingAsync(It.IsAny<UpdateListingRequest>(), It.IsAny<CancellationToken>()))
            .Callback<UpdateListingRequest, CancellationToken>((req, _) => atomicPutRequest = req)
            .ReturnsAsync(ListingManagementOperationResult.Success(
                "room-sync-fail-1",
                isPublished: true,
                coverImageId: "srv-std1",
                images:
                [
                    new ListingImageModel("srv-std1", "https://cdn.test/std1.jpg", false, true, 0),
                    new ListingImageModel("srv-std2", "https://cdn.test/std2.jpg", false, false, 1),
                    new ListingImageModel("srv-std4", "https://cdn.test/std4.jpg", false, false, 2)
                ]));
        managementService
            .Setup(s => s.PublishListingAsync("room-sync-fail-1", It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            {
                publishCalls++;
                isServerPublished = true;
                if (publishCalls == 1)
                {
                    return ListingManagementOperationResult.Failure(
                        "Listing state was saved, but Explore, Search, and Map synchronization could not be confirmed.");
                }

                return ListingManagementOperationResult.Success("room-sync-fail-1", isPublished: true);
            });

        var vm = new CreateListingViewModel(
            createService.Object,
            Mock.Of<IMediaPickerService>(),
            sessionService: null,
            mediaManagementService: mediaService.Object,
            listingManagementService: managementService.Object,
            exploreRefreshNotifier: new ExploreRefreshNotifier())
        {
            NavigationBackHandler = () => Task.CompletedTask,
            ResultPopupHandler = (_, _, _) => Task.CompletedTask,
            LocationPickerHandler = _ => Task.FromResult(new ListingLocationPickerResult(
                ListingLocationPickerOutcome.Confirmed,
                new RoomToRentRadar.Models.MapSearch.GeoCoordinate(21.5852, 105.8073))),
            Title = "Published Sync Retry Room",
            SelectedRoomType = "MiniApartment",
            AreaText = "25",
            Address = "10 Z115 Street",
            PriceText = "2500000",
            DepositText = "2500000",
            Description = "Desc"
        };

        FillRequiredExtendedFields(vm.Extended);
        await vm.OpenLocationPickerCommand.ExecuteAsync(null);
        var std1 = CreatePhoto("std1.jpg", false);
        var std2 = CreatePhoto("std2.jpg", false);
        var std3 = CreatePhoto("std3.jpg", false);
        vm.Photos.Add(std1);
        vm.Photos.Add(std2);
        vm.Photos.Add(std3);

        // 1. Publish saves Published state on server, but Explore sync fails
        await vm.SubmitListingCommand.ExecuteAsync(null);
        Assert.That(vm.IsSuccess, Is.False);
        Assert.That(isServerPublished, Is.True);

        // 2. User replaces 1 of the 3 standard photos (removes std3, adds std4) and retries
        vm.RemovePhotoCommand.Execute(std3);
        vm.Photos.Add(CreatePhoto("std4.jpg", false));

        await vm.SubmitListingCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(vm.IsSuccess, Is.True);
            Assert.That(atomicPutRequest, Is.Not.Null);
            Assert.That(atomicPutRequest!.RetainedImageUrls, Is.EquivalentTo(new[] { "https://cdn.test/std1.jpg", "https://cdn.test/std2.jpg" }));
            Assert.That(atomicPutRequest.NewPhotos.Select(p => p.FileName), Is.EquivalentTo(new[] { "std4.jpg" }));
            Assert.That(publishCalls, Is.EqualTo(2));
        });
        mediaService.Verify(s => s.DeletePhotoAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task CreateListing_UnconfirmedPublishThenReplaceCoverWithNewPhoto_SendsZeroBasedNewPhotoCoverIndex()
    {
        UpdateListingRequest? atomicPutRequest = null;
        var publishCalls = 0;

        var createService = new Mock<ICreateListingService>();
        createService
            .Setup(s => s.CreateListingAsync(It.IsAny<CreateListingRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateListingResult.Success("room-cover-retry-1"));

        var mediaService = new Mock<IRoomMediaManagementService>();
        mediaService
            .Setup(s => s.UploadPhotoAsync(
                "room-cover-retry-1",
                It.IsAny<Stream>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<bool>(),
                It.IsAny<string?>(),
                It.IsAny<CancellationToken>(),
                It.IsAny<string?>()))
            .ReturnsAsync((string _, Stream _, string fileName, string _, bool is360, string? _, CancellationToken _, string? _) =>
                RoomMediaOperationResult<RoomPhotoModel>.Success(new RoomPhotoModel
                {
                    Id = $"srv-{Path.GetFileNameWithoutExtension(fileName)}",
                    RoomId = "room-cover-retry-1",
                    Url = $"https://cdn.test/{fileName}",
                    RawUrl = $"https://cdn.test/{fileName}",
                    Is360 = is360
                }));

        var managementService = new Mock<ILandlordListingManagementService>();
        managementService
            .Setup(s => s.GetListingDetailAsync("room-cover-retry-1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LandlordListingDetailModel(
                ListingId: "room-cover-retry-1",
                Title: "Published Cover Retry Room",
                Address: "10 Z115 Street",
                MonthlyRentVnd: 2_500_000,
                DepositVnd: 2_500_000,
                AreaM2: 25,
                RoomType: "MiniApartment",
                Description: "Desc",
                Status: "Available",
                ModerationState: "Published",
                IsVerified: false,
                IsPubliclyVisible: true,
                ImageUrls: ["https://cdn.test/std1.jpg", "https://cdn.test/std2.jpg", "https://cdn.test/std3.jpg"],
                CreatedAtUtc: DateTime.UtcNow,
                LastUpdatedUtc: DateTime.UtcNow,
                Latitude: 21.5852,
                Longitude: 105.8073));
        managementService
            .Setup(s => s.UpdateListingAsync(It.IsAny<UpdateListingRequest>(), It.IsAny<CancellationToken>()))
            .Callback<UpdateListingRequest, CancellationToken>((req, _) => atomicPutRequest = req)
            .ReturnsAsync(ListingManagementOperationResult.Success(
                "room-cover-retry-1",
                ["https://cdn.test/std1.jpg", "https://cdn.test/std2.jpg", "https://cdn.test/std4.jpg"],
                isPublished: true,
                coverImageId: "srv-std4"));
        managementService
            .Setup(s => s.PublishListingAsync("room-cover-retry-1", It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            {
                publishCalls++;
                return publishCalls == 1
                    ? ListingManagementOperationResult.Failure("Explore sync timed out.")
                    : ListingManagementOperationResult.Success("room-cover-retry-1", isPublished: true, coverImageId: "srv-std4");
            });

        var vm = new CreateListingViewModel(
            createService.Object,
            Mock.Of<IMediaPickerService>(),
            sessionService: null,
            mediaManagementService: mediaService.Object,
            listingManagementService: managementService.Object,
            exploreRefreshNotifier: new ExploreRefreshNotifier())
        {
            NavigationBackHandler = () => Task.CompletedTask,
            ResultPopupHandler = (_, _, _) => Task.CompletedTask,
            LocationPickerHandler = _ => Task.FromResult(new ListingLocationPickerResult(
                ListingLocationPickerOutcome.Confirmed,
                new RoomToRentRadar.Models.MapSearch.GeoCoordinate(21.5852, 105.8073))),
            Title = "Published Cover Retry Room",
            SelectedRoomType = "MiniApartment",
            AreaText = "25",
            Address = "10 Z115 Street",
            PriceText = "2500000",
            DepositText = "2500000",
            Description = "Desc"
        };

        FillRequiredExtendedFields(vm.Extended);
        await vm.OpenLocationPickerCommand.ExecuteAsync(null);
        var std1 = CreatePhoto("std1.jpg", false);
        var std2 = CreatePhoto("std2.jpg", false);
        var std3 = CreatePhoto("std3.jpg", false);
        vm.Photos.Add(std1);
        vm.Photos.Add(std2);
        vm.Photos.Add(std3);

        await vm.SubmitListingCommand.ExecuteAsync(null);
        Assert.That(vm.IsSuccess, Is.False);

        // Replace std3 with a brand-new photo std4 and select std4 as Cover (2 retained + 1 new => newIndex = 0)
        vm.RemovePhotoCommand.Execute(std3);
        var std4 = CreatePhoto("std4.jpg", false);
        vm.Photos.Add(std4);
        vm.SelectCoverPhotoCommand.Execute(std4);

        await vm.SubmitListingCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(vm.IsSuccess, Is.True);
            Assert.That(atomicPutRequest, Is.Not.Null);
            Assert.That(atomicPutRequest!.RetainedImageUrls, Has.Count.EqualTo(2));
            Assert.That(atomicPutRequest.NewPhotos, Has.Count.EqualTo(1));
            Assert.That(atomicPutRequest.CoverImageId, Is.Null);
            Assert.That(atomicPutRequest.CoverPhotoIndex, Is.EqualTo(0));
        });
    }

    [Test]
    public async Task CreateListing_StagedDraftOrPublishReturnsValidationFields_MapsFieldErrorsAndJumpsToEarliestStep()
    {
        var scrollCalls = 0;
        var createCalls = 0;

        var createService = new Mock<ICreateListingService>();
        createService
            .Setup(s => s.CreateListingAsync(It.IsAny<CreateListingRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            {
                createCalls++;
                return createCalls == 1
                    ? CreateListingResult.Failure("Please review the listing information and try again.") with
                    {
                        ValidationErrorFields = ["washingMachineType"]
                    }
                    : CreateListingResult.Success("draft-staged-err-1");
            });

        var mediaService = new Mock<IRoomMediaManagementService>();
        mediaService
            .Setup(s => s.UploadPhotoAsync(
                "draft-staged-err-1",
                It.IsAny<Stream>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<bool>(),
                It.IsAny<string?>(),
                It.IsAny<CancellationToken>(),
                It.IsAny<string?>()))
            .ReturnsAsync((string _, Stream _, string fileName, string _, bool is360, string? _, CancellationToken _, string? _) =>
                RoomMediaOperationResult<RoomPhotoModel>.Success(new RoomPhotoModel
                {
                    Id = $"srv-{Path.GetFileNameWithoutExtension(fileName)}",
                    RoomId = "draft-staged-err-1",
                    Url = $"https://cdn.test/{fileName}",
                    RawUrl = $"https://cdn.test/{fileName}",
                    Is360 = is360
                }));

        var managementService = new Mock<ILandlordListingManagementService>();
        managementService
            .Setup(s => s.PublishListingAsync("draft-staged-err-1", It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ListingManagementOperationResult.Failure(
                "Please review the listing fields before publishing and try again.",
                validationErrorFields: ["coverImageId"]));

        var vm = new CreateListingViewModel(
            createService.Object,
            Mock.Of<IMediaPickerService>(),
            sessionService: null,
            mediaManagementService: mediaService.Object,
            listingManagementService: managementService.Object)
        {
            NavigationBackHandler = () => Task.CompletedTask,
            ResultPopupHandler = (_, _, _) => Task.CompletedTask,
            ScrollToValidationErrorHandler = () => scrollCalls++,
            LocationPickerHandler = _ => Task.FromResult(new ListingLocationPickerResult(
                ListingLocationPickerOutcome.Confirmed,
                new RoomToRentRadar.Models.MapSearch.GeoCoordinate(21.5852, 105.8073))),
            Title = "Staged Validation Room",
            SelectedRoomType = "MiniApartment",
            AreaText = "25",
            Address = "10 Z115 Street",
            PriceText = "2500000",
            DepositText = "2500000",
            Description = "Desc"
        };

        FillRequiredExtendedFields(vm.Extended);
        await vm.OpenLocationPickerCommand.ExecuteAsync(null);
        vm.Photos.Add(CreatePhoto("std1.jpg", false));
        vm.Photos.Add(CreatePhoto("std2.jpg", false));
        vm.Photos.Add(CreatePhoto("std3.jpg", false));
        vm.Extended.CurrentStep = 4;

        // 1. Draft create returns 400 on Step 3 facility field -> jumps to Step 3 and scrolls
        await vm.SubmitListingCommand.ExecuteAsync(null);
        Assert.Multiple(() =>
        {
            Assert.That(vm.HasError, Is.True);
            Assert.That(vm.Extended.WashingMachineError, Is.Not.Null);
            Assert.That(vm.Extended.CurrentStep, Is.EqualTo(3));
            Assert.That(scrollCalls, Is.EqualTo(1));
        });

        // 2. Retry succeeds draft + upload, then Publish returns 400 on coverImageId -> highlights PhotosError on Step 4
        vm.Extended.CurrentStep = 1;
        await vm.SubmitListingCommand.ExecuteAsync(null);
        Assert.Multiple(() =>
        {
            Assert.That(vm.HasError, Is.True);
            Assert.That(vm.PhotosError, Is.Not.Null);
            Assert.That(vm.Extended.CurrentStep, Is.EqualTo(4));
            Assert.That(scrollCalls, Is.EqualTo(2));
        });
    }

    [Test]
    public async Task CreateListing_DraftCreateTransientFailureAndRetry_ReusesSameIdempotencyKeyAndRotatesAfterSuccess()
    {
        var observedKeys = new List<string?>();
        var createCalls = 0;

        var createService = new Mock<ICreateListingService>();
        createService
            .Setup(s => s.CreateListingAsync(It.IsAny<CreateListingRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((CreateListingRequest req, CancellationToken _) =>
            {
                observedKeys.Add(req.IdempotencyKey);
                createCalls++;
                return createCalls == 1
                    ? CreateListingResult.Failure("Connection timed out.")
                    : CreateListingResult.Success($"draft-idem-{createCalls}");
            });

        var mediaService = new Mock<IRoomMediaManagementService>();
        mediaService
            .Setup(s => s.UploadPhotoAsync(
                It.IsAny<string>(),
                It.IsAny<Stream>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<bool>(),
                It.IsAny<string?>(),
                It.IsAny<CancellationToken>(),
                It.IsAny<string?>()))
            .ReturnsAsync((string roomId, Stream _, string fileName, string _, bool is360, string? _, CancellationToken _, string? _) =>
                RoomMediaOperationResult<RoomPhotoModel>.Success(new RoomPhotoModel
                {
                    Id = $"srv-{roomId}-{Path.GetFileNameWithoutExtension(fileName)}",
                    RoomId = roomId,
                    Url = $"https://cdn.test/{roomId}/{fileName}",
                    RawUrl = $"https://cdn.test/{roomId}/{fileName}",
                    Is360 = is360
                }));

        var managementService = new Mock<ILandlordListingManagementService>();
        managementService
            .Setup(s => s.UpdateListingAsync(It.IsAny<UpdateListingRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((UpdateListingRequest req, CancellationToken _) =>
                ListingManagementOperationResult.Success(req.ListingId));
        managementService
            .Setup(s => s.PublishListingAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string id, string? cover, CancellationToken _) =>
                ListingManagementOperationResult.Success(id, isPublished: true, coverImageId: cover));

        var vm = new CreateListingViewModel(
            createService.Object,
            Mock.Of<IMediaPickerService>(),
            sessionService: null,
            mediaManagementService: mediaService.Object,
            listingManagementService: managementService.Object)
        {
            NavigationBackHandler = () => Task.CompletedTask,
            ResultPopupHandler = (_, _, _) => Task.CompletedTask,
            LocationPickerHandler = _ => Task.FromResult(new ListingLocationPickerResult(
                ListingLocationPickerOutcome.Confirmed,
                new RoomToRentRadar.Models.MapSearch.GeoCoordinate(21.5852, 105.8073))),
            Title = "Idempotency Retry Room",
            SelectedRoomType = "MiniApartment",
            AreaText = "25",
            Address = "10 Z115 Street",
            PriceText = "2500000",
            DepositText = "2500000",
            Description = "Desc"
        };

        FillRequiredExtendedFields(vm.Extended);
        await vm.OpenLocationPickerCommand.ExecuteAsync(null);
        vm.Photos.Add(CreatePhoto("std1.jpg", false));
        vm.Photos.Add(CreatePhoto("std2.jpg", false));
        vm.Photos.Add(CreatePhoto("std3.jpg", false));

        // 1. First draft POST fails with timeout
        await vm.SubmitListingCommand.ExecuteAsync(null);
        Assert.That(vm.IsSuccess, Is.False);

        // 2. Retry uses the exact same IdempotencyKey and succeeds
        await vm.SubmitListingCommand.ExecuteAsync(null);
        Assert.That(vm.IsSuccess, Is.True);

        // 3. Starting a new listing on the same ViewModel rotates to a brand-new IdempotencyKey
        await vm.SubmitListingCommand.ExecuteAsync(null);
        Assert.Multiple(() =>
        {
            Assert.That(observedKeys, Has.Count.EqualTo(3));
            Assert.That(observedKeys[0], Is.Not.Null.And.Not.Empty);
            Assert.That(observedKeys[1], Is.EqualTo(observedKeys[0]));
            Assert.That(observedKeys[2], Is.Not.Null.And.Not.EqualTo(observedKeys[0]));
        });
    }

    [Test]
    public async Task CreateListing_DraftSavedOnServerButTimedOut_UserEditsPricePhoneAndClearsZalo_RetrySyncsNewDataAndPublishesOnlyOneDraft()
    {
        // Simulate server state with idempotent draft creation:
        // Attempt 1 saves the draft with old price/phone/Zalo, then loses response on the network.
        // Attempt 2 replays the same Idempotency-Key; backend returns the existing draft WITHOUT overwriting it.
        var draftsByKey = new Dictionary<string, string>(StringComparer.Ordinal);
        decimal serverPrice = 0m;
        string serverPhone = string.Empty;
        string? serverZalo = null;
        decimal publishedPrice = 0m;
        string publishedPhone = string.Empty;
        string? publishedZalo = "not-published";
        var putCount = 0;

        var createService = new Mock<ICreateListingService>();
        createService
            .Setup(s => s.CreateListingAsync(It.IsAny<CreateListingRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((CreateListingRequest req, CancellationToken _) =>
            {
                var key = req.IdempotencyKey ?? Guid.NewGuid().ToString("N");
                if (!draftsByKey.TryGetValue(key, out var existingId))
                {
                    existingId = $"draft-single-{draftsByKey.Count + 1}";
                    draftsByKey[key] = existingId;
                    serverPrice = req.MonthlyRentVnd;
                    if (req.ExtendedPayload?.Fields.TryGetValue("contactInformation", out var contactJson) == true)
                    {
                        using var doc = System.Text.Json.JsonDocument.Parse(contactJson);
                        serverPhone = doc.RootElement.GetProperty("contactPhone").GetString() ?? string.Empty;
                        serverZalo = doc.RootElement.TryGetProperty("contactZalo", out var z) ? z.GetString() : null;
                    }

                    // Drop response after server persisted the draft
                    return CreateListingResult.Failure("Connection timed out after server created draft.");
                }

                // Idempotent replay: returns the earlier draft ID without mutating stored server fields
                return CreateListingResult.Success(existingId);
            });

        var mediaService = new Mock<IRoomMediaManagementService>();
        mediaService
            .Setup(s => s.UploadPhotoAsync(
                It.IsAny<string>(),
                It.IsAny<Stream>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<bool>(),
                It.IsAny<string?>(),
                It.IsAny<CancellationToken>(),
                It.IsAny<string?>()))
            .ReturnsAsync((string roomId, Stream _, string fileName, string _, bool is360, string? _, CancellationToken _, string? _) =>
                RoomMediaOperationResult<RoomPhotoModel>.Success(new RoomPhotoModel
                {
                    Id = $"srv-{Path.GetFileNameWithoutExtension(fileName)}",
                    RoomId = roomId,
                    Url = $"https://cdn.test/{fileName}",
                    RawUrl = $"https://cdn.test/{fileName}",
                    Is360 = is360
                }));

        var managementService = new Mock<ILandlordListingManagementService>();
        managementService
            .Setup(s => s.GetListingDetailAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string id, CancellationToken _) => new LandlordListingDetailModel(
                ListingId: id,
                Title: "Idempotent Edit Sync Room",
                Address: "10 Z115 Street",
                MonthlyRentVnd: serverPrice,
                DepositVnd: 2_500_000,
                AreaM2: 25,
                RoomType: "MiniApartment",
                Description: "Desc",
                Status: "Pending",
                ModerationState: "Unpublished",
                IsVerified: false,
                IsPubliclyVisible: false,
                ImageUrls: ["https://cdn.test/std1.jpg", "https://cdn.test/std2.jpg", "https://cdn.test/std3.jpg"],
                CreatedAtUtc: DateTime.UtcNow,
                LastUpdatedUtc: DateTime.UtcNow,
                Latitude: 21.5852,
                Longitude: 105.8073,
                AvailableRoomCount: 2,
                MaxOccupants: 3,
                AdministrativeAddress: new AdministrativeAddressDto("19", "Tỉnh Thái Nguyên", "05437", "Xã Quyết Thắng", "10 Z115 Street"),
                ContactInformation: new ContactInformationDto("Nguyen Van A", serverPhone, serverZalo, "Owner"),
                Facilities: new RoomFacilitiesDto("Shared", "Private", "Private", "Shared"),
                RentalRules: new RentalRulesDto("Unrestricted", null, false, false, true, "Allowed", null, "Any", 6, 1, true)));
        managementService
            .Setup(s => s.UpdateListingAsync(It.IsAny<UpdateListingRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((UpdateListingRequest req, CancellationToken _) =>
            {
                putCount++;
                serverPrice = req.MonthlyRentVnd;
                if (req.ExtendedPayload?.Fields.TryGetValue("contactInformation", out var contactJson) == true)
                {
                    using var doc = System.Text.Json.JsonDocument.Parse(contactJson);
                    if (doc.RootElement.TryGetProperty("contactPhone", out var phoneProp) && phoneProp.ValueKind == System.Text.Json.JsonValueKind.String)
                    {
                        serverPhone = phoneProp.GetString()!;
                    }
                    if (doc.RootElement.TryGetProperty("contactZalo", out var zaloProp))
                    {
                        serverZalo = zaloProp.ValueKind == System.Text.Json.JsonValueKind.Null ? null : zaloProp.GetString();
                    }
                }

                return ListingManagementOperationResult.Success(req.ListingId);
            });
        managementService
            .Setup(s => s.PublishListingAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string id, string? cover, CancellationToken _) =>
            {
                publishedPrice = serverPrice;
                publishedPhone = serverPhone;
                publishedZalo = serverZalo;
                return ListingManagementOperationResult.Success(id, isPublished: true, coverImageId: cover);
            });

        var vm = new CreateListingViewModel(
            createService.Object,
            Mock.Of<IMediaPickerService>(),
            sessionService: null,
            mediaManagementService: mediaService.Object,
            listingManagementService: managementService.Object)
        {
            NavigationBackHandler = () => Task.CompletedTask,
            ResultPopupHandler = (_, _, _) => Task.CompletedTask,
            LocationPickerHandler = _ => Task.FromResult(new ListingLocationPickerResult(
                ListingLocationPickerOutcome.Confirmed,
                new RoomToRentRadar.Models.MapSearch.GeoCoordinate(21.5852, 105.8073))),
            Title = "Idempotent Edit Sync Room",
            SelectedRoomType = "MiniApartment",
            AreaText = "25",
            Address = "10 Z115 Street",
            PriceText = "2500000",
            DepositText = "2500000",
            Description = "Desc"
        };

        FillRequiredExtendedFields(vm.Extended);
        vm.Extended.ContactPhone = "0911111111";
        vm.Extended.ContactZalo = "0911111111";
        await vm.OpenLocationPickerCommand.ExecuteAsync(null);
        vm.Photos.Add(CreatePhoto("std1.jpg", false));
        vm.Photos.Add(CreatePhoto("std2.jpg", false));
        vm.Photos.Add(CreatePhoto("std3.jpg", false));

        // 1. Attempt 1 persists draft with old price/phone/Zalo then times out
        await vm.SubmitListingCommand.ExecuteAsync(null);
        Assert.Multiple(() =>
        {
            Assert.That(vm.IsSuccess, Is.False);
            Assert.That(draftsByKey, Has.Count.EqualTo(1));
            Assert.That(serverPrice, Is.EqualTo(2_500_000m));
            Assert.That(serverPhone, Is.EqualTo("0911111111"));
            Assert.That(serverZalo, Is.EqualTo("0911111111"));
        });

        // 2. User edits price, edits phone, and clears Zalo before retrying
        vm.PriceText = "3200000";
        vm.Extended.ContactPhone = "0988888888";
        vm.Extended.ContactZalo = string.Empty;

        await vm.SubmitListingCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(vm.IsSuccess, Is.True);
            Assert.That(draftsByKey, Has.Count.EqualTo(1), "Must create only a single draft via Idempotency-Key.");
            Assert.That(putCount, Is.EqualTo(1), "Must force PUT sync after unconfirmed draft create replay.");
            Assert.That(publishedPrice, Is.EqualTo(3_200_000m), "Must publish the user's edited price.");
            Assert.That(publishedPhone, Is.EqualTo("0988888888"), "Must publish the user's edited contact phone.");
            Assert.That(publishedZalo, Is.Null, "Must publish cleared Zalo after diffing against reloaded server draft.");
        });
    }

    [Test]
    public async Task CreateListing_DraftSavedAtLocationAThenTimedOut_UserChangesLocationToBAndRetries_PutAndPublishUseLocationB()
    {
        var locationA = new RoomToRentRadar.Models.MapSearch.GeoCoordinate(21.5852, 105.8073);
        var locationB = new RoomToRentRadar.Models.MapSearch.GeoCoordinate(21.5999, 105.8222);

        var draftsByKey = new Dictionary<string, string>(StringComparer.Ordinal);
        RoomToRentRadar.Models.MapSearch.GeoCoordinate? serverLocation = null;
        RoomToRentRadar.Models.MapSearch.GeoCoordinate? putLocation = null;
        RoomToRentRadar.Models.MapSearch.GeoCoordinate? publishedLocation = null;
        var putCount = 0;

        var createService = new Mock<ICreateListingService>();
        createService
            .Setup(s => s.CreateListingAsync(It.IsAny<CreateListingRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((CreateListingRequest req, CancellationToken _) =>
            {
                var key = req.IdempotencyKey ?? string.Empty;
                if (!draftsByKey.TryGetValue(key, out var existingId))
                {
                    existingId = $"draft-loc-{draftsByKey.Count + 1}";
                    draftsByKey[key] = existingId;
                    serverLocation = req.Location;
                    // Simulate backend persisting draft at location A before network timeout drops response
                    return CreateListingResult.Failure("Request timed out after server saved draft.");
                }

                // Idempotent replay returns the earlier server draft with persisted location A
                return CreateListingResult.Success(existingId) with { PersistedLocation = serverLocation };
            });

        var mediaService = new Mock<IRoomMediaManagementService>();
        mediaService
            .Setup(s => s.UploadPhotoAsync(
                It.IsAny<string>(),
                It.IsAny<Stream>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<bool>(),
                It.IsAny<string?>(),
                It.IsAny<CancellationToken>(),
                It.IsAny<string?>()))
            .ReturnsAsync((string roomId, Stream _, string fileName, string _, bool is360, string? _, CancellationToken _, string? _) =>
                RoomMediaOperationResult<RoomPhotoModel>.Success(new RoomPhotoModel
                {
                    Id = $"srv-{Path.GetFileNameWithoutExtension(fileName)}",
                    RoomId = roomId,
                    Url = $"https://cdn.test/{fileName}",
                    RawUrl = $"https://cdn.test/{fileName}",
                    Is360 = is360
                }));

        var managementService = new Mock<ILandlordListingManagementService>();
        managementService
            .Setup(s => s.GetListingDetailAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string id, CancellationToken _) => new LandlordListingDetailModel(
                ListingId: id,
                Title: "Location Retry Sync Room",
                Address: "10 Z115 Street",
                MonthlyRentVnd: 2_500_000,
                DepositVnd: 2_500_000,
                AreaM2: 25,
                RoomType: "MiniApartment",
                Description: "Desc",
                Status: "Pending",
                ModerationState: "Unpublished",
                IsVerified: false,
                IsPubliclyVisible: false,
                ImageUrls: ["https://cdn.test/std1.jpg", "https://cdn.test/std2.jpg", "https://cdn.test/std3.jpg"],
                CreatedAtUtc: DateTime.UtcNow,
                LastUpdatedUtc: DateTime.UtcNow,
                Latitude: serverLocation?.Latitude,
                Longitude: serverLocation?.Longitude,
                AvailableRoomCount: 2,
                MaxOccupants: 3,
                AdministrativeAddress: new AdministrativeAddressDto("19", "Tỉnh Thái Nguyên", "05437", "Xã Quyết Thắng", "10 Z115 Street"),
                ContactInformation: new ContactInformationDto("Nguyen Van A", "0912345678", null, "Owner"),
                Facilities: new RoomFacilitiesDto("Shared", "Private", "Private", "Shared"),
                RentalRules: new RentalRulesDto("Unrestricted", null, false, false, true, "Allowed", null, "Any", 6, 1, true)));
        managementService
            .Setup(s => s.UpdateListingAsync(It.IsAny<UpdateListingRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((UpdateListingRequest req, CancellationToken _) =>
            {
                putCount++;
                putLocation = req.Location;
                serverLocation = req.Location;
                return ListingManagementOperationResult.Success(req.ListingId, persistedLocation: req.Location);
            });
        managementService
            .Setup(s => s.PublishListingAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string id, string? cover, CancellationToken _) =>
            {
                publishedLocation = serverLocation;
                return ListingManagementOperationResult.Success(id, isPublished: true, coverImageId: cover);
            });

        var nextPickedLocation = locationA;
        var vm = new CreateListingViewModel(
            createService.Object,
            Mock.Of<IMediaPickerService>(),
            sessionService: null,
            mediaManagementService: mediaService.Object,
            listingManagementService: managementService.Object)
        {
            NavigationBackHandler = () => Task.CompletedTask,
            ResultPopupHandler = (_, _, _) => Task.CompletedTask,
            LocationPickerHandler = _ => Task.FromResult(new ListingLocationPickerResult(
                ListingLocationPickerOutcome.Confirmed,
                nextPickedLocation)),
            Title = "Location Retry Sync Room",
            SelectedRoomType = "MiniApartment",
            AreaText = "25",
            Address = "10 Z115 Street",
            PriceText = "2500000",
            DepositText = "2500000",
            Description = "Desc"
        };

        FillRequiredExtendedFields(vm.Extended);
        await vm.OpenLocationPickerCommand.ExecuteAsync(null);
        vm.Photos.Add(CreatePhoto("std1.jpg", false));
        vm.Photos.Add(CreatePhoto("std2.jpg", false));
        vm.Photos.Add(CreatePhoto("std3.jpg", false));

        // 1. Attempt 1 saves draft at location A then times out
        await vm.SubmitListingCommand.ExecuteAsync(null);
        Assert.Multiple(() =>
        {
            Assert.That(vm.IsSuccess, Is.False);
            Assert.That(draftsByKey, Has.Count.EqualTo(1));
            Assert.That(serverLocation, Is.EqualTo(locationA));
        });

        // 2. User moves pin to location B and retries submission
        nextPickedLocation = locationB;
        await vm.OpenLocationPickerCommand.ExecuteAsync(null);
        Assert.That(vm.ConfirmedLocation, Is.EqualTo(locationB));

        await vm.SubmitListingCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(vm.IsSuccess, Is.True);
            Assert.That(draftsByKey, Has.Count.EqualTo(1), "Must create only a single draft via Idempotency-Key.");
            Assert.That(putCount, Is.EqualTo(1), "Must force PUT sync after unconfirmed draft create replay.");
            Assert.That(putLocation, Is.EqualTo(locationB), "PUT sync request must send the user's updated location B rather than replayed location A.");
            Assert.That(publishedLocation, Is.EqualTo(locationB), "Published listing must persist location B.");
        });
    }

    private static void FillRequiredExtendedFields(ListingExtendedFormState extended)
    {
        extended.GeocodeDebounceDelay = TimeSpan.FromMinutes(10);
        extended.AvailableRoomCountText = "2";
        extended.MaxOccupantsText = "3";
        extended.SelectedProvince = new AdministrativeProvinceModel("19", "Tỉnh Thái Nguyên");
        extended.SelectedWard = new AdministrativeWardModel("05437", "Xã Quyết Thắng", "19");
        extended.StreetAddress = "10 Z115 Street";
        extended.RegisterManualLocationSelected();
        if (string.IsNullOrWhiteSpace(extended.ContactName))
        {
            extended.ContactName = "Nguyen Van A";
        }
        if (string.IsNullOrWhiteSpace(extended.ContactPhone))
        {
            extended.ContactPhone = "0912345678";
        }
        if (string.IsNullOrWhiteSpace(extended.LandlordType))
        {
            extended.LandlordType = "Owner";
        }
        extended.SelectWashingMachine("Shared");
        extended.SelectBathroom("Private");
        extended.SelectKitchen("Private");
        extended.SelectParking("Shared");
        extended.SelectAccessHours("Unrestricted");
        extended.SelectLivesWithLandlord("false");
        extended.SelectAllowsPets("false");
        extended.SelectAllowsCooking("true");
        extended.SelectVisitorPolicy("Allowed");
        extended.SelectTenantGender("Any");
        extended.SelectedMinimumLeaseOption = ListingExtendedFormState.MinimumLeaseOptions[3];
        extended.SelectedPaymentCycleOption = ListingExtendedFormState.PaymentCycleOptions[1];
        extended.SelectHasRentalContract("true");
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
