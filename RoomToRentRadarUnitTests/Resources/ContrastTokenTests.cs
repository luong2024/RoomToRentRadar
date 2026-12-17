using System.Globalization;
using System.Xml.Linq;

namespace RoomToRentRadarUnitTests.Resources;

/// <summary>
/// BUG-F4 regressions (NFR-08, WCAG 2.2 AA): muted and placeholder text tokens must maintain
/// >= 4.5:1 contrast across Light and Dark surfaces, implicit Entry/Editor styles must use
/// TextPlaceholder tokens rather than Gray200/Gray500, and Account setting values must use TextSecondary.
/// </summary>
[TestFixture]
public class ContrastTokenTests
{
    private static readonly XNamespace MauiNs = "http://schemas.microsoft.com/dotnet/2021/maui";
    private static readonly XNamespace XNs = "http://schemas.microsoft.com/winfx/2009/xaml";

    [Test]
    public void MutedAndPlaceholderTokens_MeetWcagAa45To1_OnAllLightAndDarkSurfaces()
    {
        var colors = LoadColorMap();

        (string Foreground, string Background)[] pairs =
        [
            ("TextMutedLight", "SurfaceCardLight"),
            ("TextMutedLight", "SurfaceCanvasLight"),
            ("TextMutedLight", "ActionDisabledLight"),
            ("TextMutedDark", "SurfaceCanvasDark"),
            ("TextMutedDark", "SurfaceCardDark"),
            ("TextMutedDark", "SurfaceElevatedDark"),
            ("TextMutedDark", "ActionDisabledDark"),
            ("TextPlaceholderLight", "SurfaceCardLight"),
            ("TextPlaceholderLight", "SurfaceCanvasLight"),
            ("TextPlaceholderDark", "SurfaceCardDark"),
            ("TextPlaceholderDark", "SurfaceElevatedDark")
        ];

        Assert.Multiple(() =>
        {
            foreach (var (fgKey, bgKey) in pairs)
            {
                var fg = colors[fgKey];
                var bg = colors[bgKey];
                var ratio = ContrastRatio(fg, bg);
                Assert.That(
                    ratio,
                    Is.GreaterThanOrEqualTo(4.5),
                    $"{fgKey} ({fg}) on {bgKey} ({bg}) has contrast {ratio:F2}:1, below WCAG 2.2 AA 4.5:1.");
            }
        });
    }

    [Test]
    public void ImplicitEntryAndEditorStyles_UseTextPlaceholderTokens_NotGray200()
    {
        var stylesDoc = XDocument.Load(Locate("RoomToRentRadar/Resources/Styles/Styles.xaml"));

        Assert.Multiple(() =>
        {
            foreach (var targetType in new[] { "Entry", "Editor" })
            {
                var style = stylesDoc.Descendants(MauiNs + "Style")
                    .Single(s => (string?)s.Attribute("TargetType") == targetType && s.Attribute(XNs + "Key") is null);

                var placeholderSetter = style.Elements(MauiNs + "Setter")
                    .Single(s => (string?)s.Attribute("Property") == "PlaceholderColor");

                var value = (string?)placeholderSetter.Attribute("Value") ?? string.Empty;
                Assert.That(value, Does.Contain("TextPlaceholderLight"), $"Implicit {targetType} style must use TextPlaceholderLight.");
                Assert.That(value, Does.Contain("TextPlaceholderDark"), $"Implicit {targetType} style must use TextPlaceholderDark.");
                Assert.That(value, Does.Not.Contain("Gray200"), $"Implicit {targetType} style must not use low-contrast Gray200.");
            }
        });
    }

    [Test]
    public void AccountSettingsValueLabels_UseTextSecondaryTokens_NotTextMuted()
    {
        var accountDoc = XDocument.Load(Locate("RoomToRentRadar/Pages/AccountPlaceholderPage.xaml"));
        var labels = accountDoc.Descendants(MauiNs + "Label").ToList();

        Assert.Multiple(() =>
        {
            foreach (var bindingName in new[] { "CampusName", "LanguageName", "SavedSearchesCount" })
            {
                var label = labels.Single(l => string.Equals((string?)l.Attribute("Text"), $"{{Binding {bindingName}}}", StringComparison.Ordinal));
                var textColor = (string?)label.Attribute("TextColor") ?? string.Empty;
                Assert.That(textColor, Does.Contain("TextSecondaryLight"), $"{bindingName} must use TextSecondaryLight.");
                Assert.That(textColor, Does.Contain("TextSecondaryDark"), $"{bindingName} must use TextSecondaryDark.");
                Assert.That(textColor, Does.Not.Contain("TextMuted"), $"{bindingName} must not use TextMuted.");
            }

            // If PR #361 (ThemeName) is merged, verify it stays aligned as well.
            var themeLabel = labels.FirstOrDefault(l => string.Equals((string?)l.Attribute("Text"), "{Binding ThemeName}", StringComparison.Ordinal));
            if (themeLabel is not null)
            {
                var textColor = (string?)themeLabel.Attribute("TextColor") ?? string.Empty;
                Assert.That(textColor, Does.Contain("TextSecondaryLight").And.Contain("TextSecondaryDark"));
            }
        });
    }

    [Test]
    public void WarmCampusTrustTokens_AndButtonTextPairs_MeetWcagAa45To1()
    {
        var colors = LoadColorMap();

        Assert.Multiple(() =>
        {
            Assert.That(colors["SurfaceCanvasLight"], Is.EqualTo("#FAF8F5"));
            Assert.That(colors["SurfaceCanvasDark"], Is.EqualTo("#111614"));
            Assert.That(colors["SurfaceCardDark"], Is.EqualTo("#1A221F"));
            Assert.That(colors["ActionPrimaryLight"], Is.EqualTo("#134E4A"));
            Assert.That(colors["ActionPrimaryDark"], Is.EqualTo("#2DD4BF"));
            Assert.That(colors["ActionAccentLight"], Is.EqualTo("#C24A28"));
            Assert.That(colors["ActionAccentDark"], Is.EqualTo("#F07855"));

            (string Foreground, string Background)[] pairs =
            [
                ("TextInverseLight", "ActionPrimaryLight"),
                ("TextInverseDark", "ActionPrimaryDark"),
                ("TextInverseLight", "ActionSecondaryLight"),
                ("TextInverseLight", "ActionSecondaryDark"),
                ("TextInverseLight", "ActionAccentLight"),
                ("TextInverseDark", "ActionAccentDark"),
                ("TextBrandLight", "SurfaceCardLight"),
                ("TextBrandDark", "SurfaceCardDark"),
                ("TextPrimaryDark", "SurfaceElevatedDark"),
                ("StatusSuccessTextLight", "ActionAccentSubtleLight"),
                ("TextInverseLight", "StatusDangerLight"),
                ("TextInverseDark", "StatusDangerDark")
            ];

            foreach (var (fgKey, bgKey) in pairs)
            {
                var fg = colors[fgKey];
                var bg = colors[bgKey];
                var ratio = ContrastRatio(fg, bg);
                Assert.That(
                    ratio,
                    Is.GreaterThanOrEqualTo(4.5),
                    $"{fgKey} ({fg}) on {bgKey} ({bg}) has contrast {ratio:F2}:1, below WCAG 2.2 AA 4.5:1.");
            }
        });
    }

    [Test]
    public void PrimaryAccentAndImplicitButtonStyles_UseThemeAwareInverseTextAndActionPrimary()
    {
        var stylesDoc = XDocument.Load(Locate("RoomToRentRadar/Resources/Styles/Styles.xaml"));
        var buttonStylesDoc = XDocument.Load(Locate("RoomToRentRadar/Resources/Styles/ButtonStyles.xaml"));
        var myListingsDoc = XDocument.Load(Locate("RoomToRentRadar/Pages/MyListingsPage.xaml"));

        var implicitButton = stylesDoc.Descendants(MauiNs + "Style")
            .Single(s => (string?)s.Attribute("TargetType") == "Button" && s.Attribute(XNs + "Key") is null);
        var implicitBg = (string?)implicitButton.Elements(MauiNs + "Setter")
            .Single(s => (string?)s.Attribute("Property") == "BackgroundColor").Attribute("Value") ?? string.Empty;
        var implicitText = (string?)implicitButton.Elements(MauiNs + "Setter")
            .Single(s => (string?)s.Attribute("Property") == "TextColor").Attribute("Value") ?? string.Empty;

        var primaryButton = buttonStylesDoc.Descendants(MauiNs + "Style")
            .Single(s => (string?)s.Attribute(XNs + "Key") == "PrimaryButton");
        var primaryText = (string?)primaryButton.Elements(MauiNs + "Setter")
            .Single(s => (string?)s.Attribute("Property") == "TextColor").Attribute("Value") ?? string.Empty;

        var accentButton = buttonStylesDoc.Descendants(MauiNs + "Style")
            .Single(s => (string?)s.Attribute(XNs + "Key") == "AccentButton");
        var accentText = (string?)accentButton.Elements(MauiNs + "Setter")
            .Single(s => (string?)s.Attribute("Property") == "TextColor").Attribute("Value") ?? string.Empty;

        var postButtonNormal = myListingsDoc.Descendants(MauiNs + "Style")
            .Single(s => (string?)s.Attribute(XNs + "Key") == "MyListingsPostButton")
            .Descendants(MauiNs + "VisualState")
            .Single(v => (string?)v.Attribute(XNs + "Name") == "Normal");
        var postButtonText = (string?)postButtonNormal.Descendants(MauiNs + "Setter")
            .Single(s => (string?)s.Attribute("Property") == "TextColor").Attribute("Value") ?? string.Empty;

        Assert.Multiple(() =>
        {
            Assert.That(implicitBg, Does.Contain("ActionPrimaryLight").And.Contain("ActionPrimaryDark"));
            Assert.That(implicitText, Does.Contain("TextInverseLight").And.Contain("TextInverseDark"));
            Assert.That(primaryText, Does.Contain("TextInverseLight").And.Contain("TextInverseDark"));
            Assert.That(accentText, Does.Contain("TextInverseLight").And.Contain("TextInverseDark"));
            Assert.That(postButtonText, Does.Contain("TextInverseLight").And.Contain("TextInverseDark"));
        });
    }

    [Test]
    public void WarmCampusTrustCallers_AcrossAppScreens_PreserveWcagAaContrastInLightAndDarkModes()
    {
        var buttonStyles = File.ReadAllText(Locate("RoomToRentRadar/Resources/Styles/ButtonStyles.xaml"));
        var stickyBar = File.ReadAllText(Locate("RoomToRentRadar/Pages/Controls/RoomDetail/StickyBottomActionBarControl.xaml"));
        var mapPage = File.ReadAllText(Locate("RoomToRentRadar/Pages/MapPage.xaml"));
        var directionsPanel = File.ReadAllText(Locate("RoomToRentRadar/Pages/Controls/MapPanels/DirectionsPanel.xaml"));
        var roomHalfSheet = File.ReadAllText(Locate("RoomToRentRadar/Pages/Controls/MapPanels/RoomHalfSheet.xaml"));
        var adminMod = File.ReadAllText(Locate("RoomToRentRadar/Pages/AdminModerationPage.xaml"));
        var adminUser = File.ReadAllText(Locate("RoomToRentRadar/Pages/AdminUserDetailPage.xaml"));
        var amenitiesStep = File.ReadAllText(Locate("RoomToRentRadar/Pages/Controls/ListingEditor/AmenitiesStepView.xaml"));
        var uiCatalog = File.ReadAllText(Locate("RoomToRentRadar/Pages/UiCatalogPage.xaml"));
        var filtersPage = File.ReadAllText(Locate("RoomToRentRadar/Pages/FiltersPage.xaml"));
        var radaBadge = File.ReadAllText(Locate("RoomToRentRadar/Pages/Controls/Common/RadaBadge.xaml.cs"));
        var roleSelection = File.ReadAllText(Locate("RoomToRentRadar/Pages/RoleSelectionPage.xaml"));
        var roomGallery = File.ReadAllText(Locate("RoomToRentRadar/Pages/RoomGalleryPage.xaml"));
        var photosStep = File.ReadAllText(Locate("RoomToRentRadar/Pages/Controls/ListingEditor/PhotosStepView.xaml"));
        var roomMapPins = File.ReadAllText(Locate("RoomToRentRadar/Pages/Controls/RoomMap.Pins.cs"));
        var favFeedback = File.ReadAllText(Locate("RoomToRentRadar/DeviceAdapters/MauiFavouriteFeedbackService.cs"));

        var destructiveStyle = XDocument.Load(Locate("RoomToRentRadar/Resources/Styles/ButtonStyles.xaml"))
            .Descendants(MauiNs + "Style")
            .Single(s => (string?)s.Attribute(XNs + "Key") == "DestructiveButton");
        var destructiveText = (string?)destructiveStyle.Elements(MauiNs + "Setter")
            .Single(s => (string?)s.Attribute("Property") == "TextColor").Attribute("Value") ?? string.Empty;

        Assert.Multiple(() =>
        {
            Assert.That(destructiveText, Does.Contain("TextInverseLight").And.Contain("TextInverseDark"));
            Assert.That(stickyBar, Does.Not.Contain("Color=\"White\""));
            Assert.That(stickyBar, Does.Not.Contain("TextColor=\"White\""));
            Assert.That(mapPage, Does.Not.Contain("Value=\"{StaticResource White}\""));
            Assert.That(mapPage, Does.Not.Contain("Color=\"{StaticResource Teal400}\""));
            Assert.That(mapPage, Does.Not.Contain("Color=\"{StaticResource TextInverseLight}\""));
            Assert.That(mapPage, Does.Not.Contain("Light={StaticResource ActionPrimaryLight}, Dark={StaticResource Slate950}"));
            Assert.That(mapPage, Does.Not.Contain("TextColor=\"{StaticResource Slate950}\""));
            Assert.That(directionsPanel, Does.Not.Contain("Value=\"{StaticResource White}\""));
            Assert.That(directionsPanel, Does.Not.Contain("Color=\"{StaticResource White}\""));
            Assert.That(roomHalfSheet, Does.Not.Contain("Color=\"{StaticResource White}\""));
            Assert.That(adminMod, Does.Not.Contain("Value=\"{StaticResource White}\""));
            Assert.That(adminMod, Does.Not.Contain("TextColor=\"{StaticResource White}\""));
            Assert.That(adminUser, Does.Not.Contain("TextColor=\"{StaticResource White}\""));
            Assert.That(amenitiesStep, Does.Not.Contain("TextColor=\"{StaticResource White}\""));
            Assert.That(uiCatalog, Does.Not.Contain("Value=\"{StaticResource White}\""));
            Assert.That(filtersPage, Does.Not.Contain("Light={StaticResource ActionPrimaryLight}, Dark={StaticResource TextInverseDark}"));
            Assert.That(radaBadge, Does.Contain("\"TextInverseLight\""));
            Assert.That(radaBadge, Does.Not.Contain("SetDynamicResource(BadgeTextColorProperty, \"ActionPrimaryLight\")"));
            Assert.That(roleSelection, Does.Contain("BadgeTextColor=\"{StaticResource TextInverseLight}\""));
            Assert.That(roomGallery, Does.Contain("TextColor=\"{StaticResource TextInverseLight}\""));
            Assert.That(photosStep, Does.Contain("TextColor=\"{StaticResource TextInverseLight}\""));
            Assert.That(roomMapPins, Does.Not.Contain("Paint(\"Teal500\", \"#4CB5AE\"), Line(\"Navy700\", \"#163A5F\", 2), Paint(\"Navy700\", \"#163A5F\")"));
            Assert.That(favFeedback, Does.Contain("\"TextBrandDark\""));
            Assert.That(buttonStyles, Does.Contain("DestructiveButton"));
        });
    }

    private static Dictionary<string, string> LoadColorMap()
    {
        var doc = XDocument.Load(Locate("RoomToRentRadar/Resources/Styles/Colors.xaml"));
        return doc.Descendants(MauiNs + "Color")
            .Where(el => el.Attribute(XNs + "Key") is not null)
            .ToDictionary(
                el => (string)el.Attribute(XNs + "Key")!,
                el => el.Value.Trim(),
                StringComparer.Ordinal);
    }

    private static double ContrastRatio(string hexA, string hexB)
    {
        var la = RelativeLuminance(hexA);
        var lb = RelativeLuminance(hexB);
        var lighter = Math.Max(la, lb);
        var darker = Math.Min(la, lb);
        return (lighter + 0.05) / (darker + 0.05);
    }

    private static double RelativeLuminance(string hex)
    {
        var clean = hex.TrimStart('#');
        if (clean.Length == 8)
        {
            clean = clean[2..];
        }

        var r = Linearize(int.Parse(clean[0..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0);
        var g = Linearize(int.Parse(clean[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0);
        var b = Linearize(int.Parse(clean[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0);
        return 0.2126 * r + 0.7152 * g + 0.0722 * b;
    }

    private static double Linearize(double channel) =>
        channel <= 0.03928 ? channel / 12.92 : Math.Pow((channel + 0.055) / 1.055, 2.4);

    private static string Locate(string relativePath)
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, relativePath);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        throw new FileNotFoundException($"Could not locate {relativePath}.");
    }
}
