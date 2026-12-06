using Microsoft.Extensions.DependencyInjection;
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
        var viewModel = new RoomComparisonViewModel(selection, travel.Object, new AmenityRoomSecurityInfoProvider());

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
        var viewModel = new RoomComparisonViewModel(selection, travel.Object, new AmenityRoomSecurityInfoProvider());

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
        var viewModel = new RoomComparisonViewModel(selection, travel.Object, new AmenityRoomSecurityInfoProvider());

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
        using var provider = services.BuildServiceProvider();
        var selection = provider.GetRequiredService<RoomComparisonSelection>();
        var room = Room("a");
        foreach (var name in new[] { " CCTV ", "camera an ninh", "LockedGate", "Bảo vệ", "Access control" })
        {
            room.Amenities.Add(new RoomAmenityModel { Name = name });
        }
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
        var viewModel = new RoomComparisonViewModel(selection, Mock.Of<ITravelTimeService>(), new AmenityRoomSecurityInfoProvider());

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
        var viewModel = new RoomComparisonViewModel(selection, Mock.Of<ITravelTimeService>(), security.Object);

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
        var viewModel = new RoomComparisonViewModel(selection, Mock.Of<ITravelTimeService>(), security.Object);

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
