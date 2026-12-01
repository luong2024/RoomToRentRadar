using Microsoft.Maui.Controls;
using RoomToRentRadar.Core.Localization;
using RoomToRentRadar.Views;

namespace RoomToRentRadarUnitTests;

[NonParallelizable]
public class BottomNavigationViewTests
{
    [Test]
    public void SelectedTab_WhenChangingTabs_ClearsPreviousAccessibilityHint()
    {
        var app = Application.Current;
        try
        {
            Application.Current = null;
            var view = new BottomNavigationView();
            var buttons = ((Grid)((Grid)view.Content).Children[1]).Children.OfType<Button>().ToArray();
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
            Application.Current = app;
        }
    }
}
