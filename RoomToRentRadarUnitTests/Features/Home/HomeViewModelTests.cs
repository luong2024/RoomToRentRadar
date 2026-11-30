using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Features.Home.ViewModels;

namespace RoomToRentRadarUnitTests.Features.Home;

[TestFixture]
public class HomeViewModelTests
{
    [Test]
    public async Task ExploreRoomsCommand_WhenExecuted_NavigatesToRoomsRoute()
    {
        // Arrange
        var navigationService = new FakeNavigationService();
        var vm = new HomeViewModel(navigationService);

        // Act
        await vm.ExploreRoomsCommand.ExecuteAsync(null);

        // Assert
        Assert.That(navigationService.NavigatedRoutes, Is.EqualTo(new[] { $"//{AppRoutes.RoomListings}" }));
    }

    [Test]
    public async Task ExploreRoomsCommand_WhenQuickSearchTextEntered_ForwardsEncodedKeywordToRoomsRoute()
    {
        // Arrange
        var navigationService = new FakeNavigationService();
        var vm = new HomeViewModel(navigationService)
        {
            QuickSearchText = "  Điều hòa Z115  "
        };

        // Act
        await vm.ExploreRoomsCommand.ExecuteAsync(null);
        await vm.SearchFromHomeCommand.ExecuteAsync(null);

        // Assert
        var expectedRoute = $"//{AppRoutes.RoomListings}?search={Uri.EscapeDataString("Điều hòa Z115")}";
        Assert.That(navigationService.NavigatedRoutes, Is.EqualTo(new[] { expectedRoute, expectedRoute }));
    }

    [Test]
    public void Subtitle_ByDefault_MentionsIctuWelcomeHeading()
    {
        // Arrange
        var vm = new HomeViewModel(new FakeNavigationService());

        // Assert
        Assert.That(vm.Subtitle, Is.EqualTo("Tìm phòng trọ lý tưởng quanh ĐH CNTT&TT (ICTU)"));
    }

    private sealed class FakeNavigationService : INavigationService
    {
        public List<string> NavigatedRoutes { get; } = [];

        public Task GoToAsync(string route)
        {
            NavigatedRoutes.Add(route);
            return Task.CompletedTask;
        }
    }
}
