using System.Globalization;
using RoomToRentRadar.Core.Localization;

namespace RoomToRentRadarUnitTests.Features.RoomListings;

[TestFixture]
public sealed class FavoriteLocalizationTests
{
    [TestCase("en")]
    [TestCase("vi")]
    public void FavoriteResources_PreserveExistingUserFacingText(string cultureName)
    {
        var resources = LocalizationResourceManager.Instance;
        var previousCulture = resources.CurrentCulture;
        try
        {
            resources.SetCulture(new CultureInfo(cultureName));
            Assert.Multiple(() =>
            {
                Assert.That(resources["Favorite_SignIn"], Is.EqualTo("Sign in to save favorite rooms."));
                Assert.That(resources["Favorite_UpdateError"], Is.EqualTo("Unable to update favorites. Please try again."));
                Assert.That(resources["Favorite_LoadError"], Is.EqualTo("Unable to load favorite rooms. Please try again."));
                Assert.That(resources["Favorite_Empty"], Is.EqualTo("No favorite rooms yet. Tap the heart icon on any room card to save it!"));
                Assert.That(resources["Favorite_RestoreError"], Is.EqualTo("Unable to restore this favorite. Please try again."));
                Assert.That(resources["Favorite_StatusLoadError"], Is.EqualTo("Unable to load favorite status. Reopen this room to try again."));
                Assert.That(resources["Favorite_SessionChanged"], Is.EqualTo("Sign-in session changed. Reopen this room to load favorite status."));
                Assert.That(resources["Favorite_Undo"], Is.EqualTo("Undo"));
                Assert.That(resources["Favorite_ButtonSave"], Is.EqualTo("Save to favorites"));
                Assert.That(resources["Favorite_ButtonRemove"], Is.EqualTo("Remove from favorites"));
                Assert.That(resources["Favorite_TabDescription"], Is.EqualTo("Show my favorite rooms"));
                Assert.That(string.Format(resources.CurrentCulture, resources["Favorite_TabCount_Format"], 3), Is.EqualTo("Favorites (3)"));
                Assert.That(string.Format(resources.CurrentCulture, resources["Favorite_Removed_Format"], "Room A"), Is.EqualTo("Removed Room A from favorites"));
                Assert.That(string.Format(resources.CurrentCulture, resources["Favorite_Restored_Format"], "Room A"), Is.EqualTo("Restored Room A to favorites"));
                Assert.That(resources["Favorite_AccessibilityRemove"], Is.EqualTo("Remove room from favorites"));
                Assert.That(resources["Favorite_AccessibilityAdd"], Is.EqualTo("Add room to favorites"));
            });
        }
        finally
        {
            resources.SetCulture(previousCulture);
        }
    }
}
