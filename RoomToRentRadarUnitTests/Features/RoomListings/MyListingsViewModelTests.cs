using Moq;
using NUnit.Framework;
using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Core.Models.Authentication;
using RoomToRentRadar.Infrastructure.Api;
using RoomToRentRadar.Models.RoomListings;
using RoomToRentRadar.Services.RoomListings;
using RoomToRentRadar.ViewModels.RoomListings;

namespace RoomToRentRadarUnitTests.Features.RoomListings;

[TestFixture]
public sealed class MyListingsViewModelTests
{
    private Mock<ILandlordListingManagementService> _mockService = null!;
    private Mock<INavigationService> _mockNavigation = null!;
    private StubAuthSessionState _sessionState = null!;
    private MyListingsViewModel _viewModel = null!;

    [SetUp]
    public void SetUp()
    {
        _mockService = new Mock<ILandlordListingManagementService>();
        _mockNavigation = new Mock<INavigationService>();
        _sessionState = new StubAuthSessionState();
        _viewModel = new MyListingsViewModel(_mockService.Object, _mockNavigation.Object, _sessionState);
    }

    [Test]
    public async Task LoadAsync_SuccessAndEmpty_UpdatesStateAndResetsFlags()
    {
        _mockService.Setup(s => s.GetMyListingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync([]);
        await _viewModel.LoadAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.IsLoading, Is.False);
            Assert.That(_viewModel.IsRefreshing, Is.False);
            Assert.That(_viewModel.HasError, Is.False);
            Assert.That(_viewModel.IsEmpty, Is.True);
        });

        var sample = CreateSummary("listing-1", isVerified: true, isPubliclyVisible: true);
        _mockService.Setup(s => s.GetMyListingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync([sample]);
        await _viewModel.LoadAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.Listings, Has.Count.EqualTo(1));
            Assert.That(_viewModel.IsEmpty, Is.False);
        });
    }

    [Test]
    public async Task LoadAsync_WhenServiceThrows_SetsErrorAndResetsLoading()
    {
        _mockService.Setup(s => s.GetMyListingsAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new HttpRequestException("Network"));

        await _viewModel.LoadAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.IsLoading, Is.False);
            Assert.That(_viewModel.HasError, Is.True);
            Assert.That(_viewModel.ErrorMessage, Is.Not.Null.And.Not.Empty);
        });
    }

    [Test]
    public async Task LoadAsync_AccountSwitchedInFlight_IgnoresStaleResponse()
    {
        var gate = new TaskCompletionSource<IReadOnlyList<LandlordListingSummaryModel>>(TaskCreationOptions.RunContinuationsAsynchronously);
        _mockService.Setup(s => s.GetMyListingsAsync(It.IsAny<CancellationToken>())).Returns(gate.Task);

        var loadTask = _viewModel.LoadAsync();
        _sessionState.SessionEpoch++;
        gate.SetResult([CreateSummary("stale-listing", isVerified: true, isPubliclyVisible: true)]);
        await loadTask;

        Assert.That(_viewModel.Listings, Is.Empty);
    }

    [Test]
    public async Task EditListingAsync_NavigatesToEditRouteWithListingId()
    {
        var item = CreateSummary("room/42", isVerified: false, isPubliclyVisible: false);

        await _viewModel.EditListingAsync(item);

        _mockNavigation.Verify(n => n.GoToAsync($"{AppRoutes.EditListing}?listingId=room%2F42"), Times.Once);
    }

    [Test]
    public async Task UnpublishListingAsync_WhenCancelledByConfirmation_DoesNotCallApi()
    {
        var item = CreateSummary("listing-1", isVerified: true, isPubliclyVisible: true);
        _viewModel.Listings.Add(item);
        _viewModel.ConfirmUnpublishHandler = _ => Task.FromResult(false);

        await _viewModel.UnpublishListingAsync(item);

        _mockService.Verify(s => s.UnpublishListingAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.That(_viewModel.Listings[0].IsPubliclyVisible, Is.True);
    }

    [Test]
    public async Task UnpublishListingAsync_SuccessUpdatesItemAndFailureKeepsOriginalState()
    {
        var item = CreateSummary("listing-1", isVerified: true, isPubliclyVisible: true);
        _viewModel.Listings.Add(item);
        _viewModel.ConfirmUnpublishHandler = _ => Task.FromResult(true);

        _mockService
            .Setup(s => s.UnpublishListingAsync("listing-1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(ListingManagementOperationResult.Failure("Server error"));

        await _viewModel.UnpublishListingAsync(item);
        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.HasError, Is.True);
            Assert.That(_viewModel.Listings[0].IsPubliclyVisible, Is.True);
        });

        _mockService
            .Setup(s => s.UnpublishListingAsync("listing-1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(ListingManagementOperationResult.Success("listing-1"));

        await _viewModel.UnpublishListingAsync(item);
        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.HasError, Is.False);
            Assert.That(_viewModel.Listings[0].IsPubliclyVisible, Is.False);
            Assert.That(_viewModel.Listings[0].ModerationState, Is.EqualTo("Unpublished"));
            Assert.That(_viewModel.Listings[0].StatusDisplayText, Is.EqualTo("Hidden / Draft"));
            Assert.That(_viewModel.Listings[0].CanUnpublish, Is.False);
            Assert.That(_viewModel.Listings[0].CanPublish, Is.True);
            Assert.That(_viewModel.HasStatusMessage, Is.True);
        });
    }

    [Test]
    public async Task PublishListingAsync_RepublishesHiddenListingAndHandlesConfirmationFailureAndRejectedState()
    {
        var hidden = CreateSummary("listing-hidden", isVerified: false, isPubliclyVisible: false) with
        {
            ModerationState = "Unpublished",
            ServerCanPublish = true
        };
        var rejected = CreateSummary("listing-rejected", isVerified: false, isPubliclyVisible: false) with
        {
            ModerationState = "Rejected",
            ServerCanPublish = false
        };
        var resubmittedPendingAdmin = CreateSummary("listing-pending-admin", isVerified: false, isPubliclyVisible: false) with
        {
            ModerationState = "PendingReview",
            ServerCanPublish = false
        };

        Assert.Multiple(() =>
        {
            Assert.That(hidden.CanPublish, Is.True);
            Assert.That(hidden.StatusDisplayText, Is.EqualTo("Hidden / Draft"));
            Assert.That(rejected.CanPublish, Is.False);
            Assert.That(rejected.StatusDisplayText, Is.EqualTo("Rejected"));
            Assert.That(rejected.StatusBadgeBackgroundHex, Is.EqualTo("#FEE2E2"));
            Assert.That(resubmittedPendingAdmin.CanPublish, Is.False);
            Assert.That(resubmittedPendingAdmin.StatusDisplayText, Is.EqualTo("Pending Review / Hidden"));
        });

        _viewModel.Listings.Add(hidden);
        _viewModel.Listings.Add(rejected);
        _viewModel.Listings.Add(resubmittedPendingAdmin);

     
        await _viewModel.PublishListingAsync(rejected);
        await _viewModel.PublishListingAsync(resubmittedPendingAdmin);
        _mockService.Verify(s => s.PublishListingAsync("listing-rejected", It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
        _mockService.Verify(s => s.PublishListingAsync("listing-pending-admin", It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);


        _viewModel.ConfirmPublishHandler = _ => Task.FromResult(false);
        await _viewModel.PublishListingAsync(hidden);
        _mockService.Verify(s => s.PublishListingAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);

       
        _viewModel.ConfirmPublishHandler = _ => Task.FromResult(true);
        _mockService
            .Setup(s => s.PublishListingAsync("listing-hidden", null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ListingManagementOperationResult.Failure("At least 3 photos are required."));
        await _viewModel.PublishListingAsync(hidden);
        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.HasError, Is.True);
            Assert.That(_viewModel.ErrorMessage, Does.Contain("3 photos"));
            Assert.That(_viewModel.Listings[0].IsPubliclyVisible, Is.False);
        });

        _mockService
            .Setup(s => s.PublishListingAsync("listing-hidden", null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ListingManagementOperationResult.Success("listing-hidden", isPublished: true));
        await _viewModel.PublishListingAsync(hidden);
        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.HasError, Is.False);
            Assert.That(_viewModel.Listings[0].IsPubliclyVisible, Is.True);
            Assert.That(_viewModel.Listings[0].ModerationState, Is.EqualTo("Published"));
            Assert.That(_viewModel.Listings[0].Status, Is.EqualTo("Available"));
            Assert.That(_viewModel.Listings[0].StatusDisplayText, Is.EqualTo("Published"));
            Assert.That(_viewModel.Listings[0].CanUnpublish, Is.True);
            Assert.That(_viewModel.Listings[0].CanPublish, Is.False);
            Assert.That(_viewModel.PublishedListingsCount, Is.EqualTo(1));
            Assert.That(_viewModel.HasStatusMessage, Is.True);
        });
    }

    [Test]
    public async Task UnpublishListingAsync_DoubleTapBlockedWhileInFlight()
    {
        var item = CreateSummary("listing-1", isVerified: true, isPubliclyVisible: true);
        _viewModel.Listings.Add(item);
        var gate = new TaskCompletionSource<ListingManagementOperationResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _mockService
            .Setup(s => s.UnpublishListingAsync("listing-1", It.IsAny<CancellationToken>()))
            .Returns(gate.Task);

        var first = _viewModel.UnpublishListingAsync(item);
        await _viewModel.UnpublishListingAsync(item);

        _mockService.Verify(s => s.UnpublishListingAsync("listing-1", It.IsAny<CancellationToken>()), Times.Once);
        gate.SetResult(ListingManagementOperationResult.Success("listing-1"));
        await first;
        Assert.That(_viewModel.IsUnpublishing, Is.False);
    }

    [Test]
    public async Task OpenCreateListingAsync_WhenCreateRouteThrows_FallsBackToAbsoluteShellRoute()
    {
        _mockNavigation
            .Setup(n => n.GoToAsync(AppRoutes.CreateListing))
            .ThrowsAsync(new InvalidOperationException("Relative routing not supported"));
        _mockNavigation
            .Setup(n => n.GoToAsync("//create-listing"))
            .Returns(Task.CompletedTask);

        await _viewModel.OpenCreateListingAsync();

        _mockNavigation.Verify(n => n.GoToAsync("//create-listing"), Times.Once);
    }

    [Test]
    public async Task EditListingCommand_WhileNavigating_KeepsCanExecuteEnabledAndPreventsDoubleNavigation()
    {
        var navGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _mockNavigation
            .Setup(n => n.GoToAsync(It.IsAny<string>()))
            .Returns(navGate.Task);

        var first = CreateSummary("listing-1", isVerified: true, isPubliclyVisible: true);
        var second = CreateSummary("listing-2", isVerified: false, isPubliclyVisible: false);

        var inFlight = _viewModel.EditListingCommand.ExecuteAsync(first);

      
        Assert.That(_viewModel.EditListingCommand.CanExecute(second), Is.True);

        await _viewModel.EditListingCommand.ExecuteAsync(second);
        navGate.SetResult();
        await inFlight;

        _mockNavigation.Verify(n => n.GoToAsync(It.IsAny<string>()), Times.Once);
        _mockNavigation.Verify(n => n.GoToAsync($"{AppRoutes.EditListing}?listingId=listing-1"), Times.Once);
    }

    [Test]
    public async Task PortfolioCounts_ReflectLoadedAndUnpublishedListings()
    {
        var live = CreateSummary("listing-1", isVerified: true, isPubliclyVisible: true);
        var pending = CreateSummary("listing-2", isVerified: false, isPubliclyVisible: false);
        _mockService.Setup(s => s.GetMyListingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync([live, pending]);

        await _viewModel.LoadAsync();
        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.HasListings, Is.True);
            Assert.That(_viewModel.TotalListingsCount, Is.EqualTo(2));
            Assert.That(_viewModel.PublishedListingsCount, Is.EqualTo(1));
            Assert.That(_viewModel.PendingListingsCount, Is.EqualTo(1));
        });

        _viewModel.ConfirmUnpublishHandler = _ => Task.FromResult(true);
        _mockService.Setup(s => s.UnpublishListingAsync("listing-1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(ListingManagementOperationResult.Success("listing-1"));

        await _viewModel.UnpublishListingAsync(live);
        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.PublishedListingsCount, Is.EqualTo(0));
            Assert.That(_viewModel.PendingListingsCount, Is.EqualTo(2));
        });
    }

    [Test]
    public void MediaUrlResolver_RewritesLoopbackHostForNonLoopbackApiBaseWithoutMutatingExternalUrls()
    {
        var emulatorBase = new Uri("http://10.0.2.2:49966/");
        var rawLocal = "http://127.0.0.1:10000/devstoreaccount1/listing-images/sample.jpg";
        var rawCdn = "https://cdn.roomtorentradar.com/photos/sample.jpg";

        Assert.Multiple(() =>
        {
            Assert.That(
                MediaUrlResolver.ResolveImageUrl(rawLocal, emulatorBase),
                Is.EqualTo("http://10.0.2.2:10000/devstoreaccount1/listing-images/sample.jpg"));
            Assert.That(
                MediaUrlResolver.ResolveImageUrl(rawLocal, new Uri("http://127.0.0.1:49966/")),
                Is.EqualTo(rawLocal));
            Assert.That(MediaUrlResolver.ResolveImageUrl(rawCdn, emulatorBase), Is.EqualTo(rawCdn));
            Assert.That(MediaUrlResolver.ResolveImageUrl("  ", emulatorBase), Is.Null);
        });
    }

    [Test]
    public async Task RefreshAndUnpublish_AreSynchronizedSoRefreshDoesNotOverwriteUnpublish()
    {
        var live = CreateSummary("listing-1", isVerified: true, isPubliclyVisible: true);
        _viewModel.Listings.Add(live);

        var unpublishGate = new TaskCompletionSource<ListingManagementOperationResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _mockService
            .Setup(s => s.UnpublishListingAsync("listing-1", It.IsAny<CancellationToken>()))
            .Returns(unpublishGate.Task);

        var unpublishTask = _viewModel.UnpublishListingAsync(live);
        _viewModel.IsRefreshing = true;
        await _viewModel.RefreshAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.IsUnpublishing, Is.True);
            Assert.That(_viewModel.IsRefreshing, Is.False);
        });
        _mockService.Verify(s => s.GetMyListingsAsync(It.IsAny<CancellationToken>()), Times.Never);

        unpublishGate.SetResult(ListingManagementOperationResult.Success("listing-1"));
        await unpublishTask;
        Assert.That(_viewModel.Listings[0].IsPubliclyVisible, Is.False);

        // Also ensure Unpublish cannot start while a Load/Refresh is already in flight.
        var loadGate = new TaskCompletionSource<IReadOnlyList<LandlordListingSummaryModel>>(TaskCreationOptions.RunContinuationsAsynchronously);
        _mockService
            .Setup(s => s.GetMyListingsAsync(It.IsAny<CancellationToken>()))
            .Returns(loadGate.Task);

        var loadTask = _viewModel.LoadAsync();
        await _viewModel.UnpublishListingAsync(_viewModel.Listings[0]);

        _mockService.Verify(s => s.UnpublishListingAsync("listing-1", It.IsAny<CancellationToken>()), Times.Once);
        loadGate.SetResult([_viewModel.Listings[0]]);
        await loadTask;
    }

    [Test]
    public void RemovedListingSummary_WhenServerCanPublishIsNull_DisablesPublishAndDisplaysRemovedBadge()
    {
        var removed = CreateSummary("listing-removed-fallback", isVerified: false, isPubliclyVisible: false) with
        {
            Status = "Pending",
            ModerationState = "Removed",
            ServerCanPublish = null
        };

        Assert.Multiple(() =>
        {
            Assert.That(removed.CanPublish, Is.False);
            Assert.That(removed.CanUnpublish, Is.False);
            Assert.That(removed.StatusDisplayText, Is.EqualTo("Removed"));
            Assert.That(removed.StatusBadgeBackgroundHex, Is.EqualTo("#FEE2E2"));
            Assert.That(removed.StatusBadgeTextHex, Is.EqualTo("#B91C1C"));
        });
    }

    [Test]
    public async Task PublishListingAsync_WhenListingIsRemoved_BlocksClientPublishWithoutCallingService()
    {
        var removed = CreateSummary("listing-removed", isVerified: false, isPubliclyVisible: false) with
        {
            Status = "Pending",
            ModerationState = "Removed",
            ServerCanPublish = false
        };
        _viewModel.Listings.Add(removed);

        Assert.Multiple(() =>
        {
            Assert.That(removed.CanPublish, Is.False);
            Assert.That(removed.CanUnpublish, Is.False);
        });
        await _viewModel.PublishListingAsync(removed);

        _mockService.Verify(
            s => s.PublishListingAsync("listing-removed", It.IsAny<string?>(), It.IsAny<CancellationToken>()),
            Times.Never);
        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.Listings[0].ModerationState, Is.EqualTo("Removed"));
            Assert.That(_viewModel.Listings[0].IsPubliclyVisible, Is.False);
            Assert.That(_viewModel.PublishedListingsCount, Is.EqualTo(0));
        });
    }

    [Test]
    public async Task PublishListingAsync_WhenStaleCardReceives409Conflict_ShowsServiceConflictMessageAndKeepsCardUnpublished()
    {
        const string serviceConflictMessage =
            "This listing cannot be published right now (it may require administrator approval or was updated elsewhere). Refresh My Listings and check its status.";

        var staleBeforeRefresh = CreateSummary("listing-removed-stale", isVerified: false, isPubliclyVisible: false) with
        {
            Status = "Pending",
            ModerationState = "Unpublished",
            ServerCanPublish = true
        };
        _viewModel.Listings.Add(staleBeforeRefresh);
        _viewModel.ConfirmPublishHandler = _ => Task.FromResult(true);
        _mockService
            .Setup(s => s.PublishListingAsync("listing-removed-stale", null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ListingManagementOperationResult.Failure(
                serviceConflictMessage,
                hasConflictError: true));

        await _viewModel.PublishListingAsync(staleBeforeRefresh);

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.HasError, Is.True);
            Assert.That(_viewModel.ErrorMessage, Is.EqualTo(serviceConflictMessage));
            Assert.That(_viewModel.ErrorMessage, Does.Contain("Refresh My Listings"));
            Assert.That(_viewModel.HasStatusMessage, Is.False);
            Assert.That(_viewModel.Listings[0].ModerationState, Is.EqualTo("Unpublished"));
            Assert.That(_viewModel.Listings[0].IsPubliclyVisible, Is.False);
            Assert.That(_viewModel.PublishedListingsCount, Is.EqualTo(0));
        });
    }

    private static LandlordListingSummaryModel CreateSummary(string id, bool isVerified, bool isPubliclyVisible) => new(
        id,
        "Room near ICTU",
        "10 Z115 Street",
        2_500_000m,
        1_000_000m,
        22,
        "BoardingRoom",
        isPubliclyVisible ? "Available" : "Pending",
        isPubliclyVisible ? "Verified" : "PendingReview",
        isVerified,
        isPubliclyVisible,
        "https://cdn.test/1.jpg",
        3,
        DateTime.UtcNow,
        null,
        21.585,
        105.807);

    private sealed class StubAuthSessionState : IAuthSessionState
    {
        public AuthUser? CurrentUser => new(Guid.NewGuid(), "landlord@example.test", "LANDLORD", "email", true);
        public bool IsAuthenticated => true;
        public bool IsInitialized => true;
        public long SessionEpoch { get; set; } = 1;
        public event EventHandler<AuthUser?>? CurrentUserChanged { add { } remove { } }
        public Task EnsureInitializedAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
