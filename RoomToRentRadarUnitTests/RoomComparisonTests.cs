using System.Globalization;
using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;
using Moq;
using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Core.Localization;
using RoomToRentRadar.Core.Models.Authentication;
using RoomToRentRadar.Infrastructure.Services;
using RoomToRentRadar.Infrastructure.DependencyInjection;
using RoomToRentRadar.Models.RoomDetails;
using RoomToRentRadar.Services.RoomDetails;
using RoomToRentRadar.Services.RoomListings;
using RoomToRentRadar.ViewModels.RoomDetails;
using RoomToRentRadar.Views.RoomDetails;

namespace RoomToRentRadarUnitTests;

[TestFixture]
public sealed class RoomComparisonTests
{
    [Test]
    public void Add_RejectsDuplicateAndFourthRoom_ThenAllowsReplacement()
    {
        var selection = new RoomComparisonSelection(Mock.Of<IAuthenticationSessionService>());

        Assert.That(selection.Add(Room("a")), Is.EqualTo(AddRoomToComparisonResult.Added));
        Assert.That(selection.Add(Room("b")), Is.EqualTo(AddRoomToComparisonResult.Added));
        Assert.That(selection.Add(Room("c")), Is.EqualTo(AddRoomToComparisonResult.Added));
        Assert.That(selection.Add(Room(" a ")), Is.EqualTo(AddRoomToComparisonResult.AlreadySelected));
        Assert.That(selection.Add(Room("d")), Is.EqualTo(AddRoomToComparisonResult.LimitReached));
        Assert.That(selection.GetRooms().Select(room => room.Id), Is.EqualTo(new[] { "a", "b", "c" }));

        selection.Remove("b");

        Assert.That(selection.Add(Room("d")), Is.EqualTo(AddRoomToComparisonResult.Added));
        Assert.That(selection.GetRooms().Select(room => room.Id), Is.EqualTo(new[] { "a", "c", "d" }));
    }

    [Test]
    public void Add_CopiesRoomFactsAndDistinguishesMissingDepositFromZero()
    {
        var selection = new RoomComparisonSelection(Mock.Of<IAuthenticationSessionService>());
        var first = Room("a");
        first.Amenities.Add(new RoomAmenityModel { Name = "Wi-Fi" });
        first.Amenities.Add(new RoomAmenityModel { Name = "wi-fi" });
        var second = Room("b");
        second.Deposit = 0;

        selection.Add(first);
        selection.Add(second);
        first.Amenities.Clear();
        first.Price = 0;

        var rooms = selection.GetRooms();
        Assert.Multiple(() =>
        {
            Assert.That(rooms[0].Rent, Is.EqualTo(1_200_000));
            Assert.That(rooms[0].AreaSquareMeters, Is.EqualTo(18.5));
            Assert.That(rooms[0].Amenities, Is.EqualTo(new[] { "Wi-Fi" }));
            Assert.That(rooms[0].Deposit, Is.Null);
            Assert.That(rooms[1].Deposit, Is.Zero);
        });
    }

    [Test]
    public void GetRooms_ClearsSelectionWhenSessionChanges()
    {
        var session = new Mock<IAuthenticationSessionService>();
        session.SetupGet(value => value.SessionEpoch).Returns(1L);
        var selection = new RoomComparisonSelection(session.Object);
        selection.Add(Room("a"));

        session.SetupGet(value => value.SessionEpoch).Returns(2L);

        Assert.That(selection.GetRooms(), Is.Empty);
        Assert.That(selection.Add(Room("a")), Is.EqualTo(AddRoomToComparisonResult.Added));
    }

    [Test]
    public async Task Refresh_UsesSameCampusForEachRoomAndOmitsStraightLineFallback()
    {
        var selection = new RoomComparisonSelection(Mock.Of<IAuthenticationSessionService>());
        selection.Add(Room("a"));
        selection.Add(Room("b"));
        selection.Add(Room("c"));
        var travel = new Mock<ITravelTimeService>(MockBehavior.Strict);
        SetRoute(travel, "a", Task.FromResult<TravelInfo?>(new TravelInfo(1.25, 5, false)));
        SetRoute(travel, "b", Task.FromResult<TravelInfo?>(new TravelInfo(0.1, null, true)));
        SetRoute(travel, "c", Task.FromResult<TravelInfo?>(null));
        var viewModel = CreateViewModel(selection, travel.Object, new AmenityRoomSecurityInfoProvider());

        await viewModel.RefreshAsync();

        var strings = LocalizationResourceManager.Instance;
        Assert.Multiple(() =>
        {
            Assert.That(viewModel.Columns.Select(column => column.Room.Id), Is.EqualTo(new[] { "a", "b", "c" }));
            Assert.That(viewModel.Columns.Select(column => column.TravelText), Is.EqualTo(new[]
            {
                string.Format(strings.CurrentCulture, strings["Comparison_RouteMetrics"], 1.25, 5),
                strings["Comparison_NoRoute"],
                strings["Comparison_NoRoute"]
            }));
            Assert.That(viewModel.IsLoading, Is.False);
        });
        travel.VerifyAll();
    }

    [Test]
    public async Task RemoveRoom_WhenRouteCompletesLate_KeepsRoomRemoved()
    {
        var selection = new RoomComparisonSelection(Mock.Of<IAuthenticationSessionService>());
        selection.Add(Room("a"));
        selection.Add(Room("b"));
        var pending = new TaskCompletionSource<TravelInfo?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var travel = new Mock<ITravelTimeService>(MockBehavior.Strict);
        SetRoute(travel, "a", pending.Task);
        SetRoute(travel, "b", Task.FromResult<TravelInfo?>(null));
        var viewModel = CreateViewModel(selection, travel.Object, new AmenityRoomSecurityInfoProvider());

        var load = viewModel.RefreshAsync();
        viewModel.RemoveRoomCommand.Execute("a");
        pending.SetResult(new TravelInfo(3, 8, false));
        await load;

        Assert.That(viewModel.Columns.Select(column => column.Room.Id), Is.EqualTo(new[] { "b" }));
        Assert.That(selection.GetRooms().Select(room => room.Id), Is.EqualTo(new[] { "b" }));
    }

    [Test]
    public async Task SynchronizeSession_CancelsPreviousRouteLoadAndClearsColumns()
    {
        var session = new Mock<IAuthenticationSessionService>();
        session.SetupGet(value => value.SessionEpoch).Returns(1L);
        var selection = new RoomComparisonSelection(session.Object);
        selection.Add(Room("a"));
        var pending = new TaskCompletionSource<TravelInfo?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var travel = new Mock<ITravelTimeService>();
        CancellationToken token = default;
        travel.Setup(service => service.GetAsync("a", 21.59, 105.81, It.IsAny<double>(), It.IsAny<double>(),
                It.IsAny<CancellationToken>()))
            .Returns((string _, double? _, double? _, double _, double _, CancellationToken cancellationToken) =>
            {
                token = cancellationToken;
                return pending.Task;
            });
        var viewModel = CreateViewModel(selection, travel.Object, new AmenityRoomSecurityInfoProvider());

        var load = viewModel.RefreshAsync();
        session.SetupGet(value => value.SessionEpoch).Returns(2L);
        await viewModel.SynchronizeSessionAsync();
        pending.SetResult(new TravelInfo(3, 8, false));
        await load;

        Assert.That(token.IsCancellationRequested, Is.True);
        Assert.That(viewModel.Columns, Is.Empty);
        Assert.That(viewModel.IsLoading, Is.False);
    }

    [Test]
    public async Task Refresh_WhenAmenitiesContainKnownFeatures_DisplaysDistinctCriteriaFromRegisteredProvider()
    {
        var services = new ServiceCollection().AddMobileInfrastructure().AddMobileFeatures();
        services.AddSingleton(Mock.Of<IAuthenticationSessionService>());
        services.AddSingleton(Mock.Of<ITravelTimeService>());
        var room = Room("a");
        foreach (var name in new[] { " CCTV ", "camera an ninh", "LockedGate", "Bảo vệ", "Access control" })
        {
            room.Amenities.Add(new RoomAmenityModel { Name = name });
        }
        services.AddSingleton<IRoomDetailService>(DetailsFor(room).Object);
        using var provider = services.BuildServiceProvider();
        var selection = provider.GetRequiredService<RoomComparisonSelection>();
        selection.Add(room);

        var viewModel = provider.GetRequiredService<RoomComparisonViewModel>();
        await viewModel.RefreshAsync();

        var column = viewModel.Columns.Single();
        var strings = LocalizationResourceManager.Instance;
        Assert.That(column.SecurityInfo.Features, Is.EqualTo(new[]
        {
            RoomSecurityFeature.Camera, RoomSecurityFeature.LockedGate, RoomSecurityFeature.Guard, RoomSecurityFeature.AccessControl
        }));
        Assert.That(column.SecurityInfo.Rating, Is.Null);
        Assert.That(column.SecurityText, Is.EqualTo(string.Join(Environment.NewLine, new[]
        {
            strings["Comparison_SecurityFeature_Camera"], strings["Comparison_SecurityFeature_LockedGate"],
            strings["Comparison_SecurityFeature_Guard"], strings["Comparison_SecurityFeature_AccessControl"]
        })));
    }

    [Test]
    public async Task Refresh_WhenAmenitiesAreVagueOrNegated_ShowsMissingSecurityInformation()
    {
        var selection = new RoomComparisonSelection(Mock.Of<IAuthenticationSessionService>());
        var room = Room("a");
        room.Amenities.AddRange(new[] { new RoomAmenityModel { Name = "Security" }, new RoomAmenityModel { Name = "No CCTV" } });
        selection.Add(room);
        var viewModel = CreateViewModel(selection, Mock.Of<ITravelTimeService>(), new AmenityRoomSecurityInfoProvider());

        await viewModel.RefreshAsync();

        var column = viewModel.Columns.Single();
        Assert.That(column.SecurityInfo.Features, Is.Empty);
        Assert.That(column.SecurityText, Is.EqualTo(LocalizationResourceManager.Instance["Comparison_Unknown"]));
    }

    [Test]
    public async Task Refresh_WhenProviderSuppliesRating_DisplaysScoreWithSourceAndKeepsCriteria()
    {
        var selection = new RoomComparisonSelection(Mock.Of<IAuthenticationSessionService>());
        selection.Add(Room("a"));
        var security = new Mock<IRoomSecurityInfoProvider>();
        var rating = new RoomSecurityRating(4.2m, 5, 12, RoomSecurityRatingSource.TenantReviews);
        security.Setup(service => service.GetAsync("a", It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RoomSecurityInfo([RoomSecurityFeature.Camera], rating));
        var viewModel = CreateViewModel(selection, Mock.Of<ITravelTimeService>(), security.Object);

        await viewModel.RefreshAsync();

        var strings = LocalizationResourceManager.Instance;
        var column = viewModel.Columns.Single();
        var expectedRating = string.Format(strings.CurrentCulture, strings["Comparison_SecurityRating"],
            rating.Value, rating.Scale, rating.ReviewCount, strings["Comparison_SecuritySource_TenantReviews"]);
        Assert.That(column.SecurityInfo.Rating, Is.EqualTo(rating));
        Assert.That(column.SecurityText, Is.EqualTo(expectedRating + Environment.NewLine + strings["Comparison_SecurityFeature_Camera"]));
    }

    [Test]
    public async Task Refresh_WhenSecurityLookupFails_KeepsOtherRoomsAndUsesMissingState()
    {
        var selection = new RoomComparisonSelection(Mock.Of<IAuthenticationSessionService>());
        selection.Add(Room("a"));
        selection.Add(Room("b"));
        var security = new Mock<IRoomSecurityInfoProvider>(MockBehavior.Strict);
        security.Setup(service => service.GetAsync("a", It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException());
        security.Setup(service => service.GetAsync("b", It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RoomSecurityInfo([RoomSecurityFeature.Guard]));
        var viewModel = CreateViewModel(selection, Mock.Of<ITravelTimeService>(), security.Object);

        await viewModel.RefreshAsync();

        Assert.That(viewModel.Columns.Select(column => column.Room.Id), Is.EqualTo(new[] { "a", "b" }));
        Assert.That(viewModel.Columns[0].SecurityInfo.Features, Is.Empty);
        Assert.That(viewModel.Columns[1].SecurityInfo.Features, Is.EqualTo(new[] { RoomSecurityFeature.Guard }));
        Assert.That(viewModel.IsLoading, Is.False);
    }

    [Test]
    public async Task DetailCommands_AddLoadedRoomAndOpenPublicComparisonRoute()
    {
        var session = Mock.Of<IAuthenticationSessionService>();
        var selection = new RoomComparisonSelection(session);
        string? route = null;
        var viewModel = new RoomDetailViewModel(Mock.Of<IRoomDetailService>(), Mock.Of<IErrorHandler>(), session,
            Mock.Of<IFavouritesCoordinator>(), Mock.Of<IFavouriteIdsReader>(),
            navigateAsync: target => { route = target; return Task.CompletedTask; }, comparisonSelection: selection);

        viewModel.AddToComparisonCommand.Execute(null);
        Assert.That(selection.GetRooms(), Is.Empty);

        viewModel.Room = Room("a");
        viewModel.AddToComparisonCommand.Execute(null);
        await viewModel.OpenComparisonCommand.ExecuteAsync(null);

        Assert.That(selection.GetRooms().Single().Id, Is.EqualTo("a"));
        Assert.That(route, Is.EqualTo(AppRoutes.RoomComparison));
        var guard = new RouteGuardService(session);
        var student = new AuthUser(Guid.NewGuid(), "student@example.com", UserRoleConstants.Student, "LOCAL", true);
        Assert.That(guard.EvaluateRouteAccess(route, null), Is.EqualTo(RouteAccessStatus.Allowed));
        Assert.That(guard.ResolvePostLoginRedirectRoute(route, student), Is.EqualTo(AppRoutes.RoomComparison));
    }

    [Test]
    public async Task Refresh_UpdatesPriceDepositAreaAndAmenitiesInPlace()
    {
        var selection = new RoomComparisonSelection(Mock.Of<IAuthenticationSessionService>());
        selection.Add(Room("a"));
        var latest = Room("a");
        latest.Price = 1_900_000;
        latest.Deposit = 500_000;
        latest.AreaSquareMeters = 24;
        latest.Amenities.Add(new RoomAmenityModel { Name = "CCTV" });
        var details = DetailsFor(latest);
        var viewModel = CreateViewModel(selection, Mock.Of<ITravelTimeService>(), new AmenityRoomSecurityInfoProvider(), details.Object);

        await viewModel.RefreshAsync();

        var column = viewModel.Columns.Single();
        Assert.Multiple(() =>
        {
            Assert.That(column.Room, Is.SameAs(selection.GetRooms().Single()));
            Assert.That(column.Room.Rent, Is.EqualTo(1_900_000));
            Assert.That(column.Room.Deposit, Is.EqualTo(500_000));
            Assert.That(column.Room.AreaSquareMeters, Is.EqualTo(24));
            Assert.That(column.Room.Amenities, Is.EqualTo(new[] { "CCTV" }));
            Assert.That(column.SecurityInfo.Features, Is.EqualTo(new[] { RoomSecurityFeature.Camera }));
        });
    }

    [Test]
    public async Task Refresh_WhenStaleRoomIsAddedAgainAndReloadFails_KeepsLastSuccessfulSnapshot()
    {
        var selection = new RoomComparisonSelection(Mock.Of<IAuthenticationSessionService>());
        var staleDetail = Room("a");
        selection.Add(staleDetail);
        var latest = Room("a");
        latest.Price = 1_900_000;
        var details = new Mock<IRoomDetailService>();
        details.SetupSequence(service => service.GetRoomDetailAsync("a", It.IsAny<CancellationToken>()))
            .ReturnsAsync(latest)
            .ThrowsAsync(new HttpRequestException("Details failed", null, HttpStatusCode.ServiceUnavailable));
        var viewModel = CreateViewModel(selection, Mock.Of<ITravelTimeService>(), new AmenityRoomSecurityInfoProvider(), details.Object);

        await viewModel.RefreshAsync();
        var lastSuccessfulSnapshot = viewModel.Columns.Single().Room;

        Assert.That(selection.Add(staleDetail), Is.EqualTo(AddRoomToComparisonResult.AlreadySelected));
        await viewModel.RefreshAsync();

        var column = viewModel.Columns.Single();
        Assert.Multiple(() =>
        {
            Assert.That(column.IsStale, Is.True);
            Assert.That(column.Room.Rent, Is.EqualTo(1_900_000));
            Assert.That(column.Room, Is.SameAs(lastSuccessfulSnapshot));
            Assert.That(selection.GetRooms().Single(), Is.SameAs(lastSuccessfulSnapshot));
        });
    }

    [TestCase(ListingStatus.Available, "Card_Available", 1)]
    [TestCase(ListingStatus.Rented, "G4_RoomStatus_11", 0)]
    [TestCase(ListingStatus.Unavailable, "G4_RoomStatus_12", 0)]
    public async Task Refresh_ShowsLatestListingStatusAndRequestsRoutesOnlyForAvailableRooms(
        ListingStatus status, string statusKey, int expectedRouteCalls)
    {
        var selection = new RoomComparisonSelection(Mock.Of<IAuthenticationSessionService>());
        selection.Add(Room("a"));
        var latest = Room("a");
        latest.Status = status;
        var travel = new Mock<ITravelTimeService>();
        var viewModel = CreateViewModel(selection, travel.Object, new AmenityRoomSecurityInfoProvider(), DetailsFor(latest).Object);

        await viewModel.RefreshAsync();

        Assert.That(viewModel.Columns.Single().Room.Status, Is.EqualTo(status));
        Assert.That(viewModel.Columns.Single().StatusText, Is.EqualTo(LocalizationResourceManager.Instance[statusKey]));
        travel.Verify(service => service.GetAsync("a", It.IsAny<double?>(), It.IsAny<double?>(),
            It.IsAny<double>(), It.IsAny<double>(), It.IsAny<CancellationToken>()), Times.Exactly(expectedRouteCalls));
    }

    [TestCase(HttpStatusCode.NotFound, false)]
    [TestCase(HttpStatusCode.ServiceUnavailable, true)]
    public async Task Refresh_WhenRoomDetailsFail_DistinguishesMissingListingFromTemporaryFailure(
        HttpStatusCode statusCode, bool isStale)
    {
        var selection = new RoomComparisonSelection(Mock.Of<IAuthenticationSessionService>());
        selection.Add(Room("a"));
        var details = new Mock<IRoomDetailService>();
        details.Setup(service => service.GetRoomDetailAsync("a", It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("Details failed", null, statusCode));
        var viewModel = CreateViewModel(selection, Mock.Of<ITravelTimeService>(), new AmenityRoomSecurityInfoProvider(), details.Object);

        await viewModel.RefreshAsync();

        var column = viewModel.Columns.Single();
        Assert.Multiple(() =>
        {
            Assert.That(column.IsStale, Is.EqualTo(isStale));
            Assert.That(column.Room.Rent, Is.EqualTo(isStale ? (decimal?)1_200_000 : null));
            Assert.That(column.Room.Status, Is.EqualTo(isStale ? ListingStatus.Available : ListingStatus.Unavailable));
        });
    }

    [Test]
    public async Task Refresh_WhenTravelThrows_OnlyTheFailingRoomHasNoRoute()
    {
        var selection = new RoomComparisonSelection(Mock.Of<IAuthenticationSessionService>());
        selection.Add(Room("a"));
        selection.Add(Room("b"));
        var travel = new Mock<ITravelTimeService>(MockBehavior.Strict);
        SetRoute(travel, "a", Task.FromException<TravelInfo?>(new InvalidOperationException("Route provider failed")));
        SetRoute(travel, "b", Task.FromResult<TravelInfo?>(new TravelInfo(1.25, 5, false)));
        var viewModel = CreateViewModel(selection, travel.Object, new AmenityRoomSecurityInfoProvider());

        await viewModel.RefreshAsync();

        var strings = LocalizationResourceManager.Instance;
        Assert.That(viewModel.Columns.Select(column => column.TravelText), Is.EqualTo(new[]
        {
            strings["Comparison_NoRoute"],
            string.Format(strings.CurrentCulture, strings["Comparison_RouteMetrics"], 1.25, 5)
        }));
        Assert.That(viewModel.IsLoading, Is.False);
        travel.VerifyAll();
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task Refresh_WhenPreviousDetailsFinishLate_KeepsNewSelectionFacts(bool leavePageFirst)
    {
        var selection = new RoomComparisonSelection(Mock.Of<IAuthenticationSessionService>());
        selection.Add(Room("a"));
        var previous = new TaskCompletionSource<RoomDetailModel?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var latest = Room("a");
        latest.Price = 2_000_000;
        var details = new Mock<IRoomDetailService>();
        details.SetupSequence(service => service.GetRoomDetailAsync("a", It.IsAny<CancellationToken>()))
            .Returns(previous.Task)
            .ReturnsAsync(latest);
        var viewModel = CreateViewModel(selection, Mock.Of<ITravelTimeService>(), new AmenityRoomSecurityInfoProvider(), details.Object);

        var oldLoad = viewModel.RefreshAsync();
        if (leavePageFirst)
        {
            viewModel.CancelLoad();
        }

        await viewModel.RefreshAsync();
        previous.SetResult(Room("a"));
        await oldLoad;

        Assert.That(viewModel.Columns.Single().Room.Rent, Is.EqualTo(2_000_000));
        Assert.That(selection.GetRooms().Single().Rent, Is.EqualTo(2_000_000));
        Assert.That(viewModel.IsLoading, Is.False);
    }

    [Test]
    public void Detail_WhenSessionChanges_NotifiesComparisonCountAndClearsFeedback()
    {
        var session = new Mock<IAuthenticationSessionService>();
        var selection = new RoomComparisonSelection(session.Object);
        var detail = CreateDetailViewModel(session.Object, selection);
        detail.Room = Room("a");
        detail.AddToComparisonCommand.Execute(null);
        var changed = new List<string?>();
        detail.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        session.SetupGet(value => value.SessionEpoch).Returns(2L);
        session.Raise(value => value.CurrentUserChanged += null, session.Object, null!);

        var strings = LocalizationResourceManager.Instance;
        Assert.Multiple(() =>
        {
            Assert.That(changed, Does.Contain(nameof(RoomDetailViewModel.ViewComparisonText)));
            Assert.That(detail.ViewComparisonText, Is.EqualTo(string.Format(strings.CurrentCulture,
                strings["Comparison_View"], 0, RoomComparisonSelection.MaximumRooms)));
            Assert.That(detail.ComparisonMessage, Is.Null);
        });
    }

    [Test]
    [NonParallelizable]
    public async Task CultureChange_ReformatsLoadedRowsAndNotifiesDetailComparisonText()
    {
        var strings = LocalizationResourceManager.Instance;
        var original = strings.CurrentCulture;
        var session = Mock.Of<IAuthenticationSessionService>();
        var selection = new RoomComparisonSelection(session);
        var detail = CreateDetailViewModel(session, selection);
        detail.Room = Room("a");
        detail.Room.Deposit = 500_000;
        detail.Room.Amenities.Add(new RoomAmenityModel { Name = "CCTV" });
        detail.AddToComparisonCommand.Execute(null);
        var travel = new Mock<ITravelTimeService>(MockBehavior.Strict);
        SetRoute(travel, "a", Task.FromResult<TravelInfo?>(new TravelInfo(1.25, 5, false)));
        var viewModel = CreateViewModel(selection, travel.Object, new AmenityRoomSecurityInfoProvider());
        var changed = new List<string?>();
        detail.PropertyChanged += (_, args) => changed.Add(args.PropertyName);
        try
        {
            strings.SetCulture(CultureInfo.GetCultureInfo("en"));
            await viewModel.RefreshAsync();
            var column = viewModel.Columns.Single();
            strings.SetCulture(CultureInfo.GetCultureInfo("vi"));

            Assert.Multiple(() =>
            {
                Assert.That(column.RentText, Is.EqualTo("1.200.000 ₫ / tháng"));
                Assert.That(column.DepositText, Is.EqualTo("500.000 ₫"));
                Assert.That(column.AreaText, Is.EqualTo("18,5 m²"));
                Assert.That(column.TravelText, Is.EqualTo(string.Format(strings.CurrentCulture,
                    strings["Comparison_RouteMetrics"], 1.25, 5)));
                Assert.That(column.SecurityText, Is.EqualTo(strings["Comparison_SecurityFeature_Camera"]));
                Assert.That(column.RemoveDescription, Is.EqualTo(string.Format(strings.CurrentCulture,
                    strings["Comparison_RemoveRoom"], column.Room.Title)));
                Assert.That(changed, Does.Contain(nameof(RoomDetailViewModel.ViewComparisonText)));
                Assert.That(changed, Does.Contain(nameof(RoomDetailViewModel.ComparisonMessage)));
                Assert.That(detail.ComparisonMessage, Is.EqualTo(strings["Comparison_Added"]));
            });
        }
        finally
        {
            strings.SetCulture(original);
        }
    }

    [TestCase(1)]
    [TestCase(3)]
    public async Task ShareImage_WhenRoomsAreReady_SnapshotsEveryDisplayedRowAndRoomInOrder(int roomCount)
    {
        var selection = new RoomComparisonSelection(Mock.Of<IAuthenticationSessionService>());
        for (var i = 1; i <= roomCount; i++)
        {
            var room = Room($"room-{i}");
            room.Title = $"Phòng trọ số {i}";
            room.Deposit = 200_000 * i;
            room.Amenities.Add(new RoomAmenityModel { Name = "CCTV" });
            selection.Add(room);
        }

        var viewModel = CreateViewModel(selection, Mock.Of<ITravelTimeService>(), new AmenityRoomSecurityInfoProvider());
        await viewModel.RefreshAsync();
        RoomComparisonImage? captured = null;

        await viewModel.ShareImageAsync((image, _) =>
        {
            captured = image;
            return Task.CompletedTask;
        }, CancellationToken.None);

        Assert.That(captured, Is.Not.Null);
        var image = captured!;
        var strings = LocalizationResourceManager.Instance;
        var column = viewModel.Columns[0];
        Assert.Multiple(() =>
        {
            Assert.That(image.Title, Is.EqualTo(strings["Comparison_Title"]));
            Assert.That(image.RouteDescription, Is.EqualTo(strings["Comparison_DrivingToCampus"]));
            Assert.That(image.Headings, Has.Count.EqualTo(8));
            Assert.That(image.Columns.Select(values => values[0].Text),
                Is.EqualTo(Enumerable.Range(1, roomCount).Select(i => $"Phòng trọ số {i}")));
            Assert.That(image.Columns[0].Select(cell => cell.Text), Is.EqualTo(new[]
            {
                column.Title, column.RentText, column.DepositText, column.AreaText,
                column.TravelText, column.AmenitiesText, column.SecurityText, column.StatusText
            }));
            Assert.That(image.Columns[0][2].Badge,
                Is.EqualTo(roomCount > 1 ? strings["Comparison_LowestDeposit"] : null));
        });
    }

    [Test]
    public void ExportLayout_PreservesAllLocalizedAdvantageLabelsInTheirCells()
    {
        var columns = new[]
        {
            new RoomComparisonColumn(new RoomComparisonItem("west", "Phòng Tây ICTU", 1_600_000, 0, 22, null, null, [], ListingStatus.Available))
                { Advantages = ComparisonAdvantage.Area | ComparisonAdvantage.Deposit },
            new RoomComparisonColumn(new RoomComparisonItem("south", "Phòng Nam ICTU", 1_300_000, 300_000, 18, null, null, [], ListingStatus.Available))
                { Advantages = ComparisonAdvantage.Rent },
            new RoomComparisonColumn(new RoomComparisonItem("north", "Phòng Bắc ICTU", 1_450_000, 500_000, 20, null, null, [], ListingStatus.Available))
                { Advantages = ComparisonAdvantage.DrivingTime }
        };
        columns[2].SetRoute(new TravelInfo(1.2, 5, false));
        var strings = LocalizationResourceManager.Instance;
        var image = RoomComparisonImage.From(columns);
        var table = (Grid)RoomComparisonImageView.CreateView(image).Children[1];

        string[] CellText(int row, int column) => table.Children.OfType<VerticalStackLayout>()
            .Single(cell => Grid.GetRow(cell) == row && Grid.GetColumn(cell) == column)
            .Children.Cast<Label>().Select(label => label.Text).ToArray();

        Assert.Multiple(() =>
        {
            Assert.That(table.ColumnDefinitions, Has.Count.EqualTo(4));
            Assert.That(table.RowDefinitions, Has.Count.EqualTo(8));
            Assert.That(CellText(0, 3), Is.EqualTo(new[] { "Phòng Bắc ICTU" }));
            Assert.That(CellText(1, 2), Is.EqualTo(new[] { columns[1].RentText, strings["Comparison_LowestRent"] }));
            Assert.That(CellText(2, 1), Is.EqualTo(new[] { columns[0].DepositText, strings["Comparison_LowestDeposit"] }));
            Assert.That(CellText(3, 1), Is.EqualTo(new[] { columns[0].AreaText, strings["Comparison_LargestArea"] }));
            Assert.That(CellText(4, 3), Is.EqualTo(new[] { columns[2].TravelText, strings["Comparison_FastestDrive"] }));
            Assert.That(CellText(1, 1), Is.EqualTo(new[] { columns[0].RentText }));
            Assert.That(CellText(7, 3), Is.EqualTo(new[] { columns[2].StatusText }));
        });
    }

    [Test]
    public async Task ShareImage_WhenComparisonIsEmptyOrLoading_DoesNotExport()
    {
        var selection = new RoomComparisonSelection(Mock.Of<IAuthenticationSessionService>());
        var pending = new TaskCompletionSource<RoomDetailModel?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var details = new Mock<IRoomDetailService>();
        details.Setup(service => service.GetRoomDetailAsync("a", It.IsAny<CancellationToken>())).Returns(pending.Task);
        var viewModel = CreateViewModel(selection, Mock.Of<ITravelTimeService>(), new AmenityRoomSecurityInfoProvider(), details.Object);
        var exports = 0;
        Task Export(RoomComparisonImage _, CancellationToken token)
        {
            exports++;
            return Task.CompletedTask;
        }

        await viewModel.ShareImageAsync(Export, CancellationToken.None);
        selection.Add(Room("a"));
        var refresh = viewModel.RefreshAsync();
        await viewModel.ShareImageAsync(Export, CancellationToken.None);
        pending.SetResult(Room("a"));
        await refresh;

        Assert.That(exports, Is.Zero);
        Assert.That(viewModel.CanShare, Is.True);
    }

    [Test]
    public async Task ShareImage_WhenAlreadySharing_IgnoresSecondRequestAndAllowsRetryAfterFailure()
    {
        var selection = new RoomComparisonSelection(Mock.Of<IAuthenticationSessionService>());
        selection.Add(Room("a"));
        var viewModel = CreateViewModel(selection, Mock.Of<ITravelTimeService>(), new AmenityRoomSecurityInfoProvider());
        await viewModel.RefreshAsync();
        var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var exports = 0;

        var firstShare = viewModel.ShareImageAsync((_, _) => pending.Task, CancellationToken.None);
        await viewModel.ShareImageAsync((_, _) =>
        {
            exports++;
            return Task.CompletedTask;
        }, CancellationToken.None);
        pending.SetException(new IOException("Cannot write image"));
        Assert.ThrowsAsync<IOException>(async () => await firstShare);

        Assert.That(exports, Is.Zero);
        Assert.That(viewModel.CanShare, Is.True);
    }

    [Test]
    public async Task ShareImage_WhenSessionChangesBeforePageRefresh_DoesNotExportOldRooms()
    {
        var session = new Mock<IAuthenticationSessionService>();
        var selection = new RoomComparisonSelection(session.Object);
        selection.Add(Room("a"));
        var viewModel = CreateViewModel(selection, Mock.Of<ITravelTimeService>(), new AmenityRoomSecurityInfoProvider());
        await viewModel.RefreshAsync();
        session.SetupGet(service => service.SessionEpoch).Returns(2L);
        var exports = 0;

        await viewModel.ShareImageAsync((_, _) =>
        {
            exports++;
            return Task.CompletedTask;
        }, CancellationToken.None);

        Assert.That(exports, Is.Zero);
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task Refresh_MarksAdvantagesOnlyForCurrentAvailableRooms(bool staleThirdRoom)
    {
        var selection = new RoomComparisonSelection(Mock.Of<IAuthenticationSessionService>());
        var first = Room("a");
        first.Price = 1_000_000;
        first.Deposit = 500_000;
        var second = Room("b");
        second.Price = 1_300_000;
        second.Deposit = 0;
        second.AreaSquareMeters = 24;
        var third = Room("c");
        third.Price = 500_000;
        third.Deposit = 0;
        third.AreaSquareMeters = 30;
        third.Status = staleThirdRoom ? ListingStatus.Available : ListingStatus.Rented;
        selection.Add(first);
        selection.Add(second);
        selection.Add(third);
        var details = DetailsFor(first, second, third);
        if (staleThirdRoom)
        {
            details.Setup(service => service.GetRoomDetailAsync("c", It.IsAny<CancellationToken>()))
                .ThrowsAsync(new HttpRequestException());
        }
        var travel = new Mock<ITravelTimeService>();
        SetRoute(travel, "a", Task.FromResult<TravelInfo?>(new TravelInfo(1.2, 10, false)));
        SetRoute(travel, "b", Task.FromResult<TravelInfo?>(new TravelInfo(1.8, 6, false)));
        SetRoute(travel, "c", Task.FromResult<TravelInfo?>(new TravelInfo(0.4, 2, false)));
        var viewModel = CreateViewModel(selection, travel.Object, new AmenityRoomSecurityInfoProvider(), details.Object);

        await viewModel.RefreshAsync();

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.Columns[0].HasLowestRent, Is.True);
            Assert.That(viewModel.Columns[1].HasLowestDeposit, Is.True);
            Assert.That(viewModel.Columns[1].HasLargestArea, Is.True);
            Assert.That(viewModel.Columns[1].HasFastestDrive, Is.True);
            Assert.That(viewModel.Columns[2].Advantages, Is.EqualTo(ComparisonAdvantage.None));
        });
    }

    [Test]
    public async Task Refresh_DoesNotMarkEqualPricesMissingDepositsOrFallbackRoutes()
    {
        var selection = new RoomComparisonSelection(Mock.Of<IAuthenticationSessionService>());
        var first = Room("a");
        first.Deposit = 300_000;
        var second = Room("b");
        selection.Add(first);
        selection.Add(second);
        var travel = new Mock<ITravelTimeService>();
        SetRoute(travel, "a", Task.FromResult<TravelInfo?>(new TravelInfo(1.2, 10, false)));
        SetRoute(travel, "b", Task.FromResult<TravelInfo?>(new TravelInfo(0.1, 1, true)));
        var viewModel = CreateViewModel(selection, travel.Object, new AmenityRoomSecurityInfoProvider(), DetailsFor(first, second).Object);

        await viewModel.RefreshAsync();

        Assert.That(viewModel.Columns.Select(column => column.Advantages), Is.All.EqualTo(ComparisonAdvantage.None));
    }

    [Test]
    public async Task RemoveRoom_RecalculatesTiedWinnersAndClearsTheLastRoomsAdvantage()
    {
        var selection = new RoomComparisonSelection(Mock.Of<IAuthenticationSessionService>());
        var first = Room("a");
        var second = Room("b");
        var third = Room("c");
        third.Price = 1_800_000;
        selection.Add(first);
        selection.Add(second);
        selection.Add(third);
        var viewModel = CreateViewModel(selection, Mock.Of<ITravelTimeService>(),
            new AmenityRoomSecurityInfoProvider(), DetailsFor(first, second, third).Object);
        await viewModel.RefreshAsync();

        Assert.That(viewModel.Columns.Select(column => column.HasLowestRent), Is.EqualTo(new[] { true, true, false }));
        viewModel.RemoveRoomCommand.Execute("a");
        Assert.That(viewModel.Columns.Select(column => column.HasLowestRent), Is.EqualTo(new[] { true, false }));
        viewModel.RemoveRoomCommand.Execute("c");
        Assert.That(viewModel.Columns.Single().HasLowestRent, Is.False);
    }

    private static RoomDetailViewModel CreateDetailViewModel(IAuthenticationSessionService session, RoomComparisonSelection selection) =>
        new(Mock.Of<IRoomDetailService>(), Mock.Of<IErrorHandler>(), session,
            Mock.Of<IFavouritesCoordinator>(), Mock.Of<IFavouriteIdsReader>(), comparisonSelection: selection);

    private static RoomComparisonViewModel CreateViewModel(RoomComparisonSelection selection,
        ITravelTimeService travel, IRoomSecurityInfoProvider security, IRoomDetailService? details = null)
    {
        if (details is null)
        {
            var rooms = selection.GetRooms().Select(item => new RoomDetailModel
            {
                Id = item.Id,
                Title = item.Title,
                Price = item.Rent!.Value,
                Deposit = item.Deposit,
                AreaSquareMeters = item.AreaSquareMeters!.Value,
                Latitude = item.Latitude,
                Longitude = item.Longitude,
                Status = item.Status,
                Amenities = item.Amenities.Select(name => new RoomAmenityModel { Name = name }).ToList()
            });
            details = DetailsFor(rooms.ToArray()).Object;
        }

        return new RoomComparisonViewModel(selection, travel, security, details);
    }

    private static Mock<IRoomDetailService> DetailsFor(params RoomDetailModel[] rooms)
    {
        var service = new Mock<IRoomDetailService>();
        foreach (var room in rooms)
        {
            service.Setup(item => item.GetRoomDetailAsync(room.Id, It.IsAny<CancellationToken>())).ReturnsAsync(room);
        }

        return service;
    }

    private static RoomDetailModel Room(string id) => new()
    {
        Id = id,
        Title = $"Room {id}",
        Price = 1_200_000,
        AreaSquareMeters = 18.5,
        Latitude = 21.59,
        Longitude = 105.81
    };

    private static void SetRoute(Mock<ITravelTimeService> mock, string id, Task<TravelInfo?> result) =>
        mock.Setup(service => service.GetAsync(id, 21.59, 105.81,
                RoomListingsService.IctuCampusLatitude, RoomListingsService.IctuCampusLongitude,
                It.IsAny<CancellationToken>()))
            .Returns(result);
}
