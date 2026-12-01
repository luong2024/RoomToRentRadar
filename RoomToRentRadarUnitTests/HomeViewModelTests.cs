using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Core.Models.Authentication;
using RoomToRentRadar.ViewModels.Home;

namespace RoomToRentRadarUnitTests;

[TestFixture]
public class HomeViewModelTests
{
    [Test]
    public async Task NavigateToAuthAsync_UsesTheUniqueAuthenticationShellRoute()
    {
        var navigation = new FakeNavigationService();
        var viewModel = new HomeViewModel(navigation);

        await viewModel.NavigateToAuthAsync();

        Assert.That(navigation.LastRoute, Is.EqualTo("//auth/login"));
    }

    [Test]
    public void InitialState_WhenUnauthenticated_IsNotAuthenticatedIsTrueAndIsAuthenticatedIsFalse()
    {
        var session = new FakeSessionService(user: null);
        var viewModel = new HomeViewModel(new FakeNavigationService(), sessionService: session);

        Assert.That(viewModel.IsNotAuthenticated, Is.True);
        Assert.That(viewModel.IsAuthenticated, Is.False);
    }

    [Test]
    public void InitialState_WhenAuthenticated_IsNotAuthenticatedIsFalseAndIsAuthenticatedIsTrue()
    {
        var user = CreateTestUser();
        var session = new FakeSessionService(user);
        var viewModel = new HomeViewModel(new FakeNavigationService(), sessionService: session);

        Assert.That(viewModel.IsNotAuthenticated, Is.False);
        Assert.That(viewModel.IsAuthenticated, Is.True);
    }

    [Test]
    public async Task SessionState_WhenUserLogsIn_UpdatesAuthenticationProperties()
    {
        var session = new FakeSessionService(user: null);
        var viewModel = new HomeViewModel(new FakeNavigationService(), sessionService: session);

        Assert.That(viewModel.IsNotAuthenticated, Is.True);
        Assert.That(viewModel.IsAuthenticated, Is.False);

        var user = CreateTestUser();
        session.SetAuthenticatedUser(user);

        Assert.That(viewModel.IsNotAuthenticated, Is.False);
        Assert.That(viewModel.IsAuthenticated, Is.True);
    }

    [Test]
    public async Task SessionState_WhenUserLogsOut_RestoresUnauthenticatedProperties()
    {
        var user = CreateTestUser();
        var session = new FakeSessionService(user);
        var viewModel = new HomeViewModel(new FakeNavigationService(), sessionService: session);

        Assert.That(viewModel.IsNotAuthenticated, Is.False);
        Assert.That(viewModel.IsAuthenticated, Is.True);

        session.SetAuthenticatedUser(null);
        await Task.CompletedTask;

        Assert.That(viewModel.IsNotAuthenticated, Is.True);
        Assert.That(viewModel.IsAuthenticated, Is.False);
    }

    private static AuthUser CreateTestUser() => new(
        Id: Guid.NewGuid(),
        Email: "student@ictu.edu.vn",
        Role: "Student",
        Provider: "Local",
        IsActive: true);

    private sealed class FakeNavigationService : INavigationService
    {
        public string? LastRoute { get; private set; }

        public Task GoToAsync(string route)
        {
            LastRoute = route;
            return Task.CompletedTask;
        }

        public Task GoToAsync(string route, IDictionary<string, object> parameters) => GoToAsync(route);

        public void OpenFlyout()
        {
        }
    }

    private sealed class FakeSessionService(AuthUser? user) : IAuthSessionState
    {
        public bool IsAuthenticated => CurrentUser is not null;
        public bool IsInitialized => true;
        public AuthUser? CurrentUser { get; private set; } = user;
        public event EventHandler<AuthUser?>? CurrentUserChanged;

        public void SetAuthenticatedUser(AuthUser? authUser)
        {
            CurrentUser = authUser;
            CurrentUserChanged?.Invoke(this, authUser);
        }

        public Task EnsureInitializedAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
