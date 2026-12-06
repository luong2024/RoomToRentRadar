using CommunityToolkit.Mvvm.Input;
using Microsoft.Maui.Controls;
using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Core.Localization;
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

    private static Button[] GetButtons(BottomNavigationView view) =>
        ((Grid)((Grid)view.Content).Children[1]).Children.OfType<Button>().ToArray();

    private static void ReleaseTranslations(IEnumerable<Button> buttons)
    {
        // The test view has no dispatcher for subsequent culture changes.
        foreach (var button in buttons)
        {
            button.RemoveBinding(Button.TextProperty);
            button.RemoveBinding(SemanticProperties.HintProperty);
        }
    }
}
