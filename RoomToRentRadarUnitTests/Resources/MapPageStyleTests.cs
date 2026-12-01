using System.Xml.Linq;

namespace RoomToRentRadarUnitTests.Resources;

/// <summary>T05.4 Fix 2 — disabled map buttons and guest map credit remain legible (SCR-MAP-01, §3.1.1).</summary>
[TestFixture]
public class MapPageStyleTests
{
    private static readonly XNamespace MauiNs = "http://schemas.microsoft.com/dotnet/2021/maui";
    private static readonly XNamespace XNs = "http://schemas.microsoft.com/winfx/2009/xaml";

    [TestCase("{Binding SearchThisAreaCommand}")]
    [TestCase("{Binding UndoPointCommand}")]
    [TestCase("{Binding ClearDrawingCommand}")]
    [TestCase("{Binding ShowRoomsCommand}")]
    [TestCase("{Binding FinishEditingCommand}")]
    public void MapActionButton_UsesStyleWithLegibleDisabledVisualState_AndSwapsIconColor(string commandBinding)
    {
        var doc = LoadMapPageXaml();
        var buttons = doc.Descendants(MauiNs + "Button")
            .Where(b => (string?)b.Attribute("Command") == commandBinding)
            .ToList();

        Assert.That(buttons, Is.Not.Empty);
        foreach (var button in buttons)
        {
            AssertLegibleWhenDisabled(doc, button, commandBinding);
        }
    }

    private static void AssertLegibleWhenDisabled(XDocument doc, XElement button, string commandBinding)
    {
        var styleAttr = (string?)button.Attribute("Style");
        Assert.That(styleAttr, Does.StartWith("{StaticResource "), $"{commandBinding} must reference a local or app Style.");
        var styleKey = styleAttr!["{StaticResource ".Length..^1];

        var style = doc.Descendants(MauiNs + "Style")
            .FirstOrDefault(s => (string?)s.Attribute(XNs + "Key") == styleKey);
        Assert.That(style, Is.Not.Null, $"Style '{styleKey}' for {commandBinding} must be defined on MapPage with Disabled VisualState.");

        Assert.That((string?)button.Attribute("BackgroundColor"), Is.Null,
            $"{commandBinding} must not set local BackgroundColor that overrides Disabled VisualState.");
        Assert.That((string?)button.Attribute("TextColor"), Is.Null,
            $"{commandBinding} must not set local TextColor that overrides Disabled VisualState.");

        var states = style!.Descendants(MauiNs + "VisualState").ToList();
        var normal = states.FirstOrDefault(v => (string?)v.Attribute(XNs + "Name") == "Normal");
        var disabled = states.FirstOrDefault(v => (string?)v.Attribute(XNs + "Name") == "Disabled");

        Assert.Multiple(() =>
        {
            Assert.That(normal, Is.Not.Null, $"Style '{styleKey}' must declare Normal VisualState.");
            Assert.That(disabled, Is.Not.Null, $"Style '{styleKey}' must declare Disabled VisualState.");
        });

        var disabledSetters = disabled!.Descendants(MauiNs + "Setter")
            .ToDictionary(s => (string)s.Attribute("Property")!, s => (string?)s.Attribute("Value"));

        Assert.Multiple(() =>
        {
            Assert.That(disabledSetters.GetValueOrDefault("BackgroundColor"),
                Does.Contain("ActionDisabledLight").And.Contain("ActionDisabledDark"));
            Assert.That(disabledSetters.GetValueOrDefault("TextColor"),
                Does.Contain("TextSecondaryLight").And.Contain("TextSecondaryDark"));
            Assert.That(disabledSetters.GetValueOrDefault("Shadow"), Is.EqualTo("{x:Null}"));
            Assert.That(disabledSetters.ContainsKey("Opacity"), Is.False,
                "Disabled map buttons keep full opacity so TextSecondary/ActionDisabled meets contrast >= 6.1:1.");
        });

        var trigger = button.Descendants(MauiNs + "Trigger")
            .FirstOrDefault(t =>
                (string?)t.Attribute("Property") == "IsEnabled" &&
                (string?)t.Attribute("Value") == "False");
        Assert.That(trigger, Is.Not.Null, $"{commandBinding} must swap FontImageSource when IsEnabled is False.");

        var disabledIcon = trigger!.Descendants(MauiNs + "FontImageSource").FirstOrDefault();
        Assert.That(disabledIcon, Is.Not.Null);
        Assert.That((string?)disabledIcon!.Attribute("Color"),
            Does.Contain("TextSecondaryLight").And.Contain("TextSecondaryDark"));
    }

    [Test]
    public void GuestMapAttributionLabel_UsesTextSecondaryColors()
    {
        var doc = LoadMapPageXaml();
        var label = doc.Descendants(MauiNs + "Label")
            .Single(l => (string?)l.Attribute("Text") == "{x:Static maps:MapTileSettings.Attribution}");

        var textColor = (string?)label.Attribute("TextColor");
        Assert.That(textColor, Is.Not.Null);
        Assert.That(textColor, Does.Contain("TextSecondaryLight").And.Contain("TextSecondaryDark"));
    }

    private static XDocument LoadMapPageXaml()
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "RoomToRentRadar", "Pages", "MapPage.xaml");
            if (File.Exists(candidate))
            {
                return XDocument.Load(candidate);
            }

            dir = dir.Parent;
        }

        throw new FileNotFoundException("Could not locate RoomToRentRadar/Pages/MapPage.xaml from test directory.");
    }
}
