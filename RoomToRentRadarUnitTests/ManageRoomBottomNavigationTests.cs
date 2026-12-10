using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Maui.Controls;
using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Core.Localization;
using RoomToRentRadar.Core.Models.Authentication;
using RoomToRentRadar.Infrastructure.Services;
using RoomToRentRadar.Views;

namespace RoomToRentRadarUnitTests;

[NonParallelizable]
public class ManageRoomBottomNavigationTests
{
    [Test]
    public async Task SelectAsync_ForManageRoomTab_InvokesCommandUnlessAlreadySelected()
    {
        var app = Application.Current;
        Application.Current = null;
        BottomNavigationView? view = null;
        try
        {
            var requestedTabs = new List<string?>();
            view = new BottomNavigationView
            {
                SelectedTab = AppRoutes.ExploreTab,
                TabCommand = new AsyncRelayCommand<string>(tab =>
                {
                    requestedTabs.Add(tab);
                    return Task.CompletedTask;
                })
            };

            var tabsGrid = GetTabsGrid(view);
            var buttons = tabsGrid.Children.OfType<Button>().ToArray();
            Assert.That(buttons.Length, Is.EqualTo(6));
            Assert.That(buttons.Count(button => button.IsVisible), Is.EqualTo(5));
            Assert.That(buttons[3].Text, Is.EqualTo(LocalizationResourceManager.Instance["BottomNav_ManageRoom"]));
            Assert.That(buttons[4].Text, Is.EqualTo(LocalizationResourceManager.Instance["BottomNav_Moderation"]));
            Assert.That(buttons[4].IsVisible, Is.False);
            Assert.That(buttons[5].Text, Is.EqualTo(LocalizationResourceManager.Instance["BottomNav_Account"]));

            await view.SelectAsync(AppRoutes.MyListings);
            Assert.That(requestedTabs, Is.EqualTo(new[] { AppRoutes.MyListings }));

            view.SelectedTab = AppRoutes.MyListings;
            await view.SelectAsync(AppRoutes.MyListings);
            Assert.That(requestedTabs, Is.EqualTo(new[] { AppRoutes.MyListings }));
        }
        finally
        {
            if (view is not null)
            {
                ReleaseTranslations(GetTabsGrid(view).Children.OfType<Button>());
            }

            Application.Current = app;
        }
    }

    [TestCase(null, true)]
    [TestCase(UserRoleConstants.Landlord, true)]
    [TestCase("landlord", true)]
    [TestCase(UserRoleConstants.Admin, false)]
    [TestCase(UserRoleConstants.Student, false)]
    [TestCase("student", false)]
    public void ShouldShowManageRoomTab_ReflectsUserRole(string? role, bool expectedVisible)
    {
        var user = role is null
            ? null
            : new AuthUser(Guid.NewGuid(), "user@example.com", role, "LOCAL", true);

        Assert.That(BottomNavigationView.ShouldShowManageRoomTab(user), Is.EqualTo(expectedVisible));
    }

    [Test]
    public void AttachSessionState_UpdatesManageRoomVisibilityAndUnsubscribesOnDetach()
    {
        var app = Application.Current;
        Application.Current = null;
        BottomNavigationView? view = null;
        try
        {
            var session = new StubAuthSessionState();
            view = new BottomNavigationView();
            var tabsGrid = GetTabsGrid(view);
            var buttons = tabsGrid.Children.OfType<Button>().ToArray();
            var manageButton = buttons[3];
            var manageColumn = tabsGrid.ColumnDefinitions[3];
            var moderationButton = buttons[4];
            var moderationColumn = tabsGrid.ColumnDefinitions[4];

            view.AttachSessionState(session);
            Assert.That(manageButton.IsVisible, Is.True);
            Assert.That(manageColumn.Width, Is.EqualTo(GridLength.Star));
            Assert.That(moderationButton.IsVisible, Is.False);
            Assert.That(moderationColumn.Width.Value, Is.EqualTo(0));

            session.SetUser(new AuthUser(Guid.NewGuid(), "student@example.com", UserRoleConstants.Student, "LOCAL", true));
            Assert.That(manageButton.IsVisible, Is.False);
            Assert.That(manageColumn.Width.Value, Is.EqualTo(0));
            Assert.That(moderationButton.IsVisible, Is.False);
            Assert.That(moderationColumn.Width.Value, Is.EqualTo(0));

            session.SetUser(new AuthUser(Guid.NewGuid(), "admin@example.com", UserRoleConstants.Admin, "LOCAL", true));
            Assert.That(manageButton.IsVisible, Is.False);
            Assert.That(manageColumn.Width.Value, Is.EqualTo(0));
            Assert.That(moderationButton.IsVisible, Is.True);
            Assert.That(moderationColumn.Width, Is.EqualTo(GridLength.Star));

            session.SetUser(new AuthUser(Guid.NewGuid(), "landlord@example.com", UserRoleConstants.Landlord, "LOCAL", true));
            Assert.That(manageButton.IsVisible, Is.True);
            Assert.That(manageColumn.Width, Is.EqualTo(GridLength.Star));
            Assert.That(moderationButton.IsVisible, Is.False);
            Assert.That(moderationColumn.Width.Value, Is.EqualTo(0));

            // Detaching removes the CurrentUserChanged subscription so subsequent changes do not affect this view.
            view.AttachSessionState(null);
            Assert.That(session.SubscriberCount, Is.EqualTo(0));

            session.SetUser(new AuthUser(Guid.NewGuid(), "student2@example.com", UserRoleConstants.Student, "LOCAL", true));
            Assert.That(manageButton.IsVisible, Is.True);
            Assert.That(moderationButton.IsVisible, Is.False);
        }
        finally
        {
            if (view is not null)
            {
                ReleaseTranslations(GetTabsGrid(view).Children.OfType<Button>());
            }

            Application.Current = app;
        }
    }

    [Test]
    public async Task RouteGuardService_MyListingsShellRoute_ProtectsAccessByRole()
    {
        var session = new StubAuthSessionState { IsInitialized = true };
        var guard = new RouteGuardService(session);

        var guestDecision = await guard.InterceptNavigationAsync("//my-listings");
        Assert.That(guestDecision.Status, Is.EqualTo(RouteAccessStatus.RequiresAuthentication));
        Assert.That(guestDecision.RedirectRoute, Is.EqualTo(RouteGuardService.BuildLoginRedirectRoute("//my-listings")));

        session.SetUser(new AuthUser(Guid.NewGuid(), "student@example.com", UserRoleConstants.Student, "LOCAL", true));
        var studentDecision = await guard.InterceptNavigationAsync("//my-listings");
        Assert.That(studentDecision.Status, Is.EqualTo(RouteAccessStatus.AccessDeniedRoleMismatch));

        session.SetUser(new AuthUser(Guid.NewGuid(), "admin@example.com", UserRoleConstants.Admin, "LOCAL", true));
        var adminDecision = await guard.InterceptNavigationAsync("//my-listings");
        Assert.That(adminDecision.Status, Is.EqualTo(RouteAccessStatus.AccessDeniedRoleMismatch));

        session.SetUser(new AuthUser(Guid.NewGuid(), "landlord@example.com", UserRoleConstants.Landlord, "LOCAL", true));
        var landlordDecision = await guard.InterceptNavigationAsync("//my-listings");
        Assert.That(landlordDecision.IsAllowed, Is.True);
    }

    [Test]
    public void ManageRoomResourceString_ProvidesEnglishAndVietnameseTranslations()
    {
        var manager = RoomToRentRadar.Resources.Strings.AppResources.ResourceManager;

        var english = manager.GetString("BottomNav_ManageRoom", CultureInfo.InvariantCulture);
        var vietnamese = manager.GetString("BottomNav_ManageRoom", new CultureInfo("vi"));

        Assert.That(english, Is.EqualTo("Manage"));
        Assert.That(vietnamese, Is.EqualTo("Quản lý"));
    }

    private static Grid GetTabsGrid(BottomNavigationView view) =>
        (Grid)((Grid)view.Content).Children[1];

    private static void ReleaseTranslations(IEnumerable<Button> buttons)
    {
        foreach (var button in buttons)
        {
            button.RemoveBinding(Button.TextProperty);
            button.RemoveBinding(SemanticProperties.HintProperty);
        }
    }

    private sealed class StubAuthSessionState : IAuthSessionState
    {
        private EventHandler<AuthUser?>? _currentUserChanged;

        public bool IsAuthenticated => CurrentUser is not null;

        public bool IsInitialized { get; set; }

        public AuthUser? CurrentUser { get; private set; }

        public int SubscriberCount { get; private set; }

        public event EventHandler<AuthUser?>? CurrentUserChanged
        {
            add
            {
                _currentUserChanged += value;
                SubscriberCount++;
            }
            remove
            {
                _currentUserChanged -= value;
                SubscriberCount = Math.Max(0, SubscriberCount - 1);
            }
        }

        public Task EnsureInitializedAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public void SetUser(AuthUser? user)
        {
            CurrentUser = user;
            _currentUserChanged?.Invoke(this, user);
        }
    }
}
