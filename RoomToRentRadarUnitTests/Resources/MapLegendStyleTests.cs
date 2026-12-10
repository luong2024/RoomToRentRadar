using System.Xml.Linq;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Services.Maps.Core;

namespace RoomToRentRadarUnitTests.Resources;

/// <summary>T16.3: XAML, token, accessibility, localization, and 0-emoji checks for MapLegendControl (US16 AC3).</summary>
[TestFixture]
public class MapLegendStyleTests
{
    private static readonly XNamespace MauiNs = "http://schemas.microsoft.com/dotnet/2021/maui";
    private static readonly XNamespace XNs = "http://schemas.microsoft.com/winfx/2009/xaml";

    [Test]
    public void MapLegendControl_DeclaresDataType_UsesFluentIcons_AndHasAccessibleTouchTargets()
    {
        var doc = LoadXml("RoomToRentRadar", "Pages", "Controls", "MapPanels", "MapLegendControl.xaml");
        var root = doc.Root!;

        Assert.That((string?)root.Attribute(XNs + "DataType"), Is.EqualTo("vm:MapPageModel"));

        var buttons = doc.Descendants(MauiNs + "Button").ToList();
        Assert.That(buttons, Has.Count.EqualTo(2));
        foreach (var button in buttons)
        {
            Assert.That((string?)button.Attribute("HeightRequest"), Is.EqualTo("{StaticResource Space48}"));
            Assert.That(
                (string?)button.Attribute("WidthRequest") ?? (string?)button.Attribute("MinimumWidthRequest"),
                Is.EqualTo("{StaticResource Space48}"));
        }

        // Guard against Unicode emoji/pictograph icons (GUARDRAILS §1.4).
        var rawXml = doc.ToString();
        Assert.That(rawXml.Contains("★", StringComparison.Ordinal), Is.False,
            "MapLegendControl must use FluentUI glyphs instead of Unicode star pictographs.");
    }

    [Test]
    public void ColorsXaml_DefinesAllSentimentPinTokens()
    {
        var doc = LoadXml("RoomToRentRadar", "Resources", "Styles", "Colors.xaml");
        var definedKeys = doc.Descendants(MauiNs + "Color")
            .Select(c => (string?)c.Attribute(XNs + "Key"))
            .Where(k => k is not null)
            .ToHashSet(StringComparer.Ordinal);

        foreach (var tier in Enum.GetValues<RatingTier>())
        {
            var style = PinSentimentStyleMapper.GetStyle(tier);
            Assert.Multiple(() =>
            {
                Assert.That(definedKeys, Does.Contain(style.FillToken));
                Assert.That(definedKeys, Does.Contain(style.OutlineToken));
                Assert.That(definedKeys, Does.Contain(style.TextToken));
            });
        }
    }

    [TestCase("Map_Legend_Title")]
    [TestCase("Map_Legend_ToggleDescription")]
    [TestCase("Map_Legend_High")]
    [TestCase("Map_Legend_Medium")]
    [TestCase("Map_Legend_Low")]
    [TestCase("Map_Legend_Unrated")]
    public void LegendStrings_ExistInBothEnglishAndVietnameseResources(string key)
    {
        var en = LoadXml("RoomToRentRadar", "Resources", "Strings", "AppResources.resx");
        var vi = LoadXml("RoomToRentRadar", "Resources", "Strings", "AppResources.vi.resx");

        Assert.Multiple(() =>
        {
            Assert.That(HasResxKey(en, key), Is.True, $"Missing '{key}' in AppResources.resx");
            Assert.That(HasResxKey(vi, key), Is.True, $"Missing '{key}' in AppResources.vi.resx");
        });
    }

    private static bool HasResxKey(XDocument resx, string key) =>
        resx.Descendants("data").Any(d => (string?)d.Attribute("name") == key);

    private static XDocument LoadXml(params string[] relativeParts)
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine([dir.FullName, .. relativeParts]);
            if (File.Exists(candidate))
            {
                return XDocument.Load(candidate);
            }

            dir = dir.Parent;
        }

        throw new FileNotFoundException($"Could not locate {Path.Combine(relativeParts)}.");
    }
}
