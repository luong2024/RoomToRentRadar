using System.Xml.Linq;

namespace RoomToRentRadarUnitTests.Resources;

/// <summary>
/// Regressions preventing BoxView spacers (such as ChatConversationPage's CollectionView.Footer)
/// from rendering an opaque bar through the app-wide implicit BoxView style.
/// </summary>
[TestFixture]
public class BoxViewStylingTests
{
    private static readonly XNamespace MauiNs = "http://schemas.microsoft.com/dotnet/2021/maui";
    private static readonly XNamespace XNs = "http://schemas.microsoft.com/winfx/2009/xaml";

    [Test]
    public void ImplicitBoxViewStyle_UsesTransparentBackgroundColor_AndNoColorSetter()
    {
        var stylesDoc = XDocument.Load(Locate("RoomToRentRadar/Resources/Styles/Styles.xaml"));

        var boxViewStyle = stylesDoc.Descendants(MauiNs + "Style")
            .Single(s => (string?)s.Attribute("TargetType") == "BoxView" && s.Attribute(XNs + "Key") is null);

        var setters = boxViewStyle.Elements(MauiNs + "Setter").ToList();
        var backgroundSetter = setters.SingleOrDefault(s => (string?)s.Attribute("Property") == "BackgroundColor");
        var colorSetter = setters.SingleOrDefault(s => (string?)s.Attribute("Property") == "Color");

        Assert.Multiple(() =>
        {
            Assert.That(backgroundSetter, Is.Not.Null, "Implicit BoxView style must explicitly set BackgroundColor.");
            Assert.That((string?)backgroundSetter!.Attribute("Value"), Is.EqualTo("Transparent"),
                "Implicit BoxView BackgroundColor must be Transparent so Color='Transparent' and rounded corners never leak a solid bar.");
            Assert.That(colorSetter, Is.Null,
                "Implicit BoxView style must not set Color, otherwise BackgroundColor-only scrims and sheet handles get covered.");
        });
    }

    [Test]
    public void ChatConversationPage_MessagesListFooter_UsesNonInteractiveTransparentGridSpacer()
    {
        var doc = XDocument.Load(Locate("RoomToRentRadar/Pages/ChatConversationPage.xaml"));

        var messagesList = doc.Descendants(MauiNs + "CollectionView")
            .Single(cv => (string?)cv.Attribute(XNs + "Name") == "MessagesList");

        var footer = messagesList.Element(MauiNs + "CollectionView.Footer");
        Assert.That(footer, Is.Not.Null, "MessagesList must keep a CollectionView.Footer bottom spacer.");

        var footerBoxViews = footer!.Descendants(MauiNs + "BoxView").ToList();
        var spacerGrid = footer.Elements(MauiNs + "Grid").SingleOrDefault();

        Assert.Multiple(() =>
        {
            Assert.That(footerBoxViews, Is.Empty, "MessagesList footer must not use a BoxView spacer.");
            Assert.That(spacerGrid, Is.Not.Null, "MessagesList footer must use a Grid spacer.");
            Assert.That((string?)spacerGrid!.Attribute("HeightRequest"), Is.EqualTo("{StaticResource Space12}"));
            Assert.That((string?)spacerGrid.Attribute("BackgroundColor"), Is.EqualTo("Transparent"));
            Assert.That((string?)spacerGrid.Attribute("InputTransparent"), Is.EqualTo("True"));
            Assert.That((string?)spacerGrid.Attribute("AutomationProperties.IsInAccessibleTree"), Is.EqualTo("False"));
        });
    }

    [Test]
    public void ChatConversationPage_HeaderDividerBoxView_KeepsBorderSubtleThemeToken()
    {
        var doc = XDocument.Load(Locate("RoomToRentRadar/Pages/ChatConversationPage.xaml"));
        var boxViews = doc.Descendants(MauiNs + "BoxView").ToList();

        Assert.Multiple(() =>
        {
            Assert.That(boxViews, Has.Count.EqualTo(1), "ChatConversationPage should only retain the 1dp header divider BoxView.");
            var divider = boxViews[0];
            Assert.That((string?)divider.Attribute("HeightRequest"), Is.EqualTo("1"));
            var color = (string?)divider.Attribute("Color") ?? string.Empty;
            Assert.That(color, Does.Contain("BorderSubtleLight"));
            Assert.That(color, Does.Contain("BorderSubtleDark"));
        });
    }

    [Test]
    public void AllXamlBoxViews_NeverUseColorTransparentWithoutTransparentBackground()
    {
        var mauiRoot = Path.GetDirectoryName(Locate("RoomToRentRadar/App.xaml"))!;
        var xamlFiles = Directory.GetFiles(mauiRoot, "*.xaml", SearchOption.AllDirectories)
            .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                     && !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase));

        var offenders = new List<string>();
        foreach (var file in xamlFiles)
        {
            var doc = XDocument.Load(file);
            foreach (var boxView in doc.Descendants(MauiNs + "BoxView"))
            {
                var color = (string?)boxView.Attribute("Color");
                var background = (string?)boxView.Attribute("BackgroundColor");
                if (string.Equals(color, "Transparent", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(background, "Transparent", StringComparison.OrdinalIgnoreCase))
                {
                    offenders.Add(Path.GetRelativePath(mauiRoot, file));
                }
            }
        }

        Assert.That(offenders, Is.Empty,
            $"BoxView elements with Color='Transparent' must also set BackgroundColor='Transparent' or use a layout spacer. Offenders: {string.Join(", ", offenders)}");
    }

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
