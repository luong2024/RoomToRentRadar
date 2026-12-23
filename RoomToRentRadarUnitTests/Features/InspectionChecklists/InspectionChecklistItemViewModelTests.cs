using System.Globalization;
using RoomToRentRadar.Core.Localization;
using RoomToRentRadar.Models.InspectionChecklists;
using RoomToRentRadar.ViewModels.InspectionChecklists;

namespace RoomToRentRadarUnitTests.Features.InspectionChecklists;

[TestFixture]
public sealed class InspectionChecklistItemViewModelTests
{
    [TestCase("locks", "Locks", "Try the door, keys, and window locks.", "inspection_lock.png")]
    [TestCase("lighting", "Lighting", "Check the lights and natural daylight.", "inspection_light.png")]
    [TestCase("water_supply", "Water supply", "Check pressure, taps, and drainage.", "inspection_water.png")]
    [TestCase("ventilation", "Ventilation", "Check airflow and signs of damp.", "inspection_ventilation.png")]
    public void KnownItem_UsesCentralMetadata(string code, string title, string hint, string icon)
    {
        var resources = LocalizationResourceManager.Instance;
        var original = resources.CurrentCulture;
        try
        {
            resources.SetCulture(CultureInfo.GetCultureInfo("en"));
            var item = new InspectionChecklistItemViewModel(new(code, "Server label", false, null));

            Assert.That(item.Title, Is.EqualTo(title));
            Assert.That(item.Hint, Is.EqualTo(hint));
            Assert.That(item.IconSource, Is.EqualTo(icon));
        }
        finally { resources.SetCulture(original); }
    }

    [Test]
    public void AdditionalItem_UsesServerLabelAndLocalizedFallbackWithoutLosingEdits()
    {
        var resources = LocalizationResourceManager.Instance;
        var original = resources.CurrentCulture;
        try
        {
            resources.SetCulture(CultureInfo.GetCultureInfo("en"));
            var item = new InspectionChecklistItemViewModel(new("power_outlets", "Power outlets", false, "Near desk"));
            Assert.That(item.Title, Is.EqualTo("Power outlets"));
            Assert.That(item.IconSource, Is.EqualTo("inspection_checklist.png"));
            Assert.That(item.Hint, Is.EqualTo("Check this item in person and note anything important."));
            Assert.That(item.HasChanges, Is.False);

            item.IsCompleted = true;
            item.Note = "  Both sockets work  ";
            resources.SetCulture(CultureInfo.GetCultureInfo("vi"));

            Assert.That(item.Title, Is.EqualTo("Power outlets"));
            Assert.That(item.Hint, Is.EqualTo("Kiểm tra hạng mục này thực tế và ghi lại những điểm cần lưu ý."));
            Assert.That(item.ToUpdate(), Is.EqualTo(new SaveInspectionChecklistItem("power_outlets", true, "Both sockets work")));
            Assert.That(item.HasChanges, Is.True);
        }
        finally { resources.SetCulture(original); }
    }
}
