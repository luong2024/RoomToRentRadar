using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace RoomToRentRadarUnitTests.Resources;

/// <summary>
/// US07 / T07.2 — Static XAML, compiled-binding (<c>x:DataType</c>), zero-hex, zero-emoji,
/// 48dp touch-target, embedded <c>BottomNavBarControl</c>, and 3 alerts/day hint guards for
/// <c>SCR-FAV-01</c> / <c>SCR-SAVED-01</c>.
/// </summary>
[TestFixture]
public class SavedSearchesUiStyleTests
{
    private static readonly XNamespace MauiNs = "http://schemas.microsoft.com/dotnet/2021/maui";
    private static readonly XNamespace XNs = "http://schemas.microsoft.com/winfx/2009/xaml";
    private static readonly Regex HexColorRegex = new(@"#[0-9A-Fa-f]{6}([0-9A-Fa-f]{2})?\b", RegexOptions.Compiled);

    [TestCase("Pages/SavedPlaceholderPage.xaml", "vm:SavedPageModel")]
    [TestCase("Pages/SavedSearchesPage.xaml", "vm:SavedSearchesPageModel")]
    [TestCase("Pages/Controls/Saved/SavedSearchesContentView.xaml", "vm:SavedSearchesPageModel")]
    [TestCase("Pages/Controls/Saved/SavedSearchSheetOverlay.xaml", "vm:SavedSearchesPageModel")]
    public void SavedPagesAndControls_DeclareDataType_UseTokensNotHex_AndZeroEmoji(
        string relativePath,
        string expectedRootDataType)
    {
        var doc = LoadXml("RoomToRentRadar", relativePath);
        var root = doc.Root!;

        var hexMatches = doc.Descendants()
            .SelectMany(el => el.Attributes())
            .Where(attr => HexColorRegex.IsMatch(attr.Value))
            .Select(attr => $"{attr.Parent?.Name.LocalName}.{attr.Name.LocalName}={attr.Value}")
            .ToList();

        Assert.Multiple(() =>
        {
            Assert.That((string?)root.Attribute(XNs + "DataType"), Is.EqualTo(expectedRootDataType));
            foreach (var dt in doc.Descendants(MauiNs + "DataTemplate"))
            {
                Assert.That(
                    (string?)dt.Attribute(XNs + "DataType"),
                    Is.Not.Null.And.Not.Empty,
                    $"Every DataTemplate in {relativePath} must declare x:DataType.");
            }

            Assert.That(hexMatches, Is.Empty, $"Found hard-coded hex colors in {relativePath}: {string.Join(", ", hexMatches)}");
            Assert.That(ContainsEmoji(doc.ToString()), Is.False, $"{relativePath} must not use emoji characters as icons.");
        });
    }

    [Test]
    public void SavedPlaceholderPage_EmbedsSearchesTabWithBottomNavBar_AndBindsTabCommands()
    {
        var raw = ReadText("RoomToRentRadar", "Pages", "SavedPlaceholderPage.xaml");
        var doc = LoadXml("RoomToRentRadar", "Pages", "SavedPlaceholderPage.xaml");

        var navNs = XNamespace.Get("clr-namespace:RoomToRentRadar.Pages.Controls.Navigation");
        var savedNs = XNamespace.Get("clr-namespace:RoomToRentRadar.Pages.Controls.Saved");

        var bottomNav = doc.Descendants(navNs + "BottomNavBarControl").SingleOrDefault();
        var contentViews = doc.Descendants(savedNs + "SavedSearchesContentView").ToList();
        var sheetOverlays = doc.Descendants(savedNs + "SavedSearchSheetOverlay").ToList();

        Assert.Multiple(() =>
        {
            Assert.That(bottomNav, Is.Not.Null, "SavedPlaceholderPage must keep BottomNavBarControl.");
            Assert.That((string?)bottomNav?.Attribute("ActiveRoute"), Is.EqualTo("saved"));
            Assert.That(contentViews, Has.Count.EqualTo(1), "SavedPlaceholderPage must embed SavedSearchesContentView.");
            Assert.That(sheetOverlays, Has.Count.EqualTo(1), "SavedPlaceholderPage must host SavedSearchSheetOverlay.");
            Assert.That(raw, Does.Contain("SelectRoomsTabCommand"));
            Assert.That(raw, Does.Contain("SelectSearchesTabCommand"));
            Assert.That(raw, Does.Not.Contain("OpenSavedSearchesCommand"));
            Assert.That(raw, Does.Contain("IsCompareTrayVisible"));
        });
    }

    [Test]
    public void SavedSearchesContentView_ShowsThreeAlertsPerDayHint_WithAccessibleContrastAndTouchTargets()
    {
        var doc = LoadXml("RoomToRentRadar", "Pages", "Controls", "Saved", "SavedSearchesContentView.xaml");

        var hintLabel = doc.Descendants(MauiNs + "Label")
            .FirstOrDefault(l => (string?)l.Attribute("Text") == "{Binding AlertCapHintText}");
        var hintBorder = hintLabel?.Ancestors(MauiNs + "Border").FirstOrDefault();
        var infoIcon = doc.Descendants(MauiNs + "Label")
            .FirstOrDefault(l => ((string?)l.Attribute("Text") ?? string.Empty).Contains("info_20_regular", StringComparison.Ordinal));
        var cornerRadius = (string?)hintBorder?
            .Descendants(MauiNs + "RoundRectangle")
            .FirstOrDefault()?
            .Attribute("CornerRadius");

        Assert.Multiple(() =>
        {
            Assert.That(hintLabel, Is.Not.Null, "SavedSearchesContentView must render the 3 alerts/day hint via AlertCapHintText.");
            Assert.That(hintBorder, Is.Not.Null, "Hint label must sit inside a styled Border.");
            Assert.That((string?)hintBorder?.Attribute("BackgroundColor"),
                Does.Contain("SurfaceCardLight").And.Contain("SurfaceCardDark").And.Not.Contain("SurfaceSubtle"));
            Assert.That((string?)hintLabel?.Attribute("TextColor"),
                Does.Contain("TextSecondaryLight").And.Contain("TextSecondaryDark"));
            Assert.That((string?)hintBorder?.Attribute("Padding"), Is.EqualTo("{StaticResource PaddingMd}"));
            Assert.That((string?)hintBorder?.Attribute("Margin"), Is.EqualTo("{StaticResource PaddingDefault}"));
            Assert.That((string?)hintBorder?.Attribute("MaximumWidthRequest"), Is.Null, "Hint banner must not hard-code 640.");
            Assert.That((string?)hintBorder?.Attribute("StrokeShape"), Is.Null, "Hint banner should use RoundRectangle token.");
            Assert.That(cornerRadius, Is.EqualTo("{StaticResource RadiusLg}"));
            Assert.That(infoIcon, Is.Not.Null, "Hint banner must use FluentUI.info_20_regular.");
        });
    }

    [TestCase("Pages/Controls/Saved/SavedSearchesContentView.xaml")]
    [TestCase("Pages/Controls/Saved/SavedSearchSheetOverlay.xaml")]
    [TestCase("Pages/SavedSearchesPage.xaml")]
    [TestCase("Pages/SavedPlaceholderPage.xaml")]
    public void SavedPagesAndControls_InteractiveTargets_MeetMinimum48DpTouchTarget(string relativePath)
    {
        var doc = LoadXml("RoomToRentRadar", relativePath);

        var actionGridTargets = doc.Descendants(MauiNs + "TapGestureRecognizer")
            .Select(t => t.Parent?.Parent)
            .OfType<XElement>()
            .Where(el => el.Name.LocalName == "Grid" && (string?)el.Attribute("BackgroundColor") != "{StaticResource Scrim}")
            .ToList();

        var buttons = doc.Descendants(MauiNs + "Button").ToList();

        Assert.Multiple(() =>
        {
            foreach (var target in actionGridTargets)
            {
                var height = (string?)target.Attribute("HeightRequest") ?? (string?)target.Attribute("MinimumHeightRequest");
                Assert.That(
                    height,
                    Is.EqualTo("{StaticResource Space48}").Or.EqualTo("48").Or.EqualTo("52"),
                    $"Interactive Grid tap target in {relativePath} must be >= 48dp (was '{height ?? "<unset>"}').");
            }

            foreach (var button in buttons)
            {
                var height = (string?)button.Attribute("HeightRequest") ?? (string?)button.Attribute("MinimumHeightRequest");
                Assert.That(
                    height,
                    Is.EqualTo("{StaticResource Space48}").Or.EqualTo("48").Or.EqualTo("52"),
                    $"Button in {relativePath} must be >= 48dp (was '{height ?? "<unset>"}').");
            }
        });
    }

    private static bool ContainsEmoji(string text)
    {
        foreach (var rune in text.EnumerateRunes())
        {
            var cp = rune.Value;
            if ((cp >= 0x1F300 && cp <= 0x1FAFF) ||
                (cp >= 0x2600 && cp <= 0x27BF) ||
                cp == 0xFE0F)
            {
                return true;
            }
        }

        return false;
    }

    private static XDocument LoadXml(params string[] relativeParts) => XDocument.Load(ResolvePath(relativeParts));

    private static string ReadText(params string[] relativeParts) => File.ReadAllText(ResolvePath(relativeParts));

    private static string ResolvePath(params string[] relativeParts)
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine([dir.FullName, .. relativeParts]);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        throw new FileNotFoundException($"Could not locate {Path.Combine(relativeParts)}.");
    }
}
