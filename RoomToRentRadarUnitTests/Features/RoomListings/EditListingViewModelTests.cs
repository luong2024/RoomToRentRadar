using Moq;
using NUnit.Framework;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Core.Models.Authentication;
using RoomToRentRadar.Models.MapSearch;
using RoomToRentRadar.Models.RoomListings;
using RoomToRentRadar.Services.RoomListings;
using RoomToRentRadar.ViewModels.RoomListings;
using RoomToRentRadar.Views.RoomListings;

namespace RoomToRentRadarUnitTests.Features.RoomListings;

[TestFixture]
public sealed class EditListingViewModelTests
{
    private Mock<ILandlordListingManagementService> _mockService = null!;
    private Mock<IMediaPickerService> _mockMediaPicker = null!;
    private Mock<INavigationService> _mockNavigation = null!;
    private StubAuthSessionState _sessionState = null!;
    private EditListingViewModel _viewModel = null!;

    [SetUp]
    public void SetUp()
    {
        _mockService = new Mock<ILandlordListingManagementService>();
        _mockMediaPicker = new Mock<IMediaPickerService>();
        _mockNavigation = new Mock<INavigationService>();
        _sessionState = new StubAuthSessionState();
        _viewModel = new EditListingViewModel(
            _mockService.Object,
            _mockMediaPicker.Object,
            _mockNavigation.Object,
            _sessionState);
    }

    [Test]
    public async Task ApplyQueryAttributesAndInitialize_PrefillsFormExistingPhotosAndCoordinates()
    {
        var detail = CreateSampleDetail();
        _mockService
            .Setup(s => s.GetListingDetailAsync("listing-1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(detail);

        _viewModel.ApplyQueryAttributes(new Dictionary<string, object> { { "listingId", "listing-1" } });
        await _viewModel.InitializeIfNeededAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.ListingId, Is.EqualTo("listing-1"));
            Assert.That(_viewModel.Title, Is.EqualTo(detail.Title));
            Assert.That(_viewModel.Address, Is.EqualTo(detail.Address));
            Assert.That(_viewModel.PriceText, Is.EqualTo("2500000"));
            Assert.That(_viewModel.DepositText, Is.EqualTo("1000000"));
            Assert.That(_viewModel.AreaText, Is.EqualTo("22.5"));
            Assert.That(_viewModel.SelectedRoomType, Is.EqualTo("MiniApartment"));
            Assert.That(_viewModel.Photos, Has.Count.EqualTo(3));
            Assert.That(_viewModel.Photos.All(p => p.IsExisting), Is.True);
            Assert.That(_viewModel.ConfirmedLocation, Is.EqualTo(new GeoCoordinate(21.585, 105.807)));
            Assert.That(_viewModel.CanSubmit, Is.True);
        });
    }

    [Test]
    public async Task SaveListingAsync_RetainsTwoExistingAndAddsOneNewPhoto_SubmitsAndUpdatesPhotos()
    {
        _viewModel.ApplyDetail(CreateSampleDetail(), _sessionState.SessionEpoch);
        _viewModel.RemovePhoto(_viewModel.Photos.Last());
        Assert.That(_viewModel.PhotosError, Is.Not.Null);

        _mockMediaPicker
            .Setup(m => m.PickPhotosAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([
                new ListingPhotoItem
                {
                    FilePath = "new-room.jpg",
                    FileName = "new-room.jpg",
                    FileSizeBytes = 1024,
                    ContentType = "image/jpeg",
                    ContentBytes = [1, 2, 3]
                }
            ]);

        await _viewModel.PickPhotosAsync();
        Assert.That(_viewModel.Photos, Has.Count.EqualTo(3));
        Assert.That(_viewModel.PhotosError, Is.Null);

        UpdateListingRequest? capturedRequest = null;
        _mockService
            .Setup(s => s.UpdateListingAsync(It.IsAny<UpdateListingRequest>(), It.IsAny<CancellationToken>()))
            .Callback<UpdateListingRequest, CancellationToken>((req, _) => capturedRequest = req)
            .ReturnsAsync(ListingManagementOperationResult.Success(
                "listing-1",
                ["https://cdn.test/1.jpg", "https://cdn.test/2.jpg", "https://cdn.test/new.jpg"],
                new GeoCoordinate(21.585, 105.807)));

        await _viewModel.SaveListingAsync();

        Assert.Multiple(() =>
        {
            Assert.That(capturedRequest, Is.Not.Null);
            Assert.That(capturedRequest!.RetainedImageUrls, Is.EqualTo(new[] { "https://cdn.test/1.jpg", "https://cdn.test/2.jpg" }));
            Assert.That(capturedRequest.NewPhotos, Has.Count.EqualTo(1));
            Assert.That(_viewModel.IsSuccess, Is.True);
            Assert.That(_viewModel.Photos.All(p => p.IsExisting), Is.True);
            Assert.That(_viewModel.Photos.Select(p => p.RemoteUrl), Does.Contain("https://cdn.test/new.jpg"));
        });
    }

    [Test]
    public async Task SaveListingAsync_WhenInvalidOrFailed_DoesNotNavigateAndReportsError()
    {
        _viewModel.ApplyDetail(CreateSampleDetail(), _sessionState.SessionEpoch);
        _viewModel.Title = "Bad";

        await _viewModel.SaveListingAsync();
        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.HasError, Is.True);
            Assert.That(_viewModel.TitleError, Is.Not.Null);
        });
        _mockService.Verify(s => s.UpdateListingAsync(It.IsAny<UpdateListingRequest>(), It.IsAny<CancellationToken>()), Times.Never);

        _viewModel.Title = "Valid Updated Listing Title";
        _mockService
            .Setup(s => s.UpdateListingAsync(It.IsAny<UpdateListingRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ListingManagementOperationResult.Failure("Conflict detected", hasConflictError: true));

        await _viewModel.SaveListingAsync();
        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.HasError, Is.True);
            Assert.That(_viewModel.ErrorMessage, Is.EqualTo("Conflict detected"));
            Assert.That(_viewModel.IsSuccess, Is.False);
            Assert.That(_viewModel.IsSubmitting, Is.False);
        });
        _mockNavigation.Verify(n => n.GoToAsync(It.IsAny<string>()), Times.Never);
    }

    [Test]
    public async Task SaveListingAsync_DoubleTapAndLocationPickerCancel_AreHandledSafely()
    {
        _viewModel.ApplyDetail(CreateSampleDetail(), _sessionState.SessionEpoch);
        _viewModel.LocationPickerHandler = _ => Task.FromResult(new ListingLocationPickerResult(ListingLocationPickerOutcome.Cancelled));
        await _viewModel.OpenLocationPickerAsync();
        Assert.That(_viewModel.ConfirmedLocation, Is.EqualTo(new GeoCoordinate(21.585, 105.807)));

        var gate = new TaskCompletionSource<ListingManagementOperationResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _mockService
            .Setup(s => s.UpdateListingAsync(It.IsAny<UpdateListingRequest>(), It.IsAny<CancellationToken>()))
            .Returns(gate.Task);

        var firstSave = _viewModel.SaveListingAsync();
        await _viewModel.SaveListingAsync();

        _mockService.Verify(s => s.UpdateListingAsync(It.IsAny<UpdateListingRequest>(), It.IsAny<CancellationToken>()), Times.Once);
        gate.SetResult(ListingManagementOperationResult.Success("listing-1"));
        await firstSave;
        Assert.That(_viewModel.IsSubmitting, Is.False);
    }

    [Test]
    public async Task SaveListingAsync_WhenSuccess_ShowsSuccessPopupThenNavigatesBack()
    {
        _viewModel.ApplyDetail(CreateSampleDetail(), _sessionState.SessionEpoch);
        var events = new List<string>();

        _mockService
            .Setup(s => s.UpdateListingAsync(It.IsAny<UpdateListingRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ListingManagementOperationResult.Success("listing-1"));
        _mockNavigation
            .Setup(n => n.GoToAsync(".."))
            .Callback(() => events.Add("back"))
            .Returns(Task.CompletedTask);

        _viewModel.ResultPopupHandler = (_, _, isSuccess) =>
        {
            events.Add($"popup:{isSuccess}");
            return Task.CompletedTask;
        };

        await _viewModel.SaveListingAsync();

        Assert.That(events, Is.EqualTo(new[] { "popup:True", "back" }));
    }

    [Test]
    public async Task SaveListingAsync_WhenInvalidOrFailed_ShowsFailurePopupWithoutNavigatingBack()
    {
        _viewModel.ApplyDetail(CreateSampleDetail(), _sessionState.SessionEpoch);
        var popupResults = new List<bool>();

        _viewModel.ResultPopupHandler = (_, _, isSuccess) =>
        {
            popupResults.Add(isSuccess);
            return Task.CompletedTask;
        };

        _viewModel.Title = "Bad";
        await _viewModel.SaveListingAsync();

        _viewModel.Title = "Valid Updated Listing Title";
        _mockService
            .Setup(s => s.UpdateListingAsync(It.IsAny<UpdateListingRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ListingManagementOperationResult.Failure("Server error"));

        await _viewModel.SaveListingAsync();

        Assert.That(popupResults, Is.EqualTo(new[] { false, false }));
        _mockNavigation.Verify(n => n.GoToAsync(It.IsAny<string>()), Times.Never);
    }

    [Test]
    public async Task CanSubmit_RemainsFalseBeforeLoadAndWhenDetailLoadFails()
    {
        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.HasLoadedDetail, Is.False);
            Assert.That(_viewModel.CanSubmit, Is.False);
        });

        _mockService
            .Setup(s => s.GetListingDetailAsync("listing-1", It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("Down"));

        _viewModel.ApplyQueryAttributes(new Dictionary<string, object> { { "listingId", "listing-1" } });
        await _viewModel.InitializeIfNeededAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.HasLoadedDetail, Is.False);
            Assert.That(_viewModel.CanSubmit, Is.False);
            Assert.That(_viewModel.HasError, Is.True);
        });

        await _viewModel.SaveListingAsync();
        _mockService.Verify(s => s.UpdateListingAsync(It.IsAny<UpdateListingRequest>(), It.IsAny<CancellationToken>()), Times.Never);

        _mockService
            .Setup(s => s.GetListingDetailAsync("listing-1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateSampleDetail());

        await _viewModel.LoadListingAsync("listing-1");
        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.HasLoadedDetail, Is.True);
            Assert.That(_viewModel.CanSubmit, Is.True);
        });

        _sessionState.SessionEpoch++;
        _viewModel.RefreshLocationForSession();
        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.HasLoadedDetail, Is.False);
            Assert.That(_viewModel.CanSubmit, Is.False);
        });
    }

    [Test]
    public async Task LoadListingAsync_ConcurrentRequests_StaleCompletionDoesNotClearIsLoading()
    {
        var firstGate = new TaskCompletionSource<LandlordListingDetailModel?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondGate = new TaskCompletionSource<LandlordListingDetailModel?>(TaskCreationOptions.RunContinuationsAsynchronously);

        _mockService
            .Setup(s => s.GetListingDetailAsync("listing-1", It.IsAny<CancellationToken>()))
            .Returns(firstGate.Task);
        _mockService
            .Setup(s => s.GetListingDetailAsync("listing-2", It.IsAny<CancellationToken>()))
            .Returns(secondGate.Task);

        var firstLoad = _viewModel.LoadListingAsync("listing-1");
        var secondLoad = _viewModel.LoadListingAsync("listing-2");

        Assert.That(_viewModel.IsLoading, Is.True);

        firstGate.SetException(new HttpRequestException("Old failure"));
        await firstLoad;

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.IsLoading, Is.True);
            Assert.That(_viewModel.HasError, Is.False);
            Assert.That(_viewModel.HasLoadedDetail, Is.False);
        });

        secondGate.SetResult(CreateSampleDetail() with { ListingId = "listing-2" });
        await secondLoad;

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.IsLoading, Is.False);
            Assert.That(_viewModel.HasLoadedDetail, Is.True);
            Assert.That(_viewModel.ListingId, Is.EqualTo("listing-2"));
        });
    }

    [Test]
    public void RemovePhoto_WhenRemovingFirstPhoto_UpdatesIsCoverAndRaisesPropertyChanged()
    {
        _viewModel.ApplyDetail(CreateSampleDetail(), _sessionState.SessionEpoch);
        var nextPhoto = _viewModel.Photos[1];
        var changedProperties = new List<string?>();
        nextPhoto.PropertyChanged += (_, args) => changedProperties.Add(args.PropertyName);

        Assert.That(_viewModel.Photos[0].IsCover, Is.True);
        Assert.That(nextPhoto.IsCover, Is.False);

        _viewModel.RemovePhoto(_viewModel.Photos[0]);

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.Photos[0], Is.SameAs(nextPhoto));
            Assert.That(nextPhoto.IsCover, Is.True);
            Assert.That(changedProperties, Does.Contain(nameof(EditListingPhotoItem.IsCover)));
        });
    }

    [Test]
    public async Task SaveListingAsync_WhileInFlight_BlocksBackCancelAndShellNavigationThenNavigatesOnceWhenActive()
    {
        _viewModel.ApplyDetail(CreateSampleDetail(), _sessionState.SessionEpoch);
        var saveGate = new TaskCompletionSource<ListingManagementOperationResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _mockService
            .Setup(s => s.UpdateListingAsync(It.IsAny<UpdateListingRequest>(), It.IsAny<CancellationToken>()))
            .Returns(saveGate.Task);

        var popupCalls = 0;
        _viewModel.ResultPopupHandler = (_, _, _) =>
        {
            popupCalls++;
            return Task.CompletedTask;
        };
        var isPageActive = true;
        _viewModel.IsPageActiveHandler = () => isPageActive;

        var saveTask = _viewModel.SaveListingAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.IsSubmitting, Is.True);
            Assert.That(_viewModel.CanGoBack, Is.False);
            Assert.That(_viewModel.GoBackCommand.CanExecute(null), Is.False);
            Assert.That(_viewModel.ShouldBlockNavigation(), Is.True);
            Assert.That(EditListingPage.ShouldBlockBackNavigation(_viewModel), Is.True);
            Assert.That(EditListingPage.ShouldBlockBackNavigation(_viewModel, isForcedSessionRedirect: true), Is.False);
            Assert.That(RoomToRentRadar.AppShell.ShouldCancelNavigationForActiveSubmission(_viewModel, isRedirecting: false, isAuthenticated: true), Is.True);
            Assert.That(RoomToRentRadar.AppShell.ShouldCancelNavigationForActiveSubmission(_viewModel, isRedirecting: true, isAuthenticated: true), Is.False);
            Assert.That(RoomToRentRadar.AppShell.ShouldCancelNavigationForActiveSubmission(_viewModel, isRedirecting: false, isAuthenticated: false), Is.False);
        });

        await _viewModel.GoBackAsync();
        await _viewModel.GoBackCommand.ExecuteAsync(null);
        _mockNavigation.Verify(n => n.GoToAsync(It.IsAny<string>()), Times.Never);

        saveGate.SetResult(ListingManagementOperationResult.Success("listing-1"));
        await saveTask;

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.IsSubmitting, Is.False);
            Assert.That(_viewModel.CanGoBack, Is.True);
            Assert.That(_viewModel.ShouldBlockNavigation(), Is.False);
            Assert.That(popupCalls, Is.EqualTo(1));
        });
        _mockNavigation.Verify(n => n.GoToAsync(".."), Times.Once);
    }

    [Test]
    public async Task SaveListingAsync_WhenPageBecomesInactiveDuringSaveOrPopup_SkipsNavigation()
    {
        _viewModel.ApplyDetail(CreateSampleDetail(), _sessionState.SessionEpoch);
        var saveGate = new TaskCompletionSource<ListingManagementOperationResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _mockService
            .Setup(s => s.UpdateListingAsync(It.IsAny<UpdateListingRequest>(), It.IsAny<CancellationToken>()))
            .Returns(saveGate.Task);

        var isPageActive = true;
        var popupCalls = 0;
        _viewModel.IsPageActiveHandler = () => isPageActive;
        _viewModel.ResultPopupHandler = (_, _, _) =>
        {
            popupCalls++;
            return Task.CompletedTask;
        };

        var saveTask = _viewModel.SaveListingAsync();

        // Simulate forced session expiry / leaving the page while update is still running.
        _sessionState.IsAuthenticated = false;
        Assert.That(_viewModel.ShouldBlockNavigation(), Is.False);
        isPageActive = false;
        _sessionState.IsAuthenticated = true;

        saveGate.SetResult(ListingManagementOperationResult.Success("listing-1"));
        await saveTask;

        Assert.That(popupCalls, Is.Zero);
        _mockNavigation.Verify(n => n.GoToAsync(It.IsAny<string>()), Times.Never);
    }

    [Test]
    public async Task SaveListingAsync_WhenServerReturnsCoverAtNonZeroIndex_NormalizesToSingleCoverAndAccurateStatus()
    {
        var publishedDetail = CreateSampleDetail() with
        {
            Status = "Available",
            ModerationState = "Published",
            IsVerified = false,
            IsPubliclyVisible = true
        };
        _viewModel.ApplyDetail(publishedDetail, _sessionState.SessionEpoch);
        Assert.That(_viewModel.CurrentStatusSummary, Does.Contain("Currently Published").And.Not.Contain("review again"));

        var verifiedDetail = publishedDetail with { IsVerified = true, ModerationState = "Verified" };
        _viewModel.ApplyDetail(verifiedDetail, _sessionState.SessionEpoch);
        Assert.That(_viewModel.CurrentStatusSummary, Does.Contain("Published & Verified").And.Contain("stays live"));

        var unpublishedDetail = CreateSampleDetail() with
        {
            Status = "Pending",
            ModerationState = "Unpublished",
            IsVerified = false,
            IsPubliclyVisible = false
        };
        _viewModel.ApplyDetail(unpublishedDetail, _sessionState.SessionEpoch);
        Assert.That(_viewModel.CurrentStatusSummary, Is.EqualTo("Current status: Unpublished"));

        _mockService
            .Setup(s => s.UpdateListingAsync(It.IsAny<UpdateListingRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ListingManagementOperationResult.Success(
                "listing-1",
                ["https://cdn.test/1.jpg", "https://cdn.test/2.jpg", "https://cdn.test/3.jpg"],
                isPublished: false,
                coverImageId: "img-2",
                images:
                [
                    new ListingImageModel("img-1", "https://cdn.test/1.jpg", Is360: false, IsCover: false, DisplayOrder: 0),
                    new ListingImageModel("img-2", "https://cdn.test/2.jpg", Is360: false, IsCover: true, DisplayOrder: 1),
                    new ListingImageModel("img-3", "https://cdn.test/3.jpg", Is360: false, IsCover: false, DisplayOrder: 2)
                ]));

        await _viewModel.SaveListingAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.IsSuccess, Is.True);
            Assert.That(_viewModel.Photos, Has.Count.EqualTo(3));
            Assert.That(_viewModel.Photos.Count(p => p.IsCover), Is.EqualTo(1));
            Assert.That(_viewModel.Photos[0].IsCover, Is.False);
            Assert.That(_viewModel.Photos[1].IsCover, Is.True);
            Assert.That(_viewModel.Photos[2].IsCover, Is.False);
            Assert.That(_viewModel.CurrentStatusSummary, Is.EqualTo("Current status: Unpublished"));
        });
    }

    private static LandlordListingDetailModel CreateSampleDetail() => new(
        "listing-1",
        "Bright Studio Near ICTU",
        "10 Z115 Street",
        2_500_000m,
        1_000_000m,
        22.5,
        "MiniApartment",
        "Clean studio",
        "Pending",
        "PendingReview",
        false,
        false,
        ["https://cdn.test/1.jpg", "https://cdn.test/2.jpg", "https://cdn.test/3.jpg"],
        DateTime.UtcNow,
        null,
        21.585,
        105.807);

    private sealed class StubAuthSessionState : IAuthSessionState
    {
        public AuthUser? CurrentUser => new(Guid.NewGuid(), "landlord@example.test", "LANDLORD", "email", true);
        public bool IsAuthenticated { get; set; } = true;
        public bool IsInitialized => true;
        public long SessionEpoch { get; set; } = 1;
        public event EventHandler<AuthUser?>? CurrentUserChanged { add { } remove { } }
        public Task EnsureInitializedAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
