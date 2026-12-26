using System.Globalization;
using System.Net;
using Moq;
using NUnit.Framework;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Core.Localization;
using RoomToRentRadar.Core.Models.Authentication;
using RoomToRentRadar.Infrastructure.Services;
using RoomToRentRadar.Models.RoomDetails;
using RoomToRentRadar.Services.RoomDetails;
using RoomToRentRadar.Services.RoomListings;
using RoomToRentRadar.ViewModels.RoomDetails;

namespace RoomToRentRadarUnitTests;

[TestFixture]
public class RoomDetailViewModelTests
{
    private IFavouritesCoordinator CreateCoordinator(IFavouritesService? favourites = null) =>
        new FavouritesCoordinator(favourites ?? Mock.Of<IFavouritesService>(), _sessionServiceMock.Object);

    private Mock<IRoomDetailService> _serviceMock = null!;
    private Mock<IErrorHandler> _errorHandlerMock = null!;
    private Mock<IAuthenticationSessionService> _sessionServiceMock = null!;
    private RoomDetailViewModel _viewModel = null!;

    [SetUp]
    public void SetUp()
    {
        _serviceMock = new Mock<IRoomDetailService>();
        _errorHandlerMock = new Mock<IErrorHandler>();
        _sessionServiceMock = new Mock<IAuthenticationSessionService>();
        _viewModel = new RoomDetailViewModel(_serviceMock.Object, _errorHandlerMock.Object, _sessionServiceMock.Object, CreateCoordinator(), favouritesService: Mock.Of<IFavouritesService>());
    }

    [Test]
    public void RoomDisplays_WhenLanguageChanges_UseLocalizedFormats()
    {
        var resources = LocalizationResourceManager.Instance;
        var originalCulture = resources.CurrentCulture;
        try
        {
            resources.SetCulture(CultureInfo.GetCultureInfo("en"));
            _viewModel.Room = new RoomDetailModel { Price = 2000000, Deposit = 1000000, Bedrooms = 2, Bathrooms = 1, LastUpdated = new DateTime(2026, 12, 1) };
            var similarRoom = new SimilarRoomModel { Price = 1500000 };
            var similarChanges = new List<string?>();
            similarRoom.PropertyChanged += (_, args) => similarChanges.Add(args.PropertyName);
            var changed = new List<string?>();
            _viewModel.PropertyChanged += (_, args) => changed.Add(args.PropertyName);
            resources.SetCulture(CultureInfo.GetCultureInfo("vi"));

            Assert.That(_viewModel.RoomPriceDisplay, Does.EndWith(" ₫/tháng"));
            Assert.That(_viewModel.RoomDepositDisplay, Does.StartWith("Tiền cọc: "));
            Assert.That(_viewModel.RoomBedroomsDisplay, Is.EqualTo("2 phòng ngủ"));
            Assert.That(_viewModel.RoomBathroomsDisplay, Is.EqualTo("1 phòng tắm"));
            Assert.That(_viewModel.RoomUpdatedDisplay, Is.EqualTo("Cập nhật: 01/12/2026"));
            Assert.That(_viewModel.RoomRatingDisplay, Is.EqualTo("Chưa có đánh giá"));
            Assert.That(_viewModel.LandlordNameDisplay, Is.EqualTo("Không có thông tin chủ trọ"));
            Assert.That(similarRoom.FormattedPrice, Does.EndWith(" ₫/tháng"));
            Assert.That(similarChanges, Does.Contain(nameof(SimilarRoomModel.FormattedPrice)));
            Assert.That(changed, Does.Contain(nameof(RoomDetailViewModel.RoomPriceDisplay)));
            Assert.That(changed, Does.Contain(nameof(RoomDetailViewModel.RoomRatingDisplay)));
        }
        finally
        {
            resources.SetCulture(originalCulture);
        }
    }

    [Test]
    public void BookButtonText_ReflectsRoomAvailabilityAndLanguage()
    {
        var resources = LocalizationResourceManager.Instance;
        var originalCulture = resources.CurrentCulture;
        try
        {
            resources.SetCulture(CultureInfo.GetCultureInfo("vi"));
            var changed = new List<string?>();
            _viewModel.PropertyChanged += (_, args) => changed.Add(args.PropertyName);
            _viewModel.Room = new RoomDetailModel { Status = ListingStatus.Available };
            Assert.That(_viewModel.BookButtonText, Is.EqualTo("Đặt lịch xem phòng"));
            Assert.That(changed, Does.Contain(nameof(RoomDetailViewModel.BookButtonText)));

            _viewModel.Room = new RoomDetailModel { Status = ListingStatus.Rented };
            Assert.That(_viewModel.BookButtonText, Is.EqualTo("Phòng không khả dụng"));
        }
        finally
        {
            resources.SetCulture(originalCulture);
        }
    }

    [Test]
    public async Task SelectDestinationAsync_WhenVietnamese_ShowsLocalizedTravelText()
    {
        var resources = LocalizationResourceManager.Instance;
        var originalCulture = resources.CurrentCulture;
        try
        {
            resources.SetCulture(CultureInfo.GetCultureInfo("vi"));
            var travel = new Mock<ITravelTimeService>();
            travel.Setup(s => s.GetAsync("room-01", 21.5, 105.8, 21.6, 105.9, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new TravelInfo(3.4, 10, false));
            _viewModel = new RoomDetailViewModel(_serviceMock.Object, _errorHandlerMock.Object,
                _sessionServiceMock.Object, CreateCoordinator(), favouritesService: Mock.Of<IFavouritesService>(),
                travelTimeService: travel.Object)
            {
                Room = new RoomDetailModel { Id = "room-01", Latitude = 21.5, Longitude = 105.8 }
            };

            await _viewModel.SelectDestinationAsync(21.6, 105.9);

            Assert.That(_viewModel.DestinationCoordinates, Is.EqualTo("Điểm đến: 21.600000, 105.900000"));
            Assert.That(_viewModel.TravelTimeText, Is.EqualTo("~10 phút lái xe"));
        }
        finally
        {
            resources.SetCulture(originalCulture);
        }
    }

    [Test]
    public async Task SelectDestinationAsync_NotifiesParentBindingsWhenTravelStateChanges()
    {
        var travel = new Mock<ITravelTimeService>();
        travel.Setup(s => s.GetAsync("room-01", 21.5, 105.8, 21.6, 105.9, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new TravelInfo(3.4, 10, false));
        _viewModel = new RoomDetailViewModel(_serviceMock.Object, _errorHandlerMock.Object,
            _sessionServiceMock.Object, CreateCoordinator(), favouritesService: Mock.Of<IFavouritesService>(),
            travelTimeService: travel.Object)
        {
            Room = new RoomDetailModel { Id = "room-01", Latitude = 21.5, Longitude = 105.8 }
        };
        var changed = new List<string?>();
        var changing = new List<string?>();
        _viewModel.PropertyChanged += (_, args) => changed.Add(args.PropertyName);
        _viewModel.PropertyChanging += (_, args) => changing.Add(args.PropertyName);

        await _viewModel.SelectDestinationAsync(21.6, 105.9);

        Assert.That(changed, Does.Contain(nameof(RoomDetailViewModel.DestinationCoordinates)));
        Assert.That(changed, Does.Contain(nameof(RoomDetailViewModel.DistanceText)));
        Assert.That(changed, Does.Contain(nameof(RoomDetailViewModel.IsTravelInfoLoading)));
        Assert.That(changing, Does.Contain(nameof(RoomDetailViewModel.DistanceText)));
    }

    [Test]
    [SetCulture("en-US")]
    public async Task SelectDestinationAsync_UsesRoomAsOriginAndDisplaysSelectedCoordinates()
    {
        var travel = new Mock<ITravelTimeService>();
        travel.Setup(s => s.GetAsync("room-01", 21.5, 105.8, 21.6, 105.9, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new TravelInfo(3.4, 10, false));
        _viewModel = new RoomDetailViewModel(_serviceMock.Object, _errorHandlerMock.Object, _sessionServiceMock.Object, CreateCoordinator(), travelTimeService: travel.Object, favouritesService: Mock.Of<IFavouritesService>())
        {
            Room = new RoomDetailModel { Id = "room-01", Latitude = 21.5, Longitude = 105.8 }
        };

        await _viewModel.SelectDestinationAsync(21.6, 105.9);

        Assert.That(_viewModel.DestinationCoordinates, Is.EqualTo("Destination: 21.600000, 105.900000"));
        Assert.That(_viewModel.DistanceText, Is.EqualTo("3.4 km"));
        Assert.That(_viewModel.TravelTimeText, Is.EqualTo("~10 min driving"));
        travel.VerifyAll();
    }

    [Test]
    [SetCulture("en-US")]
    public async Task SelectDestinationAsync_OlderRequestCompletesLast_KeepsNewestResult()
    {
        var first = new TaskCompletionSource<TravelInfo?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var travel = new Mock<ITravelTimeService>();
        travel.Setup(s => s.GetAsync("room-01", 21.5, 105.8, 21.6, 105.9, It.IsAny<CancellationToken>())).Returns(first.Task);
        travel.Setup(s => s.GetAsync("room-01", 21.5, 105.8, 21.7, 105.9, It.IsAny<CancellationToken>())).ReturnsAsync(new TravelInfo(5, null, true));
        _viewModel = new RoomDetailViewModel(_serviceMock.Object, _errorHandlerMock.Object, _sessionServiceMock.Object, CreateCoordinator(), travelTimeService: travel.Object, favouritesService: Mock.Of<IFavouritesService>())
        {
            Room = new RoomDetailModel { Id = "room-01", Latitude = 21.5, Longitude = 105.8 }
        };

        var oldRequest = _viewModel.SelectDestinationAsync(21.6, 105.9);
        await _viewModel.SelectDestinationAsync(21.7, 105.9);
        first.SetResult(new TravelInfo(3.4, 10, false));
        await oldRequest;

        Assert.That(_viewModel.DestinationCoordinates, Is.EqualTo("Destination: 21.700000, 105.900000"));
        Assert.That(_viewModel.DistanceText, Is.EqualTo("5.0 km"));
        Assert.That(_viewModel.TravelTimeText, Is.EqualTo("Travel time unavailable"));
    }

    [Test]
    public async Task AC1_LoadRoomDetails_ShouldPopulateAllFields()
    {
        // Arrange
        var fakeRoom = new RoomDetailModel
        {
            Id = "room-01",
            Title = "Phòng trọ đẹp",
            Price = 2000000,
            Deposit = 1000000,
            AreaSquareMeters = 25,
            Status = ListingStatus.Available,
            Amenities = [new RoomAmenityModel { Name = "Wifi" }],
            HouseRules = ["Không nuôi chó mèo"]
        };
        _serviceMock.Setup(s => s.GetRoomDetailAsync("room-01", It.IsAny<CancellationToken>()))
            .ReturnsAsync(fakeRoom);

        _viewModel.RoomId = "room-01";

        // Act
        await _viewModel.LoadRoomDetailsAsync();

        // Assert
        Assert.That(_viewModel.Room, Is.Not.Null);
        Assert.That(_viewModel.Room!.Title, Is.EqualTo("Phòng trọ đẹp"));
        Assert.That(_viewModel.IsAvailable, Is.True);
        Assert.That(_viewModel.CanBookOrContact, Is.True);
    }

    [Test]
    public async Task LoadRoomDetailsAsync_WhenUserHasFavourite_RestoresFavouriteButtonState()
    {
        _sessionServiceMock.SetupGet(session => session.IsAuthenticated).Returns(true);
        var favourites = new Mock<IFavouriteIdsReader>();
        favourites.Setup(service => service.GetMyFavouriteIdsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlySet<string>)new HashSet<string>(["room-01"], StringComparer.Ordinal));
        _viewModel = new RoomDetailViewModel(_serviceMock.Object, _errorHandlerMock.Object, _sessionServiceMock.Object, CreateCoordinator(), favouritesService: favourites.Object);
        _serviceMock.Setup(service => service.GetRoomDetailAsync("room-01", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RoomDetailModel { Id = "room-01", Status = ListingStatus.Available });
        _viewModel.RoomId = "room-01";

        await _viewModel.LoadRoomDetailsAsync();

        Assert.That(_viewModel.IsFavorite, Is.True);
    }

    [Test]
    public async Task ToggleFavoriteAsync_WhenAddingFavourite_PersistsAndUpdatesButtonState()
    {
        _sessionServiceMock.SetupGet(session => session.IsAuthenticated).Returns(true);
        var favourites = new Mock<IFavouritesService>();
        favourites.Setup(service => service.GetMyFavouriteIdsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new HashSet<string>());
        _viewModel = new RoomDetailViewModel(_serviceMock.Object, _errorHandlerMock.Object, _sessionServiceMock.Object, CreateCoordinator(favourites.Object), favouritesService: favourites.Object)
        {
            RoomId = SetupFavoriteRoom()
        };

        await _viewModel.LoadRoomDetailsAsync();
        await _viewModel.ToggleFavoriteCommand.ExecuteAsync(null);

        Assert.That(_viewModel.IsFavorite, Is.True);
        favourites.Verify(service => service.AddFavouriteAsync("room-01", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public void FavoriteAccessibilityText_WhenCultureChanges_RaisesPropertyChangedWhileActive()
    {
        var resources = LocalizationResourceManager.Instance;
        var previousCulture = resources.CurrentCulture;
        try
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            resources.SetCulture(new CultureInfo("en"));
            var changedProperties = new List<string?>();
            _viewModel.PropertyChanged += (_, args) => changedProperties.Add(args.PropertyName);

            resources.SetCulture(new CultureInfo("vi"));
            _viewModel.IsFavorite = true;
            resources.SetCulture(new CultureInfo("en"));

            Assert.That(
                changedProperties.Count(name => name == nameof(RoomDetailViewModel.FavoriteAccessibilityText)),
                Is.EqualTo(3));
        }
        finally
        {
            resources.SetCulture(previousCulture);
        }
    }

    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public async Task Undo_AfterRemoval_RestoresOnlyInOriginalSession(bool signedInAgain, bool sameUser)
    {
        var originalUser = new AuthUser(Guid.NewGuid(), "student@example.com", UserRoleConstants.Student, "LOCAL", true);
        _sessionServiceMock.SetupGet(session => session.CurrentUser).Returns(originalUser);
        _sessionServiceMock.SetupGet(session => session.IsAuthenticated).Returns(true);
        _sessionServiceMock.SetupGet(session => session.SessionEpoch).Returns(1);
        var favourites = new Mock<IFavouritesService>();
        favourites.Setup(service => service.GetMyFavouriteIdsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new HashSet<string> { "room-01" });
        var feedback = new Mock<IFavoriteFeedbackService>();
        Func<Task>? undo = null;
        feedback.Setup(service => service.ShowUndoAsync(It.IsAny<string>(), "Undo", It.IsAny<Func<Task>>()))
            .Callback<string, string, Func<Task>>((_, _, action) => undo = action)
            .Returns(Task.CompletedTask);
        _viewModel = new RoomDetailViewModel(
            _serviceMock.Object, _errorHandlerMock.Object, _sessionServiceMock.Object, CreateCoordinator(favourites.Object),
            favouritesService: favourites.Object, favoriteFeedbackService: feedback.Object)
        {
            RoomId = SetupFavoriteRoom()
        };

        await _viewModel.LoadRoomDetailsAsync();
        await _viewModel.ToggleFavoriteCommand.ExecuteAsync(null);
        favourites.Verify(service => service.RemoveFavouriteAsync("room-01", It.IsAny<CancellationToken>()), Times.Once);
        Assert.That(undo, Is.Not.Null);

        if (signedInAgain)
        {
            _sessionServiceMock.SetupGet(session => session.CurrentUser).Returns((AuthUser?)null);
            _sessionServiceMock.SetupGet(session => session.IsAuthenticated).Returns(false);
            _sessionServiceMock.SetupGet(session => session.SessionEpoch).Returns(2);
            var signedInUser = sameUser ? originalUser : originalUser with { Id = Guid.NewGuid() };
            _sessionServiceMock.SetupGet(session => session.CurrentUser).Returns(signedInUser);
            _sessionServiceMock.SetupGet(session => session.IsAuthenticated).Returns(true);
            _sessionServiceMock.SetupGet(session => session.SessionEpoch).Returns(3);
        }

        await undo!();

        favourites.Verify(service => service.AddFavouriteAsync("room-01", It.IsAny<CancellationToken>()),
            signedInAgain ? Times.Never() : Times.Once());
        Assert.That(_viewModel.IsFavorite, Is.EqualTo(!signedInAgain));
    }

    [Test]
    public async Task ToggleFavoriteAsync_WhenUnauthenticated_ShowsInlineFavoriteError()
    {
        var favourites = new Mock<IFavouritesService>();
        _viewModel = new RoomDetailViewModel(_serviceMock.Object, _errorHandlerMock.Object, _sessionServiceMock.Object, CreateCoordinator(favourites.Object), favouritesService: favourites.Object)
        {
            Room = new RoomDetailModel { Id = "room-01", Status = ListingStatus.Available }
        };

        await _viewModel.ToggleFavoriteCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.FavoriteErrorMessage, Is.EqualTo("Sign in to save favorite rooms."));
            Assert.That(_viewModel.HasFavoriteError, Is.True);
        });
    }

    [Test]
    public async Task ToggleFavoriteAsync_WhenApiFails_ShowsInlineFavoriteError()
    {
        _sessionServiceMock.SetupGet(session => session.IsAuthenticated).Returns(true);
        var favourites = new Mock<IFavouritesService>();
        favourites.Setup(service => service.GetMyFavouriteIdsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new HashSet<string>());
        favourites.Setup(service => service.AddFavouriteAsync("room-01", It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("offline"));
        _viewModel = new RoomDetailViewModel(_serviceMock.Object, _errorHandlerMock.Object, _sessionServiceMock.Object, CreateCoordinator(favourites.Object), favouritesService: favourites.Object)
        {
            RoomId = SetupFavoriteRoom()
        };

        await _viewModel.LoadRoomDetailsAsync();
        await _viewModel.ToggleFavoriteCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.FavoriteErrorMessage, Is.EqualTo("Unable to update favorites. Please try again."));
            Assert.That(_viewModel.HasFavoriteError, Is.True);
        });
    }

    [Test]
    public async Task ToggleFavoriteAsync_WhileStatusIsUnknown_WaitsForServerStatusBeforeAllowingRemove()
    {
        _sessionServiceMock.SetupGet(session => session.IsAuthenticated).Returns(true);
        var pendingStatus = new TaskCompletionSource<IReadOnlySet<string>>();
        var favourites = new Mock<IFavouritesService>();
        favourites.Setup(service => service.GetMyFavouriteIdsAsync(It.IsAny<CancellationToken>())).Returns(pendingStatus.Task);
        _viewModel = new RoomDetailViewModel(_serviceMock.Object, _errorHandlerMock.Object, _sessionServiceMock.Object, CreateCoordinator(favourites.Object), favouritesService: favourites.Object)
        {
            RoomId = SetupFavoriteRoom()
        };

        var load = _viewModel.LoadRoomDetailsAsync();
        Assert.That(_viewModel.Room, Is.Not.Null);
        Assert.That(_viewModel.CanToggleFavorite, Is.False);
        await _viewModel.ToggleFavoriteCommand.ExecuteAsync(null);
        favourites.Verify(service => service.AddFavouriteAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        favourites.Verify(service => service.RemoveFavouriteAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);

        pendingStatus.SetResult(new HashSet<string> { "room-01" });
        await load;
        Assert.That(_viewModel.CanToggleFavorite, Is.True);
        await _viewModel.ToggleFavoriteCommand.ExecuteAsync(null);

        favourites.Verify(service => service.RemoveFavouriteAsync("room-01", It.IsAny<CancellationToken>()), Times.Once);
        Assert.That(_viewModel.IsFavorite, Is.False);
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task ToggleFavoriteAsync_WhenStatusRequestFailsOrSessionChanges_BlocksMutation(bool sessionChanged)
    {
        _sessionServiceMock.SetupGet(session => session.IsAuthenticated).Returns(true);
        _sessionServiceMock.SetupGet(session => session.SessionEpoch).Returns(1);
        var pendingStatus = new TaskCompletionSource<IReadOnlySet<string>>();
        var favourites = new Mock<IFavouritesService>();
        favourites.Setup(service => service.GetMyFavouriteIdsAsync(It.IsAny<CancellationToken>())).Returns(pendingStatus.Task);
        _viewModel = new RoomDetailViewModel(_serviceMock.Object, _errorHandlerMock.Object, _sessionServiceMock.Object, CreateCoordinator(favourites.Object), favouritesService: favourites.Object)
        {
            RoomId = SetupFavoriteRoom()
        };

        var load = _viewModel.LoadRoomDetailsAsync();
        if (sessionChanged)
        {
            _sessionServiceMock.SetupGet(session => session.SessionEpoch).Returns(2);
            pendingStatus.SetResult(new HashSet<string> { "room-01" });
        }
        else
        {
            pendingStatus.SetException(new HttpRequestException("offline"));
        }

        await load;
        await _viewModel.ToggleFavoriteCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.CanToggleFavorite, Is.False);
            Assert.That(_viewModel.IsFavorite, Is.False);
            Assert.That(_viewModel.HasFavoriteError, Is.True);
        });
        favourites.Verify(service => service.AddFavouriteAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        favourites.Verify(service => service.RemoveFavouriteAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task LoadRoomDetailsAsync_WhenUndoCompletesDuringStatusLoad_KeepsRestoredFavorite()
    {
        var user = new AuthUser(Guid.NewGuid(), "student@example.com", UserRoleConstants.Student, "LOCAL", true);
        _sessionServiceMock.SetupGet(session => session.CurrentUser).Returns(user);
        _sessionServiceMock.SetupGet(session => session.IsAuthenticated).Returns(true);
        var pendingStatus = new TaskCompletionSource<IReadOnlySet<string>>();
        var favourites = new Mock<IFavouritesService>();
        favourites.SetupSequence(service => service.GetMyFavouriteIdsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new HashSet<string> { "room-01" })
            .Returns(pendingStatus.Task);
        var feedback = new Mock<IFavoriteFeedbackService>();
        Func<Task>? undo = null;
        feedback.Setup(service => service.ShowUndoAsync(It.IsAny<string>(), "Undo", It.IsAny<Func<Task>>()))
            .Callback<string, string, Func<Task>>((_, _, action) => undo = action)
            .Returns(Task.CompletedTask);
        _viewModel = new RoomDetailViewModel(
            _serviceMock.Object, _errorHandlerMock.Object, _sessionServiceMock.Object, CreateCoordinator(favourites.Object),
            favouritesService: favourites.Object, favoriteFeedbackService: feedback.Object)
        {
            RoomId = SetupFavoriteRoom()
        };

        await _viewModel.LoadRoomDetailsAsync();
        await _viewModel.ToggleFavoriteCommand.ExecuteAsync(null);
        Assert.That(undo, Is.Not.Null);

        var load = _viewModel.LoadRoomDetailsAsync();
        Assert.That(load.IsCompleted, Is.False);
        await undo!();
        pendingStatus.SetResult(new HashSet<string>());
        await load;

        Assert.That(_viewModel.IsFavorite, Is.True);
        favourites.Verify(service => service.AddFavouriteAsync("room-01", It.IsAny<CancellationToken>()), Times.Once);
    }

    private string SetupFavoriteRoom()
    {
        const string roomId = "room-01";
        _serviceMock.Setup(service => service.GetRoomDetailAsync(roomId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RoomDetailModel { Id = roomId, Status = ListingStatus.Available });
        return roomId;
    }

    [Test]
    public async Task LoadRoomDetailsAsync_WhenNewLoadStarts_ClearsPreviousRoomBeforeAwaitingApi()
    {
        var pendingRoom = new TaskCompletionSource<RoomDetailModel?>();
        _viewModel.Room = new RoomDetailModel { Id = "previous", Status = ListingStatus.Available };
        _viewModel.RoomId = "next";
        _serviceMock.Setup(service => service.GetRoomDetailAsync("next", It.IsAny<CancellationToken>()))
            .Returns(pendingRoom.Task);

        var loadTask = _viewModel.LoadRoomDetailsAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.Room, Is.Null);
            Assert.That(_viewModel.CanBookOrContact, Is.False);
        });

        pendingRoom.SetResult(new RoomDetailModel { Id = "next", Status = ListingStatus.Available });
        await loadTask;
    }

    [Test]
    public async Task LoadRoomDetailsAsync_WhenSupersededRequestFaults_DoesNotPropagateOrUpdateUi()
    {
        var staleRequest = new TaskCompletionSource<RoomDetailModel?>();
        _serviceMock.Setup(service => service.GetRoomDetailAsync("room-A", It.IsAny<CancellationToken>()))
            .Returns(staleRequest.Task);
        _serviceMock.Setup(service => service.GetRoomDetailAsync("room-B", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RoomDetailModel { Id = "room-B", Status = ListingStatus.Available });

        _viewModel.RoomId = "room-A";
        var firstLoad = _viewModel.LoadRoomDetailsAsync();
        _viewModel.RoomId = "room-B";
        await _viewModel.LoadRoomDetailsAsync();
        staleRequest.SetException(new HttpRequestException("Late failure"));

        await firstLoad;

        Assert.That(_viewModel.Room!.Id, Is.EqualTo("room-B"));
        _errorHandlerMock.Verify(handler => handler.HandleError(It.IsAny<Exception>()), Times.Never);
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task ApplyQueryAttributes_WhenFavoriteStatusLoadIsSuperseded_KeepsNewRoomState(bool returnsDespiteCancellation)
    {
        var previousStatus = new TaskCompletionSource<IReadOnlySet<string>>();
        var previousToken = CancellationToken.None;
        var favourites = new Mock<IFavouritesService>();
        var readCount = 0;
        favourites.Setup(service => service.GetMyFavouriteIdsAsync(It.IsAny<CancellationToken>()))
            .Returns((CancellationToken token) =>
            {
                if (++readCount == 1)
                {
                    previousToken = token;
                    return previousStatus.Task;
                }

                return Task.FromResult<IReadOnlySet<string>>(new HashSet<string> { "room-B" });
            });
        _sessionServiceMock.SetupGet(session => session.IsAuthenticated).Returns(true);
        _viewModel = new RoomDetailViewModel(
            _serviceMock.Object, _errorHandlerMock.Object, _sessionServiceMock.Object, CreateCoordinator(favourites.Object), favouritesService: favourites.Object);
        _serviceMock.Setup(service => service.GetRoomDetailAsync("room-A", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RoomDetailModel { Id = "room-A", SimilarRooms = [new SimilarRoomModel { Id = "similar-A" }] });
        _serviceMock.Setup(service => service.GetRoomDetailAsync("room-B", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RoomDetailModel { Id = "room-B", SimilarRooms = [new SimilarRoomModel { Id = "similar-B" }] });

        _viewModel.ApplyQueryAttributes(new Dictionary<string, object> { ["id"] = "room-A" });
        var previousLoad = _viewModel.LoadRoomDetailsCommand.ExecutionTask!;
        Assert.That(readCount, Is.EqualTo(1));
        Assert.That(previousLoad.IsCompleted, Is.False);

        _viewModel.ApplyQueryAttributes(new Dictionary<string, object> { ["id"] = "room-B" });
        await _viewModel.LoadRoomDetailsCommand.ExecutionTask!;
        Assert.That(previousToken.IsCancellationRequested, Is.True);

        if (returnsDespiteCancellation)
        {
            previousStatus.SetResult(new HashSet<string>());
        }
        else
        {
            previousStatus.SetCanceled(previousToken);
        }

        await previousLoad;

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.Room?.Id, Is.EqualTo("room-B"));
            Assert.That(_viewModel.IsFavorite, Is.True);
            Assert.That(_viewModel.FavoriteErrorMessage, Is.Empty);
            Assert.That(_viewModel.SimilarRooms.Select(room => room.Id), Is.EqualTo(new[] { "similar-B" }));
            Assert.That(_viewModel.IsBusy, Is.False);
        });
        _errorHandlerMock.Verify(handler => handler.HandleError(It.IsAny<Exception>()), Times.Never);
    }

    [Test]
    public async Task AC2_ListingStatusAndLastUpdated_ShouldExposeCorrectProperties()
    {
        // Arrange
        var now = DateTime.Now;
        var fakeRoom = new RoomDetailModel
        {
            Id = "room-02",
            Status = ListingStatus.Rented,
            LastUpdated = now
        };
        _serviceMock.Setup(s => s.GetRoomDetailAsync("room-02", It.IsAny<CancellationToken>()))
            .ReturnsAsync(fakeRoom);

        _viewModel.RoomId = "room-02";

        // Act
        await _viewModel.LoadRoomDetailsAsync();

        // Assert
        Assert.That(_viewModel.IsRented, Is.True);
        Assert.That(_viewModel.IsAvailable, Is.False);
        Assert.That(_viewModel.Room!.LastUpdated, Is.EqualTo(now));
    }

    [Test]
    public async Task AC3_UnavailableOrRentedRoom_ShouldDisableBooking_AndUseSimilarRoomsFromDetailResponse()
    {
        // Arrange
        var fakeRoom = new RoomDetailModel
        {
            Id = "room-03",
            Status = ListingStatus.Unavailable,
            SimilarRooms = []
        };
        var similarRooms = new List<SimilarRoomModel>
        {
            new() { Id = "sim-1", Title = "Phòng thay thế 1", Price = 1500000 }
        };
        fakeRoom.SimilarRooms = similarRooms;

        _serviceMock.Setup(s => s.GetRoomDetailAsync("room-03", It.IsAny<CancellationToken>()))
            .ReturnsAsync(fakeRoom);

        _viewModel.RoomId = "room-03";

        // Act
        await _viewModel.LoadRoomDetailsAsync();

        // Assert
        Assert.That(_viewModel.IsUnavailable, Is.True);
        Assert.That(_viewModel.CanBookOrContact, Is.False, "Phòng unavailable không được cho phép đặt lịch!");
        Assert.That(_viewModel.ShowSimilarRooms, Is.True);
        Assert.That(_viewModel.SimilarRooms.Count, Is.EqualTo(1));
        _serviceMock.Verify(s => s.GetSimilarRoomsAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestCase(null, false)]
    [TestCase(false, false)]
    [TestCase(true, true)]
    public void LandlordContact_ShouldBeVisibleOnlyForVerifiedAccounts(bool? isVerified, bool expectedVisible)
    {
        AuthUser? user = isVerified is bool verified
            ? new AuthUser(Guid.NewGuid(), "student@example.com", UserRoleConstants.Student, "LOCAL", true) { IsVerified = verified }
            : null;
        _sessionServiceMock.SetupGet(session => session.IsAuthenticated).Returns(user is not null);
        _sessionServiceMock.SetupGet(session => session.CurrentUser).Returns(user);
        _viewModel.Room = new RoomDetailModel
        {
            Status = ListingStatus.Available,
            ContactInformation = new ContactInformationApiDto
            {
                ContactPhone = "0987654321",
                ContactZalo = "0987654321"
            }
        };

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.HasLandlordContact, Is.EqualTo(expectedVisible));
            Assert.That(_viewModel.DisplayPhoneNumber == "0987654321", Is.EqualTo(expectedVisible));
            Assert.That(_viewModel.HasLandlordZalo, Is.EqualTo(expectedVisible));
            Assert.That(_viewModel.ShowContactVerificationHint, Is.EqualTo(isVerified == false));
        });
    }

    [Test]
    public void RoomInformation_ShouldRemainVisible_WhenUserIsNotLoggedIn_WhilePhoneRemainsHidden()
    {
        // Arrange
        _sessionServiceMock.SetupGet(s => s.IsAuthenticated).Returns(false);
        _viewModel.Room = new RoomDetailModel
        {
            Title = "Phòng trọ gần ICTU",
            Price = 2_000_000m,
            Status = ListingStatus.Available,
            IsAvailable = true,
            AvailableRoomCount = 2,
            LandlordPhone = "0987654321",
            ContactInformation = new ContactInformationApiDto
            {
                ContactName = "Cô Lan",
                ContactPhone = "0987654321",
                ContactZalo = "0987654321",
                LandlordType = "Owner"
            }
        };

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.HasRoom, Is.True);
            Assert.That(_viewModel.HasAvailabilityDetails, Is.True);
            Assert.That(_viewModel.DisplayPhoneNumber, Is.EqualTo(LocalizationResourceManager.Instance["Room_ContactSignInRequired"]));
            Assert.That(_viewModel.DisplayPhoneNumber, Does.Not.Contain("0987654321"));
            Assert.That(_viewModel.HasLandlordContact, Is.False);
            Assert.That(_viewModel.CanCallLandlord, Is.False);
            Assert.That(_viewModel.RequiresSignInForContact, Is.True);
            Assert.That(_viewModel.ShowCallLandlordButton, Is.False);
            Assert.That(_viewModel.HasLandlordZalo, Is.False);
        });
    }

    [Test]
    public void VerifiedUser_ShouldSeeLandlordPhoneAndZalo_AndEnableCall()
    {
        _sessionServiceMock.SetupGet(s => s.IsAuthenticated).Returns(true);
        _sessionServiceMock.SetupGet(session => session.CurrentUser).Returns(
            new AuthUser(Guid.NewGuid(), "student@example.com", UserRoleConstants.Student, "LOCAL", true) { IsVerified = true });
        _viewModel.Room = new RoomDetailModel
        {
            Status = ListingStatus.Available,
            IsAvailable = true,
            LandlordPhone = "0987654321",
            ContactInformation = new ContactInformationApiDto
            {
                ContactName = "Cô Lan",
                ContactPhone = "0987654321",
                ContactZalo = "0987654321",
                LandlordType = "Owner"
            }
        };

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.DisplayPhoneNumber, Is.EqualTo("0987654321"));
            Assert.That(_viewModel.HasLandlordContact, Is.True);
            Assert.That(_viewModel.CanCallLandlord, Is.True);
            Assert.That(_viewModel.RequiresSignInForContact, Is.False);
            Assert.That(_viewModel.ShowCallLandlordButton, Is.True);
            Assert.That(_viewModel.HasLandlordZalo, Is.True);
            Assert.That(_viewModel.LandlordZaloDisplay, Does.Contain("0987654321"));
            Assert.That(_viewModel.HasLandlordType, Is.True);
        });
    }

    [Test]
    public void HasLandlordContact_WhenSignedInButBackendReturnsMaskedPhone_IsFalse()
    {
        _sessionServiceMock.SetupGet(s => s.IsAuthenticated).Returns(true);
        _sessionServiceMock.SetupGet(session => session.CurrentUser).Returns(
            new AuthUser(Guid.NewGuid(), "student@example.com", UserRoleConstants.Student, "LOCAL", true) { IsVerified = true });
        _viewModel.Room = new RoomDetailModel
        {
            Status = ListingStatus.Available,
            IsAvailable = true,
            LandlordPhone = "*** (Authentication required)"
        };

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.HasLandlordContact, Is.False);
            Assert.That(_viewModel.CanCallLandlord, Is.False);
            Assert.That(_viewModel.DisplayPhoneNumber, Is.EqualTo(LocalizationResourceManager.Instance["G4_RoomStatus_15"]));
        });
    }

    [Test]
    public async Task BookInspectionAsync_WhenUserIsNotAuthenticated_NavigatesToLogin()
    {
        string? navigatedRoute = null;
        _sessionServiceMock.SetupGet(session => session.IsAuthenticated).Returns(false);
        _viewModel = new RoomDetailViewModel(
            _serviceMock.Object,
            _errorHandlerMock.Object,
            _sessionServiceMock.Object, CreateCoordinator(),
            navigateAsync: route =>
            {
                navigatedRoute = route;
                return Task.CompletedTask;
            }, favouritesService: Mock.Of<IFavouritesService>())
        {
            Room = new RoomDetailModel { Status = ListingStatus.Available }
        };

        await _viewModel.BookInspectionAsync();

        Assert.That(navigatedRoute, Is.EqualTo("//auth/login"));
    }

    [Test]
    public async Task LoadRoomDetailsAsync_WhenRoomIsNotFound_ClearsPreviousSimilarRooms()
    {
        _viewModel.Room = new RoomDetailModel { Id = "previous-room" };
        _viewModel.SimilarRooms = [new SimilarRoomModel { Id = "previous-similar" }];
        _serviceMock.Setup(service => service.GetRoomDetailAsync("missing-room", It.IsAny<CancellationToken>()))
            .ReturnsAsync((RoomDetailModel?)null);
        _viewModel.RoomId = "missing-room";

        await _viewModel.LoadRoomDetailsAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.Room, Is.Null);
            Assert.That(_viewModel.SimilarRooms, Is.Empty);
            Assert.That(_viewModel.IsNotFound, Is.True);
            Assert.That(_viewModel.HasLoadError, Is.False);
        });
    }

    [Test]
    public async Task ApplyQueryAttributes_WhenDirectLinkTargetsRemovedListing_ShowsNotFoundAndDisablesActions()
    {
        const string removedRoomId = "room-removed-direct-link";
        _sessionServiceMock.SetupGet(s => s.IsAuthenticated).Returns(true);
        _sessionServiceMock.SetupGet(s => s.CurrentUser).Returns(
            new AuthUser(Guid.NewGuid(), "student.t145@ictu.edu.vn", "STUDENT", "email", true));
        _serviceMock
            .Setup(service => service.GetRoomDetailAsync(removedRoomId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((RoomDetailModel?)null);

        _viewModel.ApplyQueryAttributes(new Dictionary<string, object> { ["id"] = removedRoomId });
        Assert.That(_viewModel.LoadRoomDetailsCommand.ExecutionTask, Is.Not.Null);
        await _viewModel.LoadRoomDetailsCommand.ExecutionTask!;

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.RoomId, Is.EqualTo(removedRoomId));
            Assert.That(_viewModel.Room, Is.Null);
            Assert.That(_viewModel.HasRoom, Is.False);
            Assert.That(_viewModel.IsNotFound, Is.True);
            Assert.That(_viewModel.HasLoadError, Is.False);
            Assert.That(_viewModel.IsLoadStateVisible, Is.True);
            Assert.That(_viewModel.StatusMessage, Is.Not.Null.And.Not.Empty);
            Assert.That(_viewModel.SimilarRooms, Is.Empty);
            Assert.That(_viewModel.CanBookOrContact, Is.False);
            Assert.That(_viewModel.CanToggleFavorite, Is.False);
            Assert.That(_viewModel.CanReportListing, Is.False);
            Assert.That(_viewModel.CanAddToComparison, Is.False);
            Assert.That(_viewModel.CanStartDeposit, Is.False);
        });
        _errorHandlerMock.Verify(handler => handler.HandleError(It.IsAny<Exception>()), Times.Never);
    }

    [Test]
    public async Task ApplyQueryAttributes_WhenDirectLinkReceivesHttp404Exception_ShowsNotFoundAndDisablesActions()
    {
        const string removedRoomId = "room-removed-direct-link-404";
        _sessionServiceMock.SetupGet(s => s.IsAuthenticated).Returns(true);
        _sessionServiceMock.SetupGet(s => s.CurrentUser).Returns(
            new AuthUser(Guid.NewGuid(), "student.t145@ictu.edu.vn", "STUDENT", "email", true));
        _serviceMock
            .Setup(service => service.GetRoomDetailAsync(removedRoomId, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("Room not found", null, HttpStatusCode.NotFound));

        _viewModel.ApplyQueryAttributes(new Dictionary<string, object> { ["id"] = removedRoomId });
        Assert.That(_viewModel.LoadRoomDetailsCommand.ExecutionTask, Is.Not.Null);
        await _viewModel.LoadRoomDetailsCommand.ExecutionTask!;

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.RoomId, Is.EqualTo(removedRoomId));
            Assert.That(_viewModel.Room, Is.Null);
            Assert.That(_viewModel.HasRoom, Is.False);
            Assert.That(_viewModel.IsNotFound, Is.True);
            Assert.That(_viewModel.HasLoadError, Is.False);
            Assert.That(_viewModel.IsLoadStateVisible, Is.True);
            Assert.That(_viewModel.StatusMessage, Is.Not.Null.And.Not.Empty);
            Assert.That(_viewModel.SimilarRooms, Is.Empty);
            Assert.That(_viewModel.CanBookOrContact, Is.False);
            Assert.That(_viewModel.CanToggleFavorite, Is.False);
            Assert.That(_viewModel.CanReportListing, Is.False);
            Assert.That(_viewModel.CanAddToComparison, Is.False);
            Assert.That(_viewModel.CanStartDeposit, Is.False);
        });
        _errorHandlerMock.Verify(handler => handler.HandleError(It.IsAny<Exception>()), Times.Never);
    }

    [Test]
    public async Task LoadRoomDetailsAsync_WhenExpiredSessionRetriesAnonymouslyAndReceivesHttp404_ShowsNotFoundWithoutLoadError()
    {
        const string removedRoomId = "room-removed-retry-404";
        var isAuthenticated = true;
        var callCount = 0;

        _sessionServiceMock.SetupGet(s => s.IsAuthenticated).Returns(() => isAuthenticated);
        _sessionServiceMock.SetupGet(s => s.CurrentUser).Returns(() =>
            isAuthenticated ? new AuthUser(Guid.NewGuid(), "student.t145@ictu.edu.vn", "STUDENT", "email", true) : null);
        _serviceMock
            .Setup(service => service.GetRoomDetailAsync(removedRoomId, It.IsAny<CancellationToken>()))
            .Returns<string, CancellationToken>((_, _) =>
            {
                callCount++;
                if (callCount == 1)
                {
                    isAuthenticated = false;
                    return Task.FromException<RoomDetailModel?>(
                        new HttpRequestException("Unauthorized", null, HttpStatusCode.Unauthorized));
                }

                return Task.FromException<RoomDetailModel?>(
                    new HttpRequestException("Room not found", null, HttpStatusCode.NotFound));
            });

        _viewModel.RoomId = removedRoomId;
        await _viewModel.LoadRoomDetailsAsync();

        Assert.Multiple(() =>
        {
            Assert.That(callCount, Is.EqualTo(2));
            Assert.That(_viewModel.Room, Is.Null);
            Assert.That(_viewModel.HasRoom, Is.False);
            Assert.That(_viewModel.IsNotFound, Is.True);
            Assert.That(_viewModel.HasLoadError, Is.False);
            Assert.That(_viewModel.IsLoadStateVisible, Is.True);
            Assert.That(_viewModel.StatusMessage, Is.Not.Null.And.Not.Empty);
            Assert.That(_viewModel.CanBookOrContact, Is.False);
            Assert.That(_viewModel.CanToggleFavorite, Is.False);
            Assert.That(_viewModel.CanReportListing, Is.False);
            Assert.That(_viewModel.CanAddToComparison, Is.False);
            Assert.That(_viewModel.CanStartDeposit, Is.False);
        });
        _errorHandlerMock.Verify(handler => handler.HandleError(It.IsAny<Exception>()), Times.Never);
    }

    [Test]
    public async Task LoadRoomDetailsAsync_WhenLoadingFails_ClearsPreviousSimilarRooms()
    {
        _viewModel.Room = new RoomDetailModel { Id = "previous-room" };
        _viewModel.SimilarRooms = [new SimilarRoomModel { Id = "previous-similar" }];
        _serviceMock.Setup(service => service.GetRoomDetailAsync("failed-room", It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("Network failure"));
        _viewModel.RoomId = "failed-room";

        await _viewModel.LoadRoomDetailsAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.Room, Is.Null);
            Assert.That(_viewModel.SimilarRooms, Is.Empty);
            Assert.That(_viewModel.IsNotFound, Is.False);
            Assert.That(_viewModel.HasLoadError, Is.True);
        });
        _errorHandlerMock.Verify(handler => handler.HandleError(It.IsAny<HttpRequestException>()), Times.Once);
    }

    [Test]
    public async Task ApplyQueryAttributes_WhenNavigatingToSameRoomAndNotBusy_RefreshesRoomDetails()
    {
        var initialRoom = new RoomDetailModel { Id = "room-01", Title = "Initial Title", Status = ListingStatus.Available };
        var updatedRoom = new RoomDetailModel { Id = "room-01", Title = "Updated Title", Status = ListingStatus.Available };

        _serviceMock.SetupSequence(service => service.GetRoomDetailAsync("room-01", It.IsAny<CancellationToken>()))
            .ReturnsAsync(initialRoom)
            .ReturnsAsync(updatedRoom);

        _viewModel.ApplyQueryAttributes(new Dictionary<string, object> { ["id"] = "room-01" });
        await _viewModel.LoadRoomDetailsCommand.ExecutionTask!;
        Assert.That(_viewModel.Room!.Title, Is.EqualTo("Initial Title"));

        // Reopen same room when not busy -> should refresh
        _viewModel.ApplyQueryAttributes(new Dictionary<string, object> { ["id"] = "room-01" });
        await _viewModel.LoadRoomDetailsCommand.ExecutionTask!;

        Assert.That(_viewModel.Room!.Title, Is.EqualTo("Updated Title"));
        _serviceMock.Verify(service => service.GetRoomDetailAsync("room-01", It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Test]
    public void ApplyQueryAttributes_WhenNavigatingToSameRoomAndIsBusy_DoesNotDuplicateRequest()
    {
        _viewModel.RoomId = "room-01";
        _viewModel.IsBusy = true;

        _viewModel.ApplyQueryAttributes(new Dictionary<string, object> { ["id"] = "room-01" });

        _serviceMock.Verify(service => service.GetRoomDetailAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task LoadRoomDetailsAsync_WhenRoomIdIsWhitespace_ClearsPreviousRoomAndSimilarRooms()
    {
        _viewModel.Room = new RoomDetailModel { Id = "previous-room", Title = "Old Room" };
        _viewModel.SimilarRooms = [new SimilarRoomModel { Id = "previous-similar" }];
        _viewModel.RoomId = "   ";

        await _viewModel.LoadRoomDetailsAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.IsBusy, Is.False);
            Assert.That(_viewModel.Room, Is.Null);
            Assert.That(_viewModel.SimilarRooms, Is.Empty);
            Assert.That(_viewModel.IsNotFound, Is.True);
            Assert.That(_viewModel.StatusMessage, Is.EqualTo("A room ID is required."));
            Assert.That(_viewModel.HasRoom, Is.False);
        });
    }

    [Test]
    public async Task ApplyQueryAttributes_WhenNavigatingToEmptyIdWhileLoading_CancelsRequestAndResetsIsBusy()
    {
        var roomATcs = new TaskCompletionSource<RoomDetailModel?>();

        _serviceMock.Setup(service => service.GetRoomDetailAsync("room-A", It.IsAny<CancellationToken>()))
            .Returns<string, CancellationToken>(async (id, token) =>
            {
                using var reg = token.Register(() => roomATcs.TrySetCanceled(token));
                return await roomATcs.Task;
            });

        // 1. Navigate to Room A (starts loading -> IsBusy = true)
        _viewModel.ApplyQueryAttributes(new Dictionary<string, object> { ["id"] = "room-A" });
        Assert.That(_viewModel.IsBusy, Is.True);

        // 2. Navigate to empty ID while Room A is loading
        _viewModel.ApplyQueryAttributes(new Dictionary<string, object> { ["id"] = string.Empty });

        // Wait for execution task
        await _viewModel.LoadRoomDetailsCommand.ExecutionTask!;

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.IsBusy, Is.False, "IsBusy must be reset to false when navigating to empty ID");
            Assert.That(_viewModel.Room, Is.Null);
            Assert.That(_viewModel.IsNotFound, Is.True);
            Assert.That(_viewModel.StatusMessage, Is.EqualTo("A room ID is required."));
        });
    }

    [Test]
    public async Task ApplyQueryAttributes_WhenSwitchingRoomsWhileFirstIsLoading_CancelsFirstAndLoadsSecond()
    {
        var roomATcs = new TaskCompletionSource<RoomDetailModel?>();
        var roomB = new RoomDetailModel { Id = "room-B", Title = "Room B Title", Status = ListingStatus.Available };

        _serviceMock.Setup(service => service.GetRoomDetailAsync("room-A", It.IsAny<CancellationToken>()))
            .Returns<string, CancellationToken>(async (id, token) =>
            {
                using var reg = token.Register(() => roomATcs.TrySetCanceled(token));
                return await roomATcs.Task;
            });

        _serviceMock.Setup(service => service.GetRoomDetailAsync("room-B", It.IsAny<CancellationToken>()))
            .ReturnsAsync(roomB);

        // 1. Navigate to Room A (starts loading)
        _viewModel.ApplyQueryAttributes(new Dictionary<string, object> { ["id"] = "room-A" });
        Assert.That(_viewModel.IsBusy, Is.True);
        Assert.That(_viewModel.RoomId, Is.EqualTo("room-A"));

        // 2. Navigate to Room B while Room A is still loading
        _viewModel.ApplyQueryAttributes(new Dictionary<string, object> { ["id"] = "room-B" });
        Assert.That(_viewModel.RoomId, Is.EqualTo("room-B"));

        // Wait for latest execution task
        await _viewModel.LoadRoomDetailsCommand.ExecutionTask!;

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.Room, Is.Not.Null);
            Assert.That(_viewModel.Room!.Id, Is.EqualTo("room-B"));
            Assert.That(_viewModel.Room.Title, Is.EqualTo("Room B Title"));
            Assert.That(_viewModel.IsBusy, Is.False);
        });
    }

    [Test]
    public async Task BookInspectionAsync_WhenUserIsAuthenticated_DisplaysComingSoonAlert()
    {
        var alerts = new List<(string Title, string Message, string Accept, string? Cancel)>();
        _sessionServiceMock.SetupGet(session => session.IsAuthenticated).Returns(true);

        _viewModel = new RoomDetailViewModel(
            _serviceMock.Object,
            _errorHandlerMock.Object,
            _sessionServiceMock.Object, CreateCoordinator(),
            navigateAsync: null,
            displayAlertAsync: (title, message, accept, cancel) =>
            {
                alerts.Add((title, message, accept, cancel));
                return Task.FromResult(true);
            }, favouritesService: Mock.Of<IFavouritesService>())
        {
            Room = new RoomDetailModel { Id = "room-01", Title = "Cozy Studio", Status = ListingStatus.Available }
        };

        await _viewModel.BookInspectionAsync();

        Assert.Multiple(() =>
        {
            Assert.That(alerts, Has.Count.EqualTo(1));
            Assert.That(alerts[0].Title, Is.EqualTo("Coming Soon"));
            Assert.That(alerts[0].Message, Is.EqualTo("Viewing appointment scheduling is not available yet."));
            Assert.That(alerts[0].Accept, Is.EqualTo("OK"));
            Assert.That(alerts[0].Cancel, Is.Null);
        });
    }

    [Test]
    public async Task LoadRoomDetails_WithStructuredHouseRules_ShouldPopulateRulesAndVersion()
    {
        var ownerId = Guid.NewGuid();
        var fakeRoom = new RoomDetailModel
        {
            Id = "room-11",
            Title = "Phòng trọ mới",
            Status = ListingStatus.Available,
            StructuredHouseRules = new RoomHouseRulesModel
            {
                RoomId = "room-11",
                LandlordId = ownerId,
                Version = 2,
                QuietHours = "22:00 - 06:00",
                GuestPolicy = "No overnight guests",
                CookingRules = "Electric cooker only",
                ParkingRules = "1 motorbike included",
                AdditionalRules = ["No pets"],
                IsLegacyFallback = false
            }
        };
        _serviceMock.Setup(s => s.GetRoomDetailAsync("room-11", It.IsAny<CancellationToken>())).ReturnsAsync(fakeRoom);

        _viewModel.RoomId = "room-11";
        await _viewModel.LoadRoomDetailsAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.HasStructuredHouseRules, Is.True);
            Assert.That(_viewModel.HouseRulesVersionText, Is.EqualTo("v2"));
            Assert.That(_viewModel.HouseRules!.QuietHours, Is.EqualTo("22:00 - 06:00"));
        });
    }

    [Test]
    public void CanEditHouseRules_ShouldBeTrueOnlyForOwnerLandlord()
    {
        var ownerId = Guid.NewGuid();
        var otherId = Guid.NewGuid();

        _viewModel.Room = new RoomDetailModel { Id = "room-11", Status = ListingStatus.Available };
        _viewModel.HouseRules = new RoomHouseRulesModel { RoomId = "room-11", LandlordId = ownerId, Version = 1 };

        _sessionServiceMock.SetupGet(s => s.CurrentUser).Returns(new RoomToRentRadar.Core.Models.Authentication.AuthUser(ownerId, "s@ictu.edu.vn", "STUDENT", "local", true));
        Assert.That(_viewModel.CanEditHouseRules, Is.False);

        _sessionServiceMock.SetupGet(s => s.CurrentUser).Returns(new RoomToRentRadar.Core.Models.Authentication.AuthUser(otherId, "l2@ictu.edu.vn", "LANDLORD", "local", true));
        Assert.That(_viewModel.CanEditHouseRules, Is.False);

        _sessionServiceMock.SetupGet(s => s.CurrentUser).Returns(new RoomToRentRadar.Core.Models.Authentication.AuthUser(ownerId, "l1@ictu.edu.vn", "LANDLORD", "local", true));
        Assert.That(_viewModel.CanEditHouseRules, Is.True);

        _sessionServiceMock.SetupGet(s => s.CurrentUser).Returns(new RoomToRentRadar.Core.Models.Authentication.AuthUser(otherId, "admin@ictu.edu.vn", "ADMIN", "local", true));
        Assert.That(_viewModel.CanEditHouseRules, Is.False);
    }

    [Test]
    public async Task SaveHouseRules_WhenMissingRequiredField_ShouldSetErrorWithoutCallingService()
    {
        var ownerId = Guid.NewGuid();
        _sessionServiceMock.SetupGet(s => s.CurrentUser).Returns(new RoomToRentRadar.Core.Models.Authentication.AuthUser(ownerId, "l@ictu.edu.vn", "LANDLORD", "local", true));
        _viewModel.Room = new RoomDetailModel { Id = "room-11", Status = ListingStatus.Available };
        _viewModel.HouseRules = new RoomHouseRulesModel { RoomId = "room-11", LandlordId = ownerId, Version = 1 };

        _viewModel.EditQuietHours = "";
        _viewModel.EditGuestPolicy = "Allowed";
        _viewModel.EditCookingRules = "Allowed";
        _viewModel.EditParkingRules = "1 bike";

        await _viewModel.SaveHouseRulesAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.HasHouseRulesEditError, Is.True);
            _serviceMock.Verify(s => s.UpdateHouseRulesAsync(It.IsAny<string>(), It.IsAny<UpdateHouseRulesApiRequest>(), It.IsAny<CancellationToken>()), Times.Never);
        });
    }

    [Test]
    public async Task SaveHouseRules_WhenValid_ShouldUpdateHouseRulesAndVersion()
    {
        var ownerId = Guid.NewGuid();
        _sessionServiceMock.SetupGet(s => s.CurrentUser).Returns(new RoomToRentRadar.Core.Models.Authentication.AuthUser(ownerId, "l@ictu.edu.vn", "LANDLORD", "local", true));

        var vm = new RoomDetailViewModel(
            _serviceMock.Object,
            _errorHandlerMock.Object,
            _sessionServiceMock.Object,
            CreateCoordinator(),
            favouritesService: Mock.Of<IFavouritesService>(),
            displayAlertAsync: (_, _, _, _) => Task.FromResult(true))
        {
            Room = new RoomDetailModel { Id = "room-11", Status = ListingStatus.Available },
            HouseRules = new RoomHouseRulesModel { RoomId = "room-11", LandlordId = ownerId, Version = 1 }
        };

        vm.EditQuietHours = "23:00 - 06:00";
        vm.EditGuestPolicy = "Until 22:00";
        vm.EditCookingRules = "Electric only";
        vm.EditParkingRules = "1 bike";
        vm.EditAdditionalRulesText = "No pets";
        vm.EditChangeNote = "Updated quiet hours";

        var updatedModel = new RoomHouseRulesModel
        {
            RoomId = "room-11",
            LandlordId = ownerId,
            Version = 2,
            QuietHours = "23:00 - 06:00",
            GuestPolicy = "Until 22:00",
            CookingRules = "Electric only",
            ParkingRules = "1 bike",
            AdditionalRules = ["No pets"],
            IsLegacyFallback = false
        };

        _serviceMock
            .Setup(s => s.UpdateHouseRulesAsync("room-11", It.Is<UpdateHouseRulesApiRequest>(r => r.ExpectedVersion == 1), It.IsAny<CancellationToken>()))
            .ReturnsAsync(updatedModel);

        await vm.SaveHouseRulesAsync();

        Assert.Multiple(() =>
        {
            Assert.That(vm.HouseRules!.Version, Is.EqualTo(2));
            Assert.That(vm.HouseRulesVersionText, Is.EqualTo("v2"));
            Assert.That(vm.IsEditHouseRulesVisible, Is.False);
        });
    }

    [Test]
    public async Task OpenHouseRulesHistory_ShouldLoadVersions()
    {
        _viewModel.Room = new RoomDetailModel { Id = "room-11", Status = ListingStatus.Available };
        _serviceMock.Setup(s => s.GetHouseRulesHistoryAsync("room-11", It.IsAny<CancellationToken>()))
            .ReturnsAsync([
                new HouseRulesVersionModel { RoomId = "room-11", Version = 2, QuietHours = "23:00" },
                new HouseRulesVersionModel { RoomId = "room-11", Version = 1, QuietHours = "22:00" }
            ]);

        await _viewModel.OpenHouseRulesHistoryAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.IsHouseRulesHistoryVisible, Is.True);
            Assert.That(_viewModel.HasHouseRulesHistory, Is.True);
            Assert.That(_viewModel.HouseRulesHistory, Has.Count.EqualTo(2));
        });
    }

    [Test]
    public void CurrentUserChanged_ShouldNotifyCanEditHouseRules()
    {
        var changedProps = new List<string?>();
        _viewModel.PropertyChanged += (_, e) => changedProps.Add(e.PropertyName);

        _sessionServiceMock.Raise(
            s => s.CurrentUserChanged += null,
            _sessionServiceMock.Object,
            new RoomToRentRadar.Core.Models.Authentication.AuthUser(Guid.NewGuid(), "l@ictu.edu.vn", "LANDLORD", "local", true));

        Assert.That(changedProps, Does.Contain(nameof(RoomDetailViewModel.CanEditHouseRules)));
    }

    [Test]
    public async Task SaveHouseRules_WhenConflict409Occurs_ShouldShowFriendlyErrorWithoutDoublePopup()
    {
        var ownerId = Guid.NewGuid();
        _sessionServiceMock.SetupGet(s => s.CurrentUser).Returns(new RoomToRentRadar.Core.Models.Authentication.AuthUser(ownerId, "l@ictu.edu.vn", "LANDLORD", "local", true));
        _viewModel.Room = new RoomDetailModel { Id = "room-11", Status = ListingStatus.Available };
        _viewModel.HouseRules = new RoomHouseRulesModel { RoomId = "room-11", LandlordId = ownerId, Version = 1 };

        _viewModel.EditQuietHours = "23:00";
        _viewModel.EditGuestPolicy = "Allowed";
        _viewModel.EditCookingRules = "Allowed";
        _viewModel.EditParkingRules = "1 bike";

        _serviceMock
            .Setup(s => s.UpdateHouseRulesAsync("room-11", It.IsAny<UpdateHouseRulesApiRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("409 Conflict"));

        await _viewModel.SaveHouseRulesAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.HasHouseRulesEditError, Is.True);
            Assert.That(_viewModel.HouseRulesEditError, Does.Contain("another session"));
            _errorHandlerMock.Verify(e => e.HandleError(It.IsAny<Exception>()), Times.Never);
        });
    }

    [Test]
    public async Task ReportListingAsync_WhenUnauthenticated_PromptsAndNavigatesToAuth()
    {
        var navigatedRoutes = new List<string>();
        _sessionServiceMock.SetupGet(session => session.IsAuthenticated).Returns(false);

        _viewModel = new RoomDetailViewModel(
            _serviceMock.Object,
            _errorHandlerMock.Object,
            _sessionServiceMock.Object, CreateCoordinator(),
            navigateAsync: route =>
            {
                navigatedRoutes.Add(route);
                return Task.CompletedTask;
            },
            displayAlertAsync: (_, _, _, _) => Task.FromResult(true), favouritesService: Mock.Of<IFavouritesService>())
        {
            Room = new RoomDetailModel { Id = "room-01", Title = "Cozy Studio", Status = ListingStatus.Available }
        };

        await _viewModel.ReportListingAsync();

        Assert.That(navigatedRoutes, Is.EqualTo(new[] { $"//{RoomToRentRadar.Core.Constants.AppRoutes.Login}" }));
    }

    [Test]
    public async Task ReportListingAsync_WhenDialogCancelled_DoesNotSubmitReport()
    {
        _sessionServiceMock.SetupGet(session => session.IsAuthenticated).Returns(true);
        var reportService = new Mock<IListingReportService>();

        _viewModel = new RoomDetailViewModel(
            _serviceMock.Object,
            _errorHandlerMock.Object,
            _sessionServiceMock.Object, CreateCoordinator(),
            listingReportService: reportService.Object,
            openReportDialogAsync: (_, _) => Task.FromResult<ReportListingDialogResult?>(null), favouritesService: Mock.Of<IFavouritesService>())
        {
            Room = new RoomDetailModel { Id = "room-01", Title = "Cozy Studio", Status = ListingStatus.Available }
        };

        await _viewModel.ReportListingAsync();

        reportService.Verify(
            s => s.SubmitReportAsync(It.IsAny<string>(), It.IsAny<ReportReasonCode>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()),
            Times.Never);
        Assert.That(_viewModel.HasSubmittedReport, Is.False);
    }

    [Test]
    public async Task ReportListingAsync_WhenSubmittedSuccessfully_MarksReportedAndShowsConfirmationToast()
    {
        _sessionServiceMock.SetupGet(session => session.IsAuthenticated).Returns(true);
        var reportService = new Mock<IListingReportService>();
        reportService
            .Setup(s => s.SubmitReportAsync("room-01", ReportReasonCode.InaccurateInfo, "Wrong price", It.IsAny<CancellationToken>()))
            .ReturnsAsync(SubmitListingReportResult.Success("rep-01", "Pending", DateTimeOffset.UtcNow));

        var feedback = new Mock<IFavoriteFeedbackService>();

        _viewModel = new RoomDetailViewModel(
            _serviceMock.Object,
            _errorHandlerMock.Object,
            _sessionServiceMock.Object, CreateCoordinator(),
            favoriteFeedbackService: feedback.Object,
            listingReportService: reportService.Object,
            openReportDialogAsync: (_, _) => Task.FromResult<ReportListingDialogResult?>(
                new ReportListingDialogResult(ReportReasonCode.InaccurateInfo, "Wrong price")), favouritesService: Mock.Of<IFavouritesService>())
        {
            Room = new RoomDetailModel { Id = "room-01", Title = "Cozy Studio", Status = ListingStatus.Available }
        };

        await _viewModel.ReportListingAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.HasSubmittedReport, Is.True);
            Assert.That(_viewModel.CanReportListing, Is.False);
            Assert.That(_viewModel.IsReportSubmitting, Is.False);
        });
        feedback.Verify(
            f => f.ShowMessageAsync("Thank you. Your report has been submitted for moderation review."),
            Times.Once);
    }

    [Test]
    public async Task ReportListingAsync_WhenDuplicate_MarksReportedAndShowsDuplicateFeedback()
    {
        _sessionServiceMock.SetupGet(session => session.IsAuthenticated).Returns(true);
        var reportService = new Mock<IListingReportService>();
        reportService
            .Setup(s => s.SubmitReportAsync("room-01", ReportReasonCode.DuplicateListing, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(SubmitListingReportResult.Failure("You have already reported this listing.", isDuplicate: true));

        var feedback = new Mock<IFavoriteFeedbackService>();

        _viewModel = new RoomDetailViewModel(
            _serviceMock.Object,
            _errorHandlerMock.Object,
            _sessionServiceMock.Object, CreateCoordinator(),
            favoriteFeedbackService: feedback.Object,
            listingReportService: reportService.Object,
            openReportDialogAsync: (_, _) => Task.FromResult<ReportListingDialogResult?>(
                new ReportListingDialogResult(ReportReasonCode.DuplicateListing, null)), favouritesService: Mock.Of<IFavouritesService>())
        {
            Room = new RoomDetailModel { Id = "room-01", Title = "Cozy Studio", Status = ListingStatus.Available }
        };

        await _viewModel.ReportListingAsync();

        Assert.That(_viewModel.HasSubmittedReport, Is.True);
        feedback.Verify(f => f.ShowMessageAsync("You have already reported this listing."), Times.Once);
    }

    [Test]
    public async Task SaveHouseRules_WhenLegacyFallback_SendsExpectedVersionZero()
    {
        var ownerId = Guid.NewGuid();
        _sessionServiceMock.SetupGet(s => s.CurrentUser)
            .Returns(new RoomToRentRadar.Core.Models.Authentication.AuthUser(ownerId, "l@ictu.edu.vn", "LANDLORD", "local", true));

        UpdateHouseRulesApiRequest? capturedRequest = null;
        _serviceMock
            .Setup(s => s.UpdateHouseRulesAsync("room-legacy", It.IsAny<UpdateHouseRulesApiRequest>(), It.IsAny<CancellationToken>()))
            .Callback<string, UpdateHouseRulesApiRequest, CancellationToken>((_, req, _) => capturedRequest = req)
            .ReturnsAsync(new RoomHouseRulesModel
            {
                RoomId = "room-legacy",
                LandlordId = ownerId,
                Version = 1,
                QuietHours = "22:00 - 06:00",
                GuestPolicy = "No guests",
                CookingRules = "Electric only",
                ParkingRules = "1 bike"
            });

        _viewModel = new RoomDetailViewModel(
            _serviceMock.Object,
            _errorHandlerMock.Object,
            _sessionServiceMock.Object,
            CreateCoordinator(),
            favouritesService: Mock.Of<IFavouritesService>(),
            displayAlertAsync: (_, _, _, _) => Task.FromResult(false))
        {
            Room = new RoomDetailModel { Id = "room-legacy", Status = ListingStatus.Available },
            HouseRules = new RoomHouseRulesModel { RoomId = "room-legacy", LandlordId = ownerId, Version = 0, IsLegacyFallback = true },
            EditQuietHours = "22:00 - 06:00",
            EditGuestPolicy = "No guests",
            EditCookingRules = "Electric only",
            EditParkingRules = "1 bike",
            IsEditHouseRulesVisible = true
        };

        await _viewModel.SaveHouseRulesAsync();

        Assert.Multiple(() =>
        {
            Assert.That(capturedRequest, Is.Not.Null);
            Assert.That(capturedRequest!.ExpectedVersion, Is.EqualTo(0));
            Assert.That(_viewModel.HouseRules!.Version, Is.EqualTo(1));
            Assert.That(_viewModel.IsEditHouseRulesVisible, Is.False);
        });
    }

    [Test]
    public async Task SaveHouseRules_WhenServiceReturnsNull_ShowsErrorKeepsEditorOpenAndSkipsSuccessAlert()
    {
        var ownerId = Guid.NewGuid();
        _sessionServiceMock.SetupGet(s => s.CurrentUser)
            .Returns(new RoomToRentRadar.Core.Models.Authentication.AuthUser(ownerId, "l@ictu.edu.vn", "LANDLORD", "local", true));

        var alertCalled = false;
        _serviceMock
            .Setup(s => s.UpdateHouseRulesAsync("room-11", It.IsAny<UpdateHouseRulesApiRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((RoomHouseRulesModel?)null);

        _viewModel = new RoomDetailViewModel(
            _serviceMock.Object,
            _errorHandlerMock.Object,
            _sessionServiceMock.Object,
            CreateCoordinator(),
            favouritesService: Mock.Of<IFavouritesService>(),
            displayAlertAsync: (_, _, _, _) =>
            {
                alertCalled = true;
                return Task.FromResult(false);
            })
        {
            Room = new RoomDetailModel { Id = "room-11", Status = ListingStatus.Available },
            HouseRules = new RoomHouseRulesModel { RoomId = "room-11", LandlordId = ownerId, Version = 1 },
            EditQuietHours = "22:00 - 06:00",
            EditGuestPolicy = "No guests",
            EditCookingRules = "Electric only",
            EditParkingRules = "1 bike",
            IsEditHouseRulesVisible = true
        };

        await _viewModel.SaveHouseRulesAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.IsEditHouseRulesVisible, Is.True);
            Assert.That(_viewModel.HasHouseRulesEditError, Is.True);
            Assert.That(alertCalled, Is.False);
        });
    }

    [Test]
    public async Task LoadRoomDetails_WhenStaleHouseRulesResponseArrives_DoesNotOverwriteNewRoom()
    {
        var roomATcs = new TaskCompletionSource<RoomHouseRulesModel?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var roomAStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        _serviceMock.Setup(s => s.GetRoomDetailAsync("room-A", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RoomDetailModel
            {
                Id = "room-A",
                Title = "Room A",
                Status = ListingStatus.Available,
                SimilarRooms = [new SimilarRoomModel { Id = "sim-A", Title = "Similar A" }]
            });
        _serviceMock.Setup(s => s.GetHouseRulesAsync("room-A", It.IsAny<CancellationToken>()))
            .Returns<string, CancellationToken>((_, _) =>
            {
                roomAStarted.TrySetResult(true);
                return roomATcs.Task;
            });

        var roomBRules = new RoomHouseRulesModel
        {
            RoomId = "room-B",
            Version = 3,
            QuietHours = "23:00 - 06:00",
            GuestPolicy = "Room B policy"
        };
        _serviceMock.Setup(s => s.GetRoomDetailAsync("room-B", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RoomDetailModel
            {
                Id = "room-B",
                Title = "Room B",
                Status = ListingStatus.Available,
                StructuredHouseRules = roomBRules,
                SimilarRooms = [new SimilarRoomModel { Id = "sim-B", Title = "Similar B" }]
            });

        _viewModel.RoomId = "room-A";
        var loadATask = _viewModel.LoadRoomDetailsAsync();
        await roomAStarted.Task;

        _viewModel.RoomId = "room-B";
        await _viewModel.LoadRoomDetailsAsync();

        // Now resolve stale Room A response AFTER Room B finished loading
        roomATcs.TrySetResult(new RoomHouseRulesModel
        {
            RoomId = "room-A",
            Version = 1,
            QuietHours = "21:00 - 05:00",
            GuestPolicy = "Stale Room A policy"
        });
        await loadATask;

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.Room?.Id, Is.EqualTo("room-B"));
            Assert.That(_viewModel.HouseRules?.RoomId, Is.EqualTo("room-B"));
            Assert.That(_viewModel.HouseRules?.Version, Is.EqualTo(3));
            Assert.That(_viewModel.SimilarRooms.Select(r => r.Id), Is.EqualTo(new[] { "sim-B" }));
        });
    }

    [Test]
    public async Task LoadRoomDetails_WhenHouseRulesCancelled_DoesNotSwallowCancellationOrSetLoadError()
    {
        var rulesStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        _serviceMock.Setup(s => s.GetRoomDetailAsync("room-A", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RoomDetailModel { Id = "room-A", Title = "Room A", Status = ListingStatus.Available });
        _serviceMock.Setup(s => s.GetHouseRulesAsync("room-A", It.IsAny<CancellationToken>()))
            .Returns<string, CancellationToken>(async (_, ct) =>
            {
                rulesStarted.TrySetResult(true);
                await Task.Delay(Timeout.Infinite, ct);
                return null;
            });

        _serviceMock.Setup(s => s.GetRoomDetailAsync("room-B", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RoomDetailModel
            {
                Id = "room-B",
                Title = "Room B",
                Status = ListingStatus.Available,
                StructuredHouseRules = new RoomHouseRulesModel { RoomId = "room-B", Version = 2 }
            });

        _viewModel.RoomId = "room-A";
        var loadATask = _viewModel.LoadRoomDetailsAsync();
        await rulesStarted.Task;

        _viewModel.RoomId = "room-B";
        await _viewModel.LoadRoomDetailsAsync();
        await loadATask;

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.Room?.Id, Is.EqualTo("room-B"));
            Assert.That(_viewModel.HouseRules?.RoomId, Is.EqualTo("room-B"));
            Assert.That(_viewModel.HasLoadError, Is.False);
        });
    }

    [Test]
    public void CurrentUserChanged_UsesWeakSubscriptionAndAllowsViewModelCollection()
    {
        var weakRef = CreateViewModelAndSubscribeNoInline();

        _sessionServiceMock.Raise(
            s => s.CurrentUserChanged += null!,
            new object?[] { _sessionServiceMock.Object, null });

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        // Trigger event again after GC so self-unsubscription runs cleanly without throwing
        _sessionServiceMock.Raise(
            s => s.CurrentUserChanged += null!,
            new object?[] { _sessionServiceMock.Object, null });

        Assert.That(weakRef.TryGetTarget(out _), Is.False);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private WeakReference<RoomDetailViewModel> CreateViewModelAndSubscribeNoInline()
    {
        var vm = new RoomDetailViewModel(
            _serviceMock.Object,
            _errorHandlerMock.Object,
            _sessionServiceMock.Object,
            CreateCoordinator(),
            favouritesService: Mock.Of<IFavouritesService>());
        return new WeakReference<RoomDetailViewModel>(vm);
    }

    [Test]
    public async Task SaveHouseRules_WhenRoomChangesDuringRequest_IgnoresStaleResponseAndDoesNotAlert()
    {
        var ownerId = Guid.NewGuid();
        _sessionServiceMock.SetupGet(s => s.CurrentUser)
            .Returns(new RoomToRentRadar.Core.Models.Authentication.AuthUser(ownerId, "l@ictu.edu.vn", "LANDLORD", "local", true));

        var saveStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var saveTcs = new TaskCompletionSource<RoomHouseRulesModel?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var alertCalled = false;

        _serviceMock
            .Setup(s => s.UpdateHouseRulesAsync("room-A", It.IsAny<UpdateHouseRulesApiRequest>(), It.IsAny<CancellationToken>()))
            .Returns<string, UpdateHouseRulesApiRequest, CancellationToken>((_, _, _) =>
            {
                saveStarted.TrySetResult(true);
                return saveTcs.Task;
            });

        var roomBRules = new RoomHouseRulesModel { RoomId = "room-B", LandlordId = ownerId, Version = 4, QuietHours = "23:00 - 06:00" };
        _serviceMock.Setup(s => s.GetRoomDetailAsync("room-B", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RoomDetailModel
            {
                Id = "room-B",
                Title = "Room B",
                Status = ListingStatus.Available,
                StructuredHouseRules = roomBRules
            });

        _viewModel = new RoomDetailViewModel(
            _serviceMock.Object,
            _errorHandlerMock.Object,
            _sessionServiceMock.Object,
            CreateCoordinator(),
            favouritesService: Mock.Of<IFavouritesService>(),
            displayAlertAsync: (_, _, _, _) =>
            {
                alertCalled = true;
                return Task.FromResult(false);
            })
        {
            RoomId = "room-A",
            Room = new RoomDetailModel { Id = "room-A", Status = ListingStatus.Available },
            HouseRules = new RoomHouseRulesModel { RoomId = "room-A", LandlordId = ownerId, Version = 1 },
            EditQuietHours = "22:00 - 06:00",
            EditGuestPolicy = "No guests",
            EditCookingRules = "Electric only",
            EditParkingRules = "1 bike",
            IsEditHouseRulesVisible = true
        };

        var saveTask = _viewModel.SaveHouseRulesAsync();
        await saveStarted.Task;

        // Switch to Room B while Room A save is in flight
        _viewModel.RoomId = "room-B";
        await _viewModel.LoadRoomDetailsAsync();

        // Complete Room A save late
        saveTcs.TrySetResult(new RoomHouseRulesModel { RoomId = "room-A", LandlordId = ownerId, Version = 2, QuietHours = "20:00 - 05:00" });
        await saveTask;

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.Room?.Id, Is.EqualTo("room-B"));
            Assert.That(_viewModel.HouseRules?.RoomId, Is.EqualTo("room-B"));
            Assert.That(_viewModel.HouseRules?.Version, Is.EqualTo(4));
            Assert.That(_viewModel.IsEditHouseRulesVisible, Is.False);
            Assert.That(alertCalled, Is.False);
        });
    }

    [Test]
    public async Task OpenHouseRulesHistory_WhenRoomChangesDuringRequest_IgnoresStaleHistoryAndResetsVisibility()
    {
        var historyStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var historyTcs = new TaskCompletionSource<List<HouseRulesVersionModel>>(TaskCreationOptions.RunContinuationsAsynchronously);

        _serviceMock
            .Setup(s => s.GetHouseRulesHistoryAsync("room-A", It.IsAny<CancellationToken>()))
            .Returns<string, CancellationToken>((_, _) =>
            {
                historyStarted.TrySetResult(true);
                return historyTcs.Task;
            });

        _serviceMock.Setup(s => s.GetRoomDetailAsync("room-B", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RoomDetailModel
            {
                Id = "room-B",
                Title = "Room B",
                Status = ListingStatus.Available,
                StructuredHouseRules = new RoomHouseRulesModel { RoomId = "room-B", Version = 2 }
            });

        _viewModel.RoomId = "room-A";
        _viewModel.Room = new RoomDetailModel { Id = "room-A", Status = ListingStatus.Available };

        var historyTask = _viewModel.OpenHouseRulesHistoryAsync();
        await historyStarted.Task;
        Assert.That(_viewModel.IsHouseRulesHistoryVisible, Is.True);

        // Switch to Room B while Room A history is loading
        _viewModel.RoomId = "room-B";
        await _viewModel.LoadRoomDetailsAsync();

        // Complete stale Room A history late
        historyTcs.TrySetResult([new HouseRulesVersionModel { RoomId = "room-A", Version = 1, QuietHours = "21:00 - 05:00" }]);
        await historyTask;

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.Room?.Id, Is.EqualTo("room-B"));
            Assert.That(_viewModel.IsHouseRulesHistoryVisible, Is.False);
            Assert.That(_viewModel.IsLoadingHistory, Is.False);
            Assert.That(_viewModel.HouseRulesHistory, Is.Empty);
        });
    }

    [Test]
    public async Task ReportListingAsync_WhenRoomChangesWhileDialogOpen_DoesNotSubmitOrMutateNewRoom()
    {
        _sessionServiceMock.SetupGet(s => s.IsAuthenticated).Returns(true);
        var dialogOpened = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var dialogTcs = new TaskCompletionSource<ReportListingDialogResult?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var reportService = new Mock<IListingReportService>();

        _serviceMock.Setup(s => s.GetRoomDetailAsync("room-B", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RoomDetailModel { Id = "room-B", Title = "Room B", Status = ListingStatus.Available });

        _viewModel = new RoomDetailViewModel(
            _serviceMock.Object,
            _errorHandlerMock.Object,
            _sessionServiceMock.Object,
            CreateCoordinator(),
            listingReportService: reportService.Object,
            openReportDialogAsync: (_, _) =>
            {
                dialogOpened.TrySetResult(true);
                return dialogTcs.Task;
            },
            favouritesService: Mock.Of<IFavouritesService>())
        {
            RoomId = "room-A",
            Room = new RoomDetailModel { Id = "room-A", Title = "Room A", Status = ListingStatus.Available }
        };

        var reportTask = _viewModel.ReportListingAsync();
        await dialogOpened.Task;

        _viewModel.RoomId = "room-B";
        await _viewModel.LoadRoomDetailsAsync();

        dialogTcs.TrySetResult(new ReportListingDialogResult(ReportReasonCode.InaccurateInfo, "Stale"));
        await reportTask;

        reportService.Verify(
            s => s.SubmitReportAsync(It.IsAny<string>(), It.IsAny<ReportReasonCode>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()),
            Times.Never);
        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.Room?.Id, Is.EqualTo("room-B"));
            Assert.That(_viewModel.HasSubmittedReport, Is.False);
            Assert.That(_viewModel.IsReportSubmitting, Is.False);
        });
    }

    [Test]
    public async Task ReportListingAsync_WhenRoomChangesDuringSubmit_IgnoresStaleResultAndDoesNotMarkNewRoomReported()
    {
        _sessionServiceMock.SetupGet(s => s.IsAuthenticated).Returns(true);
        var submitStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var submitTcs = new TaskCompletionSource<SubmitListingReportResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var feedback = new Mock<IFavoriteFeedbackService>();
        var reportService = new Mock<IListingReportService>();
        reportService
            .Setup(s => s.SubmitReportAsync("room-A", ReportReasonCode.InaccurateInfo, "Wrong price", It.IsAny<CancellationToken>()))
            .Returns<string, ReportReasonCode, string?, CancellationToken>((_, _, _, _) =>
            {
                submitStarted.TrySetResult(true);
                return submitTcs.Task;
            });

        _serviceMock.Setup(s => s.GetRoomDetailAsync("room-B", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RoomDetailModel { Id = "room-B", Title = "Room B", Status = ListingStatus.Available });

        _viewModel = new RoomDetailViewModel(
            _serviceMock.Object,
            _errorHandlerMock.Object,
            _sessionServiceMock.Object,
            CreateCoordinator(),
            favoriteFeedbackService: feedback.Object,
            listingReportService: reportService.Object,
            openReportDialogAsync: (_, _) => Task.FromResult<ReportListingDialogResult?>(
                new ReportListingDialogResult(ReportReasonCode.InaccurateInfo, "Wrong price")),
            favouritesService: Mock.Of<IFavouritesService>())
        {
            RoomId = "room-A",
            Room = new RoomDetailModel { Id = "room-A", Title = "Room A", Status = ListingStatus.Available }
        };

        var reportTask = _viewModel.ReportListingAsync();
        await submitStarted.Task;

        _viewModel.RoomId = "room-B";
        await _viewModel.LoadRoomDetailsAsync();

        submitTcs.TrySetResult(SubmitListingReportResult.Success("rep-A", "Pending", DateTimeOffset.UtcNow));
        await reportTask;

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.Room?.Id, Is.EqualTo("room-B"));
            Assert.That(_viewModel.HasSubmittedReport, Is.False);
            Assert.That(_viewModel.IsReportSubmitting, Is.False);
        });
        feedback.Verify(f => f.ShowMessageAsync(It.IsAny<string>()), Times.Never);
    }

    [Test]
    public void OpenEditHouseRules_PopulatesStructuredFieldsFromHouseRules()
    {
        var ownerId = Guid.NewGuid();
        _sessionServiceMock.SetupGet(s => s.CurrentUser)
            .Returns(new RoomToRentRadar.Core.Models.Authentication.AuthUser(ownerId, "l@ictu.edu.vn", "LANDLORD", "local", true));

        _viewModel = new RoomDetailViewModel(
            _serviceMock.Object,
            _errorHandlerMock.Object,
            _sessionServiceMock.Object,
            CreateCoordinator(),
            favouritesService: Mock.Of<IFavouritesService>())
        {
            RoomId = "room-1",
            Room = new RoomDetailModel { Id = "room-1", Title = "Room 1", Status = ListingStatus.Available },
            HouseRules = new RoomHouseRulesModel
            {
                RoomId = "room-1",
                LandlordId = ownerId,
                Version = 2,
                QuietHours = "22:00 - 06:00",
                GuestPolicy = "Before 21:30",
                CookingRules = "Allowed",
                ParkingRules = "Free",
                AccessHoursType = HouseRulesAccessHoursType.Curfew,
                CurfewTime = "23:00",
                VisitorPolicy = HouseRulesVisitorPolicy.Conditional,
                VisitorConditions = "Before 21:30",
                AllowsPets = false,
                AllowsCooking = true,
                LivesWithLandlord = false,
                TenantGenderPreference = HouseRulesTenantGenderPreference.Female,
                MinimumLeaseMonths = 6,
                PaymentCycleMonths = 3,
                HasRentalContract = true
            }
        };

        _viewModel.OpenEditHouseRulesCommand.Execute(null);

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.IsEditHouseRulesVisible, Is.True);
            Assert.That(_viewModel.EditAccessHoursIndex, Is.EqualTo(2));
            Assert.That(_viewModel.IsEditCurfewTimeVisible, Is.True);
            Assert.That(_viewModel.EditCurfewTimeText, Is.EqualTo("23:00"));
            Assert.That(_viewModel.EditVisitorPolicyIndex, Is.EqualTo(3));
            Assert.That(_viewModel.IsEditVisitorConditionsVisible, Is.True);
            Assert.That(_viewModel.EditVisitorConditions, Is.EqualTo("Before 21:30"));
            Assert.That(_viewModel.EditAllowsPetsIndex, Is.EqualTo(2));
            Assert.That(_viewModel.EditAllowsCookingIndex, Is.EqualTo(1));
            Assert.That(_viewModel.EditLivesWithLandlordIndex, Is.EqualTo(2));
            Assert.That(_viewModel.EditTenantGenderIndex, Is.EqualTo(3));
            Assert.That(_viewModel.EditMinimumLeaseIndex, Is.EqualTo(3));
            Assert.That(_viewModel.EditPaymentCycleIndex, Is.EqualTo(2));
            Assert.That(_viewModel.EditHasRentalContractIndex, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task SaveHouseRules_WithInvalidCurfewTime_ShowsValidationErrorWithoutCallingApi()
    {
        var ownerId = Guid.NewGuid();
        _sessionServiceMock.SetupGet(s => s.CurrentUser)
            .Returns(new RoomToRentRadar.Core.Models.Authentication.AuthUser(ownerId, "l@ictu.edu.vn", "LANDLORD", "local", true));

        _viewModel = new RoomDetailViewModel(
            _serviceMock.Object,
            _errorHandlerMock.Object,
            _sessionServiceMock.Object,
            CreateCoordinator(),
            favouritesService: Mock.Of<IFavouritesService>())
        {
            RoomId = "room-1",
            Room = new RoomDetailModel { Id = "room-1", Title = "Room 1", Status = ListingStatus.Available },
            HouseRules = new RoomHouseRulesModel { RoomId = "room-1", LandlordId = ownerId, Version = 1 }
        };

        _viewModel.EditQuietHours = "22:00";
        _viewModel.EditGuestPolicy = "Allowed";
        _viewModel.EditCookingRules = "Allowed";
        _viewModel.EditParkingRules = "Free";
        _viewModel.EditAccessHoursIndex = 2;
        _viewModel.EditCurfewTimeText = "invalid";

        await _viewModel.SaveHouseRulesAsync();

        Assert.That(_viewModel.HasHouseRulesEditError, Is.True);
        _serviceMock.Verify(
            s => s.UpdateHouseRulesAsync(It.IsAny<string>(), It.IsAny<UpdateHouseRulesApiRequest>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Test]
    public async Task SaveHouseRules_WhileInFlight_LocksModalCloseAndSubmitsAllStructuredFields()
    {
        var ownerId = Guid.NewGuid();
        _sessionServiceMock.SetupGet(s => s.CurrentUser)
            .Returns(new RoomToRentRadar.Core.Models.Authentication.AuthUser(ownerId, "l@ictu.edu.vn", "LANDLORD", "local", true));

        var saveStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var saveTcs = new TaskCompletionSource<RoomHouseRulesModel?>(TaskCreationOptions.RunContinuationsAsynchronously);
        UpdateHouseRulesApiRequest? capturedRequest = null;

        _serviceMock
            .Setup(s => s.UpdateHouseRulesAsync("room-1", It.IsAny<UpdateHouseRulesApiRequest>(), It.IsAny<CancellationToken>()))
            .Returns<string, UpdateHouseRulesApiRequest, CancellationToken>((_, req, _) =>
            {
                capturedRequest = req;
                saveStarted.TrySetResult(true);
                return saveTcs.Task;
            });

        _viewModel = new RoomDetailViewModel(
            _serviceMock.Object,
            _errorHandlerMock.Object,
            _sessionServiceMock.Object,
            CreateCoordinator(),
            favouritesService: Mock.Of<IFavouritesService>(),
            displayAlertAsync: (_, _, _, _) => Task.FromResult(true))
        {
            RoomId = "room-1",
            Room = new RoomDetailModel { Id = "room-1", Title = "Room 1", Status = ListingStatus.Available },
            HouseRules = new RoomHouseRulesModel { RoomId = "room-1", LandlordId = ownerId, Version = 1 }
        };

        _viewModel.IsEditHouseRulesVisible = true;
        _viewModel.EditQuietHours = "22:30 - 06:00";
        _viewModel.EditGuestPolicy = "Before 21:30";
        _viewModel.EditCookingRules = "Allowed";
        _viewModel.EditParkingRules = "Free";
        _viewModel.EditAccessHoursIndex = 2;
        _viewModel.EditCurfewTimeText = "23:00";
        _viewModel.EditAllowsPetsIndex = 2;
        _viewModel.EditTenantGenderIndex = 3;
        _viewModel.EditMinimumLeaseIndex = 3;
        _viewModel.EditPaymentCycleIndex = 2;
        _viewModel.EditHasRentalContractIndex = 1;

        var saveTask = _viewModel.SaveHouseRulesAsync();
        await saveStarted.Task;

        // Gate 15: Modal close must be locked while Save is in flight
        _viewModel.CloseEditHouseRulesCommand.Execute(null);
        Assert.That(_viewModel.IsEditHouseRulesVisible, Is.True);

        saveTcs.TrySetResult(new RoomHouseRulesModel
        {
            RoomId = "room-1",
            LandlordId = ownerId,
            Version = 2,
            QuietHours = "22:30 - 06:00",
            GuestPolicy = "Before 21:30",
            CookingRules = "Allowed",
            ParkingRules = "Free",
            AccessHoursType = HouseRulesAccessHoursType.Curfew,
            CurfewTime = "23:00",
            AllowsPets = false,
            TenantGenderPreference = HouseRulesTenantGenderPreference.Female,
            MinimumLeaseMonths = 6,
            PaymentCycleMonths = 3,
            HasRentalContract = true
        });
        await saveTask;

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.IsEditHouseRulesVisible, Is.False);
            Assert.That(capturedRequest, Is.Not.Null);
            Assert.That(capturedRequest!.ExpectedVersion, Is.EqualTo(1));
            Assert.That(capturedRequest.AccessHoursType, Is.EqualTo(HouseRulesAccessHoursType.Curfew));
            Assert.That(capturedRequest.CurfewTime, Is.EqualTo("23:00"));
            Assert.That(capturedRequest.AllowsPets, Is.False);
            Assert.That(capturedRequest.TenantGenderPreference, Is.EqualTo(HouseRulesTenantGenderPreference.Female));
            Assert.That(capturedRequest.MinimumLeaseMonths, Is.EqualTo(6));
            Assert.That(capturedRequest.PaymentCycleMonths, Is.EqualTo(3));
            Assert.That(capturedRequest.HasRentalContract, Is.True);
        });
    }

    [Test]
    public void LegacyFallbackWithStructuredRentalRules_ShowsStructuredPoliciesAndNormalizesCurfewSeconds()
    {
        var ownerId = Guid.NewGuid();
        _sessionServiceMock.SetupGet(s => s.CurrentUser)
            .Returns(new RoomToRentRadar.Core.Models.Authentication.AuthUser(ownerId, "l@ictu.edu.vn", "LANDLORD", "local", true));

        _viewModel = new RoomDetailViewModel(
            _serviceMock.Object,
            _errorHandlerMock.Object,
            _sessionServiceMock.Object,
            CreateCoordinator(),
            favouritesService: Mock.Of<IFavouritesService>())
        {
            RoomId = "room-legacy",
            Room = new RoomDetailModel { Id = "room-legacy", Title = "Legacy", Status = ListingStatus.Available },
            HouseRules = new RoomHouseRulesModel
            {
                RoomId = "room-legacy",
                LandlordId = ownerId,
                Version = 0,
                IsLegacyFallback = true,
                AccessHoursType = HouseRulesAccessHoursType.Curfew,
                CurfewTime = "23:00:00",
                MinimumLeaseMonths = 0
            }
        };

        _viewModel.OpenEditHouseRulesCommand.Execute(null);

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.ShowStructuredPolicies, Is.True);
            Assert.That(_viewModel.ShowEmptyHouseRulesState, Is.False);
            Assert.That(_viewModel.HouseRules!.AccessHoursDisplay, Is.EqualTo("Curfew at 23:00"));
            Assert.That(_viewModel.HouseRules.LeaseTermsDisplay, Is.EqualTo("No minimum lease"));
            Assert.That(_viewModel.EditCurfewTimeText, Is.EqualTo("23:00"));
        });
    }

    [Test]
    public async Task SaveHouseRules_WhenClearingExistingStructuredPolicyOrExceedingMaxLength_ShowsErrorWithoutCallingApi()
    {
        var ownerId = Guid.NewGuid();
        _sessionServiceMock.SetupGet(s => s.CurrentUser)
            .Returns(new RoomToRentRadar.Core.Models.Authentication.AuthUser(ownerId, "l@ictu.edu.vn", "LANDLORD", "local", true));

        _viewModel = new RoomDetailViewModel(
            _serviceMock.Object,
            _errorHandlerMock.Object,
            _sessionServiceMock.Object,
            CreateCoordinator(),
            favouritesService: Mock.Of<IFavouritesService>())
        {
            RoomId = "room-1",
            Room = new RoomDetailModel { Id = "room-1", Title = "Room 1", Status = ListingStatus.Available },
            HouseRules = new RoomHouseRulesModel
            {
                RoomId = "room-1",
                LandlordId = ownerId,
                Version = 1,
                AllowsPets = false
            }
        };

        _viewModel.EditQuietHours = "22:00";
        _viewModel.EditGuestPolicy = "Conditional";
        _viewModel.EditCookingRules = "Allowed";
        _viewModel.EditParkingRules = "Free";
        _viewModel.EditAllowsPetsIndex = 0; // Attempt to clear existing AllowsPets = false

        await _viewModel.SaveHouseRulesAsync();
        Assert.That(_viewModel.HasHouseRulesEditError, Is.True);

        _viewModel.EditAllowsPetsIndex = 2;
        _viewModel.EditVisitorPolicyIndex = 3;
        _viewModel.EditVisitorConditions = new string('x', 501);

        await _viewModel.SaveHouseRulesAsync();
        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.HasHouseRulesEditError, Is.True);
            Assert.That(_viewModel.HouseRulesEditError, Does.Contain("500"));
        });

        _serviceMock.Verify(
            s => s.UpdateHouseRulesAsync(It.IsAny<string>(), It.IsAny<UpdateHouseRulesApiRequest>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Test]
    public async Task SaveHouseRules_SyncsRoomRentalRulesAndPreservesCustomTextAndAcceptsDetailedCookingAndVisitorConditions()
    {
        var ownerId = Guid.NewGuid();
        _sessionServiceMock.SetupGet(s => s.CurrentUser)
            .Returns(new RoomToRentRadar.Core.Models.Authentication.AuthUser(ownerId, "l@ictu.edu.vn", "LANDLORD", "local", true));

        _serviceMock
            .Setup(s => s.UpdateHouseRulesAsync("room-sync", It.IsAny<UpdateHouseRulesApiRequest>(), It.IsAny<CancellationToken>()))
            .Returns<string, UpdateHouseRulesApiRequest, CancellationToken>((_, req, _) => Task.FromResult<RoomHouseRulesModel?>(new RoomHouseRulesModel
            {
                RoomId = "room-sync",
                LandlordId = ownerId,
                Version = 2,
                QuietHours = req.QuietHours,
                GuestPolicy = req.GuestPolicy,
                CookingRules = req.CookingRules,
                ParkingRules = req.ParkingRules,
                AllowsPets = req.AllowsPets,
                AllowsCooking = req.AllowsCooking,
                VisitorPolicy = req.VisitorPolicy,
                VisitorConditions = req.VisitorConditions
            }));

        _viewModel = new RoomDetailViewModel(
            _serviceMock.Object,
            _errorHandlerMock.Object,
            _sessionServiceMock.Object,
            CreateCoordinator(),
            favouritesService: Mock.Of<IFavouritesService>(),
            displayAlertAsync: (_, _, _, _) => Task.FromResult(true))
        {
            RoomId = "room-sync",
            Room = new RoomDetailModel
            {
                Id = "room-sync",
                Title = "Room Sync",
                Status = ListingStatus.Available,
                RentalRules = new RentalRulesApiDto { AllowsPets = true, AllowsCooking = true }
            },
            HouseRules = new RoomHouseRulesModel
            {
                RoomId = "room-sync",
                LandlordId = ownerId,
                Version = 1,
                AllowsPets = true,
                AllowsCooking = true
            }
        };

        // Custom text must NOT be overwritten when toggling picker away and back
        _viewModel.EditCookingRules = "Only electric cookers";
        _viewModel.EditAllowsCookingIndex = 2;
        _viewModel.EditAllowsCookingIndex = 1;
        Assert.That(_viewModel.EditCookingRules, Is.EqualTo("Only electric cookers"));

        // Detailed cooking rule ("gas stoves prohibited") & 400-char VisitorConditions must be accepted
        _viewModel.EditQuietHours = "22:00 - 06:00";
        _viewModel.EditGuestPolicy = "Visitors allowed";
        _viewModel.EditCookingRules = "Cooking allowed; gas stoves prohibited";
        _viewModel.EditParkingRules = "Free";
        _viewModel.EditVisitorPolicyIndex = 3;
        _viewModel.EditVisitorConditions = new string('x', 400);
        _viewModel.EditAllowsPetsIndex = 2;

        await _viewModel.SaveHouseRulesAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.HasHouseRulesEditError, Is.False);
            Assert.That(_viewModel.EditGuestPolicy, Is.EqualTo("Visitors allowed")); // Not overwritten by 400-char VisitorConditions
            Assert.That(_viewModel.Room!.RentalRules!.AllowsPets, Is.False);
            Assert.That(_viewModel.Room.RentalRules.VisitorConditions, Has.Length.EqualTo(400));
            Assert.That(_viewModel.ExtendedRuleItems, Has.Count.GreaterThan(0));
            Assert.That(_viewModel.ShowStructuredPolicies, Is.False);
            Assert.That(_viewModel.HouseRules!.CookingPolicyDisplay, Is.EqualTo("Cooking allowed"));
            Assert.That(_viewModel.HouseRules.HasCookingPolicyDisplay, Is.True);
        });
    }

    [Test]
    public async Task LoadRoomDetails_WhenHouseRulesAndRentalRulesDiverge_SyncsAuthoritativeHouseRulesToRentalRules()
    {
        _serviceMock.Setup(s => s.GetRoomDetailAsync("room-div", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RoomDetailModel
            {
                Id = "room-div",
                Title = "Diverged Room",
                Status = ListingStatus.Available,
                RentalRules = new RentalRulesApiDto { PaymentCycleMonths = 1 },
                StructuredHouseRules = new RoomHouseRulesModel
                {
                    RoomId = "room-div",
                    Version = 2,
                    IsLegacyFallback = false,
                    PaymentCycleMonths = 3
                }
            });

        _viewModel = new RoomDetailViewModel(
            _serviceMock.Object,
            _errorHandlerMock.Object,
            _sessionServiceMock.Object,
            CreateCoordinator(),
            favouritesService: Mock.Of<IFavouritesService>())
        {
            RoomId = "room-div"
        };

        await _viewModel.LoadRoomDetailsAsync();

        Assert.That(_viewModel.Room!.RentalRules!.PaymentCycleMonths, Is.EqualTo(3));
    }

    [Test]
    public void LegacyRoomWithOnlyRentalRules_DoesNotShowEmptyHouseRulesState()
    {
        _viewModel = new RoomDetailViewModel(
            _serviceMock.Object,
            _errorHandlerMock.Object,
            _sessionServiceMock.Object,
            CreateCoordinator(),
            favouritesService: Mock.Of<IFavouritesService>())
        {
            RoomId = "room-legacy-only",
            Room = new RoomDetailModel
            {
                Id = "room-legacy-only",
                Title = "Legacy Only",
                Status = ListingStatus.Available,
                RentalRules = new RentalRulesApiDto { AllowsPets = true }
            }
        };

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.HasExtendedRuleDetails, Is.True);
            Assert.That(_viewModel.ShowEmptyHouseRulesState, Is.False);
        });
    }

    [Test]
    public async Task LoadRoomDetails_WhenRoomRentalRulesIsNewerThanHouseRules_PreservesNewerRentalRules()
    {
        var baseTime = new DateTimeOffset(2026, 12, 23, 10, 0, 0, TimeSpan.Zero);
        _serviceMock.Setup(s => s.GetRoomDetailAsync("room-newer-rental", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RoomDetailModel
            {
                Id = "room-newer-rental",
                Title = "Newer RentalRules Room",
                Status = ListingStatus.Available,
                LastUpdated = baseTime.AddMinutes(10).UtcDateTime,
                RentalRules = new RentalRulesApiDto { AllowsPets = true, PaymentCycleMonths = 3 },
                StructuredHouseRules = new RoomHouseRulesModel
                {
                    RoomId = "room-newer-rental",
                    Version = 2,
                    IsLegacyFallback = false,
                    UpdatedAtUtc = baseTime,
                    AllowsPets = false,
                    PaymentCycleMonths = 1
                }
            });

        _viewModel = new RoomDetailViewModel(
            _serviceMock.Object,
            _errorHandlerMock.Object,
            _sessionServiceMock.Object,
            CreateCoordinator(),
            favouritesService: Mock.Of<IFavouritesService>())
        {
            RoomId = "room-newer-rental"
        };

        await _viewModel.LoadRoomDetailsAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.Room!.RentalRules!.AllowsPets, Is.True);
            Assert.That(_viewModel.Room.RentalRules.PaymentCycleMonths, Is.EqualTo(3));
        });
    }

    [Test]
    public void OpenEditHouseRules_WhenHouseRulesIsEmptyLegacyFallbackAndRoomHasRentalRules_PopulatesFormFromRoomRentalRules()
    {
        var ownerId = Guid.NewGuid();
        _sessionServiceMock.SetupGet(s => s.CurrentUser)
            .Returns(new RoomToRentRadar.Core.Models.Authentication.AuthUser(ownerId, "l@ictu.edu.vn", "LANDLORD", "local", true));

        _viewModel = new RoomDetailViewModel(
            _serviceMock.Object,
            _errorHandlerMock.Object,
            _sessionServiceMock.Object,
            CreateCoordinator(),
            favouritesService: Mock.Of<IFavouritesService>())
        {
            RoomId = "room-legacy-edit",
            Room = new RoomDetailModel
            {
                Id = "room-legacy-edit",
                Title = "Legacy Edit",
                Status = ListingStatus.Available,
                RentalRules = new RentalRulesApiDto
                {
                    AllowsPets = true,
                    PaymentCycleMonths = 3
                }
            },
            HouseRules = new RoomHouseRulesModel
            {
                RoomId = "room-legacy-edit",
                LandlordId = ownerId,
                Version = 0,
                IsLegacyFallback = true
            }
        };

        _viewModel.OpenEditHouseRulesCommand.Execute(null);

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.IsEditHouseRulesVisible, Is.True);
            Assert.That(_viewModel.EditAllowsPetsIndex, Is.EqualTo(1));
            Assert.That(_viewModel.EditPaymentCycleIndex, Is.EqualTo(2));
        });
    }

    [Test]
    public async Task SignInToViewContactAsync_WhenGuestOnAvailableRoom_NavigatesToLoginWithReturnUrl()
    {
        string? navigatedRoute = null;
        _sessionServiceMock.SetupGet(s => s.IsAuthenticated).Returns(false);
        _viewModel = new RoomDetailViewModel(
            _serviceMock.Object,
            _errorHandlerMock.Object,
            _sessionServiceMock.Object,
            CreateCoordinator(),
            favouritesService: Mock.Of<IFavouritesService>(),
            navigateAsync: route =>
            {
                navigatedRoute = route;
                return Task.CompletedTask;
            })
        {
            Room = new RoomDetailModel { Id = "room-1", Status = ListingStatus.Available, IsAvailable = true }
        };

        await _viewModel.SignInToViewContactCommand.ExecuteAsync(null);

        Assert.That(navigatedRoute, Is.EqualTo(RouteGuardService.BuildLoginRedirectRoute("room-detail?id=room-1")));
    }

    [Test]
    public async Task SignInToViewContactAsync_RoundTripThroughRouteGuard_ReturnsToSameRoomDetail()
    {
        string? navigatedRoute = null;
        _sessionServiceMock.SetupGet(s => s.IsAuthenticated).Returns(false);
        _viewModel = new RoomDetailViewModel(
            _serviceMock.Object,
            _errorHandlerMock.Object,
            _sessionServiceMock.Object,
            CreateCoordinator(),
            favouritesService: Mock.Of<IFavouritesService>(),
            navigateAsync: route =>
            {
                navigatedRoute = route;
                return Task.CompletedTask;
            })
        {
            Room = new RoomDetailModel { Id = "room-abc", Status = ListingStatus.Available, IsAvailable = true }
        };

        await _viewModel.SignInToViewContactCommand.ExecuteAsync(null);

        Assert.That(navigatedRoute, Is.Not.Null);
        var queryIndex = navigatedRoute!.IndexOf("returnUrl=", StringComparison.Ordinal);
        Assert.That(queryIndex, Is.GreaterThanOrEqualTo(0));
        var encodedReturnUrl = navigatedRoute[(queryIndex + "returnUrl=".Length)..];
        var decodedReturnUrl = Uri.UnescapeDataString(encodedReturnUrl);

        var guard = new RouteGuardService();
        var student = new AuthUser(Guid.NewGuid(), "student@ictu.edu.vn", "STUDENT", "local", true);
        var postLoginRoute = guard.ResolvePostLoginRedirectRoute(decodedReturnUrl, student);

        Assert.That(postLoginRoute, Is.EqualTo("room-detail?id=room-abc"));
    }

    [Test]
    public async Task LoadRoomDetailsAsync_WhenUserSignsInWhileGuestRequestInFlight_DiscardsStaleResponseAndReloads()
    {
        var isAuthenticated = false;
        var sessionEpoch = 1L;
        AuthUser? currentUser = null;
        _sessionServiceMock.SetupGet(s => s.IsAuthenticated).Returns(() => isAuthenticated);
        _sessionServiceMock.SetupGet(s => s.SessionEpoch).Returns(() => sessionEpoch);
        _sessionServiceMock.SetupGet(s => s.CurrentUser).Returns(() => currentUser);

        var firstCallStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstCallTcs = new TaskCompletionSource<RoomDetailModel?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var callCount = 0;

        _serviceMock
            .Setup(s => s.GetRoomDetailAsync("room-race-in", It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                callCount++;
                if (callCount == 1)
                {
                    firstCallStarted.TrySetResult(true);
                    return firstCallTcs.Task;
                }

                return Task.FromResult<RoomDetailModel?>(new RoomDetailModel
                {
                    Id = "room-race-in",
                    Title = "Phòng trọ gần ICTU",
                    Status = ListingStatus.Available,
                    IsAvailable = true,
                    LandlordPhone = "0912345678",
                    ContactInformation = new ContactInformationApiDto
                    {
                        ContactName = "Cô Lan",
                        ContactPhone = "0912345678",
                        ContactZalo = "0912345678",
                        LandlordType = "Owner"
                    }
                });
            });

        _viewModel.RoomId = "room-race-in";
        var loadTask = _viewModel.LoadRoomDetailsAsync();
        await firstCallStarted.Task;

        // Session changes from guest -> signed-in while the initial guest API call is still in flight.
        isAuthenticated = true;
        sessionEpoch = 2L;
        currentUser = new AuthUser(Guid.NewGuid(), "student@ictu.edu.vn", "STUDENT", "local", true) { IsVerified = true };
        _sessionServiceMock.Raise(s => s.CurrentUserChanged += null, _sessionServiceMock.Object, currentUser);

        // First (stale guest) request returns masked phone.
        firstCallTcs.TrySetResult(new RoomDetailModel
        {
            Id = "room-race-in",
            Title = "Phòng trọ gần ICTU",
            Status = ListingStatus.Available,
            IsAvailable = true,
            LandlordPhone = "*** (Yêu cầu xác thực để xem)"
        });

        await loadTask;

        Assert.Multiple(() =>
        {
            Assert.That(callCount, Is.EqualTo(2));
            Assert.That(_viewModel.DisplayPhoneNumber, Is.EqualTo("0912345678"));
            Assert.That(_viewModel.CanCallLandlord, Is.True);
            Assert.That(_viewModel.HasLandlordZalo, Is.True);
            Assert.That(_viewModel.RequiresSignInForContact, Is.False);
        });
    }

    [Test]
    public async Task LoadRoomDetailsAsync_WhenUserSignsOutWhileSignedInRequestInFlight_DiscardsStalePhoneAndReloadsAsGuest()
    {
        var isAuthenticated = true;
        var sessionEpoch = 1L;
        AuthUser? currentUser = new AuthUser(Guid.NewGuid(), "student@ictu.edu.vn", "STUDENT", "local", true);
        _sessionServiceMock.SetupGet(s => s.IsAuthenticated).Returns(() => isAuthenticated);
        _sessionServiceMock.SetupGet(s => s.SessionEpoch).Returns(() => sessionEpoch);
        _sessionServiceMock.SetupGet(s => s.CurrentUser).Returns(() => currentUser);

        var firstCallStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstCallTcs = new TaskCompletionSource<RoomDetailModel?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var callCount = 0;

        _serviceMock
            .Setup(s => s.GetRoomDetailAsync("room-race-out", It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                callCount++;
                if (callCount == 1)
                {
                    firstCallStarted.TrySetResult(true);
                    return firstCallTcs.Task;
                }

                return Task.FromResult<RoomDetailModel?>(new RoomDetailModel
                {
                    Id = "room-race-out",
                    Title = "Phòng trọ gần ICTU",
                    Status = ListingStatus.Available,
                    IsAvailable = true,
                    LandlordPhone = "*** (Yêu cầu xác thực để xem)"
                });
            });

        _viewModel.RoomId = "room-race-out";
        var loadTask = _viewModel.LoadRoomDetailsAsync();
        await firstCallStarted.Task;

        // User signs out while the authenticated API call is still in flight.
        isAuthenticated = false;
        sessionEpoch = 2L;
        currentUser = null;
        _sessionServiceMock.Raise(s => s.CurrentUserChanged += null, _sessionServiceMock.Object, (AuthUser?)null!);

        // Stale authenticated response returns real phone & Zalo.
        firstCallTcs.TrySetResult(new RoomDetailModel
        {
            Id = "room-race-out",
            Title = "Phòng trọ gần ICTU",
            Status = ListingStatus.Available,
            IsAvailable = true,
            LandlordPhone = "0912345678",
            ContactInformation = new ContactInformationApiDto
            {
                ContactName = "Cô Lan",
                ContactPhone = "0912345678",
                ContactZalo = "0912345678",
                LandlordType = "Owner"
            }
        });

        await loadTask;

        Assert.Multiple(() =>
        {
            Assert.That(callCount, Is.EqualTo(2));
            Assert.That(_viewModel.CanCallLandlord, Is.False);
            Assert.That(_viewModel.HasLandlordContact, Is.False);
            Assert.That(_viewModel.HasLandlordZalo, Is.False);
            Assert.That(_viewModel.RequiresSignInForContact, Is.True);
            Assert.That(_viewModel.DisplayPhoneNumber, Does.Not.Contain("0912345678"));
        });
    }

    [Test]
    public void SessionSignOut_ImmediatelyScrubsCachedPhoneAndZalo()
    {
        var isAuthenticated = true;
        var user = new AuthUser(Guid.NewGuid(), "student@ictu.edu.vn", "STUDENT", "local", true) { IsVerified = true };
        _sessionServiceMock.SetupGet(s => s.IsAuthenticated).Returns(() => isAuthenticated);
        _sessionServiceMock.SetupGet(s => s.CurrentUser).Returns(() => isAuthenticated ? user : null);
        _sessionServiceMock.SetupGet(s => s.SessionEpoch).Returns(() => isAuthenticated ? 1L : 2L);

        _viewModel.Room = new RoomDetailModel
        {
            Id = "room-1",
            Status = ListingStatus.Available,
            IsAvailable = true,
            LandlordPhone = "0987654321",
            ContactInformation = new ContactInformationApiDto
            {
                ContactName = "Cô Lan",
                ContactPhone = "0987654321",
                ContactZalo = "0987654321",
                LandlordType = "Owner"
            }
        };

        Assert.That(_viewModel.CanCallLandlord, Is.True);
        Assert.That(_viewModel.HasLandlordZalo, Is.True);

        isAuthenticated = false;
        _sessionServiceMock.Raise(s => s.CurrentUserChanged += null, _sessionServiceMock.Object, (AuthUser?)null!);

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.Room!.LandlordPhone, Is.Null);
            Assert.That(_viewModel.Room.ContactInformation!.ContactPhone, Is.Null);
            Assert.That(_viewModel.Room.ContactInformation.ContactZalo, Is.Null);
            Assert.That(_viewModel.HasLandlordContact, Is.False);
            Assert.That(_viewModel.CanCallLandlord, Is.False);
            Assert.That(_viewModel.HasLandlordZalo, Is.False);
            Assert.That(_viewModel.RequiresSignInForContact, Is.True);
        });
    }

    [Test]
    public async Task RefreshForSessionChangeIfNeededAsync_WhenUserSignsInAfterGuestLoad_ReloadsRoomAndRevealsPhone()
    {
        var isAuthenticated = false;
        var sessionEpoch = 1L;
        AuthUser? currentUser = null;
        _sessionServiceMock.SetupGet(s => s.IsAuthenticated).Returns(() => isAuthenticated);
        _sessionServiceMock.SetupGet(s => s.SessionEpoch).Returns(() => sessionEpoch);
        _sessionServiceMock.SetupGet(s => s.CurrentUser).Returns(() => currentUser);

        _serviceMock
            .Setup(s => s.GetRoomDetailAsync("room-1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => isAuthenticated
                ? new RoomDetailModel
                {
                    Id = "room-1",
                    Title = "Phòng trọ mới",
                    Status = ListingStatus.Available,
                    IsAvailable = true,
                    LandlordPhone = "0912345678",
                    ContactInformation = new ContactInformationApiDto
                    {
                        ContactName = "Cô Lan",
                        ContactPhone = "0912345678",
                        ContactZalo = "0912345678",
                        LandlordType = "Owner"
                    }
                }
                : new RoomDetailModel
                {
                    Id = "room-1",
                    Title = "Phòng trọ mới",
                    Status = ListingStatus.Available,
                    IsAvailable = true,
                    LandlordPhone = "*** (Yêu cầu xác thực để xem)"
                });

        _viewModel.RoomId = "room-1";
        await _viewModel.LoadRoomDetailsAsync();
        Assert.That(_viewModel.RequiresSignInForContact, Is.True);
        Assert.That(_viewModel.CanCallLandlord, Is.False);

        // User signs in on LoginPage while RoomDetailPage is inactive, then returns to RoomDetailPage.
        isAuthenticated = true;
        sessionEpoch = 2L;
        currentUser = new AuthUser(Guid.NewGuid(), "student@ictu.edu.vn", "STUDENT", "local", true) { IsVerified = true };
        _sessionServiceMock.Raise(s => s.CurrentUserChanged += null, _sessionServiceMock.Object, currentUser);

        await _viewModel.RefreshForSessionChangeIfNeededAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.DisplayPhoneNumber, Is.EqualTo("0912345678"));
            Assert.That(_viewModel.CanCallLandlord, Is.True);
            Assert.That(_viewModel.HasLandlordZalo, Is.True);
            Assert.That(_viewModel.RequiresSignInForContact, Is.False);
        });
    }

    [Test]
    public async Task LoadRoomDetailsAsync_WhenUnauthorizedAfterSessionCleared_RetriesOnceAsGuest()
    {
        var isAuthenticated = false;
        _sessionServiceMock.SetupGet(s => s.IsAuthenticated).Returns(() => isAuthenticated);
        var callCount = 0;

        _serviceMock
            .Setup(s => s.GetRoomDetailAsync("room-401", It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                callCount++;
                if (callCount == 1)
                {
                    return Task.FromException<RoomDetailModel?>(
                        new HttpRequestException("Unauthorized", null, HttpStatusCode.Unauthorized));
                }

                return Task.FromResult<RoomDetailModel?>(new RoomDetailModel
                {
                    Id = "room-401",
                    Title = "Phòng trọ gần ICTU",
                    Status = ListingStatus.Available,
                    IsAvailable = true,
                    LandlordPhone = "*** (Yêu cầu xác thực để xem)"
                });
            });

        _viewModel.RoomId = "room-401";
        await _viewModel.LoadRoomDetailsAsync();

        Assert.Multiple(() =>
        {
            Assert.That(callCount, Is.EqualTo(2));
            Assert.That(_viewModel.HasLoadError, Is.False);
            Assert.That(_viewModel.HasRoom, Is.True);
            Assert.That(_viewModel.RequiresSignInForContact, Is.True);
        });
    }

    [Test]
    public void UnavailableRoom_HidesAddressAndContactAndDisablesSignInPrompt()
    {
        _sessionServiceMock.SetupGet(s => s.IsAuthenticated).Returns(false);
        _viewModel.Room = new RoomDetailModel
        {
            Id = "room-unavailable",
            Status = ListingStatus.Unavailable,
            IsAvailable = false,
            Address = "Should not show"
        };

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.DisplayAddress, Is.EqualTo(LocalizationResourceManager.Instance["Room_AddressHidden"]));
            Assert.That(_viewModel.DisplayPhoneNumber, Is.EqualTo(LocalizationResourceManager.Instance["G4_RoomStatus_15"]));
            Assert.That(_viewModel.HasLandlordContact, Is.False);
            Assert.That(_viewModel.CanCallLandlord, Is.False);
            Assert.That(_viewModel.RequiresSignInForContact, Is.False);
            Assert.That(_viewModel.HasLandlordZalo, Is.False);
        });
    }

    [Test]
    public void StructuredDetailSections_WhenLanguageChanges_UpdateLabelsAndNotify()
    {
        var resources = LocalizationResourceManager.Instance;
        var originalCulture = resources.CurrentCulture;
        try
        {
            resources.SetCulture(CultureInfo.GetCultureInfo("en"));
            _sessionServiceMock.SetupGet(s => s.IsAuthenticated).Returns(false);
            _viewModel.Room = new RoomDetailModel
            {
                Status = ListingStatus.Available,
                IsAvailable = true,
                AvailableRoomCount = 1,
                RentalFees = new RentalFeesApiDto { ElectricityFee = new UtilityFeeApiDto { Amount = 3500, BillingType = "PerKwh" } },
                Facilities = new RoomFacilitiesApiDto { KitchenType = "Private" },
                RentalRules = new RentalRulesApiDto { AllowsPets = true },
                ContactInformation = new ContactInformationApiDto { LandlordType = "Owner" }
            };

            var changed = new List<string?>();
            _viewModel.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

            resources.SetCulture(CultureInfo.GetCultureInfo("vi"));

            Assert.Multiple(() =>
            {
                Assert.That(_viewModel.AvailabilityItems[0].Label, Is.EqualTo("Số phòng còn trống"));
                Assert.That(_viewModel.FeeItems[0].Label, Is.EqualTo("Tiền điện"));
                Assert.That(_viewModel.FacilityItems[0].Label, Is.EqualTo("Bếp"));
                Assert.That(_viewModel.ExtendedRuleItems[0].Label, Is.EqualTo("Cho phép thú cưng"));
                Assert.That(_viewModel.LandlordTypeDisplay, Is.EqualTo("Chủ nhà"));
                Assert.That(_viewModel.DisplayPhoneNumber, Is.EqualTo("Đăng nhập để xem số điện thoại chủ trọ"));
                Assert.That(changed, Does.Contain(nameof(RoomDetailViewModel.AvailabilityItems)));
                Assert.That(changed, Does.Contain(nameof(RoomDetailViewModel.FeeItems)));
                Assert.That(changed, Does.Contain(nameof(RoomDetailViewModel.FacilityItems)));
                Assert.That(changed, Does.Contain(nameof(RoomDetailViewModel.ExtendedRuleItems)));
                Assert.That(changed, Does.Contain(nameof(RoomDetailViewModel.DisplayPhoneNumber)));
            });
        }
        finally
        {
            resources.SetCulture(originalCulture);
        }
    }
}
