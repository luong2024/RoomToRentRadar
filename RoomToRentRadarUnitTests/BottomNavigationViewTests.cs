using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Maui.Controls;
using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Core.Localization;
using RoomToRentRadar.Core.Models.Authentication;
using RoomToRentRadar.Views;

namespace RoomToRentRadarUnitTests;

[NonParallelizable]
public class BottomNavigationViewTests
{
    [Test]
    public async Task SelectAsync_WhenMapBottomNavigationIsDisabled_BlocksTabCommandUntilReenabled()
    {
        var app = Application.Current;
        Application.Current = null;
        BottomNavigationView? view = null;
        try
        {
            var requestedTabs = new List<string?>();
            view = new BottomNavigationView
            {
                SelectedTab = AppRoutes.MapSearch,
                IsEnabled = false,
                TabCommand = new AsyncRelayCommand<string>(tab =>
                {
                    requestedTabs.Add(tab);
                    return Task.CompletedTask;
                })
            };

            await view.SelectAsync(AppRoutes.ExploreTab);
            Assert.That(requestedTabs, Is.Empty);

            view.IsEnabled = true;
            await view.SelectAsync(AppRoutes.ExploreTab);
            Assert.That(requestedTabs, Is.EqualTo(new[] { AppRoutes.ExploreTab }));
        }
        finally
        {
            if (view is not null)
            {
                ReleaseTranslations(GetButtons(view));
            }
            Application.Current = app;
        }
    }

    [Test]
    public void SelectedTab_WhenChangingTabs_ClearsPreviousAccessibilityHint()
    {
        var app = Application.Current;
        Button[] buttons = [];
        try
        {
            Application.Current = null;
            var view = new BottomNavigationView();
            buttons = GetButtons(view);
            var selectedHint = LocalizationResourceManager.Instance["BottomNav_Selected"];

            Assert.That(SemanticProperties.GetHint(buttons[0]), Is.EqualTo(selectedHint));
            view.SelectedTab = "favorites";

            Assert.That(SemanticProperties.GetHint(buttons[0]), Is.Null.Or.Empty);
            Assert.That(SemanticProperties.GetHint(buttons[1]), Is.EqualTo(selectedHint));

            view.SelectedTab = "explore";
            Assert.That(SemanticProperties.GetHint(buttons[0]), Is.EqualTo(selectedHint));
            Assert.That(SemanticProperties.GetHint(buttons[1]), Is.Null.Or.Empty);
        }
        finally
        {
            ReleaseTranslations(buttons);
            Application.Current = app;
        }
    }

    [TestCase(null, false)]
    [TestCase(UserRoleConstants.Student, false)]
    [TestCase("student", false)]
    [TestCase(UserRoleConstants.Landlord, false)]
    [TestCase("landlord", false)]
    [TestCase(UserRoleConstants.Admin, true)]
    [TestCase("admin", true)]
    public void ShouldShowModerationTab_ReflectsAdminRoleCaseInsensitively(string? role, bool expectedVisible)
    {
        var user = role is null
            ? null
            : new AuthUser(Guid.NewGuid(), "user@example.com", role, "LOCAL", true);

        Assert.That(BottomNavigationView.ShouldShowModerationTab(user), Is.EqualTo(expectedVisible));
    }

    [Test]
    public void AttachSessionState_WhenHotSwitchingBetweenAdminAndOtherRoles_UpdatesModerationTabAndVisibleColumnsImmediately()
    {
        var app = Application.Current;
        Application.Current = null;
        BottomNavigationView? view = null;
        try
        {
            var session = new StubAuthSessionState();
            view = new BottomNavigationView();
            var tabsGrid = GetTabsGrid(view);
            var buttons = GetButtons(view);
            var manageButton = buttons[3];
            var manageColumn = tabsGrid.ColumnDefinitions[3];
            var moderationButton = buttons[4];
            var moderationColumn = tabsGrid.ColumnDefinitions[4];

            view.AttachSessionState(session);

            // Guest: Explore, Favorites, Map, Manage, Account (5 visible; Moderation hidden)
            AssertTabLayout(buttons, tabsGrid, expectedVisibleCount: 5, manageVisible: true, moderationVisible: false);

            // Admin login: Explore, Favorites, Map, Moderation, Account (5 visible; Manage hidden)
            session.SetUser(new AuthUser(Guid.NewGuid(), "admin@example.com", "admin", "LOCAL", true));
            AssertTabLayout(buttons, tabsGrid, expectedVisibleCount: 5, manageVisible: false, moderationVisible: true);
            Assert.That(moderationButton.IsVisible, Is.True);
            Assert.That(moderationColumn.Width, Is.EqualTo(GridLength.Star));
            Assert.That(manageButton.IsVisible, Is.False);
            Assert.That(manageColumn.Width.Value, Is.EqualTo(0));

            // Logout -> Guest
            session.SetUser(null);
            AssertTabLayout(buttons, tabsGrid, expectedVisibleCount: 5, manageVisible: true, moderationVisible: false);

            // Student login: Explore, Favorites, Map, Account (4 visible; both Manage & Moderation hidden)
            session.SetUser(new AuthUser(Guid.NewGuid(), "student@example.com", UserRoleConstants.Student, "LOCAL", true));
            AssertTabLayout(buttons, tabsGrid, expectedVisibleCount: 4, manageVisible: false, moderationVisible: false);

            // Landlord login: Explore, Favorites, Map, Manage, Account (5 visible; Moderation hidden)
            session.SetUser(new AuthUser(Guid.NewGuid(), "landlord@example.com", UserRoleConstants.Landlord, "LOCAL", true));
            AssertTabLayout(buttons, tabsGrid, expectedVisibleCount: 5, manageVisible: true, moderationVisible: false);

            // Switch back to Admin
            session.SetUser(new AuthUser(Guid.NewGuid(), "admin2@example.com", UserRoleConstants.Admin, "LOCAL", true));
            AssertTabLayout(buttons, tabsGrid, expectedVisibleCount: 5, manageVisible: false, moderationVisible: true);
        }
        finally
        {
            if (view is not null)
            {
                ReleaseTranslations(GetButtons(view));
            }

            Application.Current = app;
        }
    }

    [Test]
    public async Task SelectAsync_ForModerationTab_UpdatesHintAndInvokesCommandUnlessAlreadySelected()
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

            var buttons = GetButtons(view);
            var selectedHint = LocalizationResourceManager.Instance["BottomNav_Selected"];
            Assert.That(buttons[4].Text, Is.EqualTo(LocalizationResourceManager.Instance["BottomNav_Moderation"]));

            await view.SelectAsync(AppRoutes.AdminModerationShell);
            Assert.That(requestedTabs, Is.EqualTo(new[] { AppRoutes.AdminModerationShell }));

            view.SelectedTab = AppRoutes.AdminModerationShell;
            Assert.That(SemanticProperties.GetHint(buttons[4]), Is.EqualTo(selectedHint));
            Assert.That(SemanticProperties.GetHint(buttons[0]), Is.Null.Or.Empty);

            await view.SelectAsync(AppRoutes.AdminModerationShell);
            Assert.That(requestedTabs, Is.EqualTo(new[] { AppRoutes.AdminModerationShell }));
        }
        finally
        {
            if (view is not null)
            {
                ReleaseTranslations(GetButtons(view));
            }

            Application.Current = app;
        }
    }

    [Test]
    public void ModerationResourceString_ProvidesEnglishAndVietnameseTranslations()
    {
        var manager = RoomToRentRadar.Resources.Strings.AppResources.ResourceManager;

        var english = manager.GetString("BottomNav_Moderation", CultureInfo.InvariantCulture);
        var vietnamese = manager.GetString("BottomNav_Moderation", new CultureInfo("vi"));

        Assert.That(english, Is.EqualTo("Moderation"));
        Assert.That(vietnamese, Is.EqualTo("Kiểm duyệt"));
    }

    private static void AssertTabLayout(
        Button[] buttons,
        Grid tabsGrid,
        int expectedVisibleCount,
        bool manageVisible,
        bool moderationVisible)
    {
        var visibleButtons = buttons.Count(button => button.IsVisible);
        var starColumns = tabsGrid.ColumnDefinitions.Count(column => column.Width.IsStar);
        var zeroColumns = tabsGrid.ColumnDefinitions.Count(column => column.Width.IsAbsolute && column.Width.Value == 0);

        Assert.Multiple(() =>
        {
            Assert.That(tabsGrid.ColumnSpacing, Is.EqualTo(0));
            Assert.That(tabsGrid.Padding, Is.EqualTo(new Thickness(6, 5)));
            Assert.That(buttons.Length, Is.EqualTo(6));
            Assert.That(visibleButtons, Is.EqualTo(expectedVisibleCount));
            Assert.That(starColumns, Is.EqualTo(expectedVisibleCount));
            Assert.That(zeroColumns, Is.EqualTo(6 - expectedVisibleCount));
            Assert.That(buttons[3].IsVisible, Is.EqualTo(manageVisible));
            Assert.That(buttons[4].IsVisible, Is.EqualTo(moderationVisible));
            foreach (var button in buttons)
            {
                Assert.That(button.Margin, Is.EqualTo(button.IsVisible ? new Thickness(2, 0) : Thickness.Zero));
            }
        });
    }

    private static Grid GetTabsGrid(BottomNavigationView view) =>
        (Grid)((Grid)view.Content).Children[1];

    private static Button[] GetButtons(BottomNavigationView view) =>
        GetTabsGrid(view).Children.OfType<Button>().ToArray();

    private static void ReleaseTranslations(IEnumerable<Button> buttons)
    {
        // The test view has no dispatcher for subsequent culture changes.
        foreach (var button in buttons)
        {
            button.RemoveBinding(Button.TextProperty);
            button.RemoveBinding(SemanticProperties.HintProperty);
        }
    }

    private sealed class StubAuthSessionState : IAuthSessionState
    {
        public bool IsAuthenticated => CurrentUser is not null;

        public bool IsInitialized { get; set; }

        public AuthUser? CurrentUser { get; private set; }

        public event EventHandler<AuthUser?>? CurrentUserChanged;

        public Task EnsureInitializedAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public void SetUser(AuthUser? user)
        {
            CurrentUser = user;
            CurrentUserChanged?.Invoke(this, user);
        }
    }
}
