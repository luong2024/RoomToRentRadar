using System.Xml.Linq;

namespace RoomToRentRadarUnitTests.Resources;

/// <summary>US03/T03.2 — gallery viewer surfaces follow the app light/dark theme (SCR-ROOM-02/03).</summary>
[TestFixture]
public class RoomGalleryThemeTests
{
    private static readonly XNamespace MauiNs = "http://schemas.microsoft.com/dotnet/2021/maui";
    private static readonly XNamespace XNs = "http://schemas.microsoft.com/winfx/2009/xaml";

    private const string GalleryPageXaml = "RoomToRentRadar/Pages/RoomGalleryPage.xaml";
    private const string ZoomablePhotoViewXaml = "RoomToRentRadar/Pages/Controls/Gallery/ZoomablePhotoView.xaml";
    private const string PanoramaViewerXaml = "RoomToRentRadar/Pages/Controls/PanoramaViewer.xaml";
    private const string GalleryPageCodeBehind = "RoomToRentRadar/Pages/RoomGalleryPage.xaml.cs";

    [Test]
    public void GalleryPage_Background_UsesBothThemeCanvases()
    {
        var page = LoadXaml(GalleryPageXaml).Root!;

        Assert.That((string?)page.Attribute("BackgroundColor"),
            Does.Contain("SurfaceCanvasLight").And.Contain("SurfaceCanvasDark"),
            "The gallery page background must bind SurfaceCanvas per theme.");
    }

    [Test]
    public void GalleryPage_HeaderTitle_UsesBothThemePrimaryTexts()
    {
        var title = LoadXaml(GalleryPageXaml).Descendants(MauiNs + "Label")
            .Single(label => (string?)label.Attribute("Text") == "{Binding HeaderTitle}");

        Assert.That((string?)title.Attribute("TextColor"),
            Does.Contain("TextPrimaryLight").And.Contain("TextPrimaryDark"),
            "The gallery header must bind TextPrimary per theme.");
    }

    [TestCase(ZoomablePhotoViewXaml)]
    [TestCase(PanoramaViewerXaml)]
    public void PhotoViewerRoot_UsesBothThemeCanvases(string relativePath)
    {
        var backdrop = LoadXaml(relativePath).Descendants(MauiNs + "Grid").First();

        Assert.That((string?)backdrop.Attribute("BackgroundColor"),
            Does.Contain("SurfaceCanvasLight").And.Contain("SurfaceCanvasDark"),
            $"{relativePath} backdrop must bind SurfaceCanvas per theme.");
    }

    [Test]
    public void PanoramaHintCard_StaysOnDarkScrim_BecauseItFloatsOverMedia()
    {
        var hintCard = LoadXaml(PanoramaViewerXaml).Descendants(MauiNs + "Border")
            .Single(border => (string?)border.Attribute(XNs + "Name") == "HintCard");

        Assert.Multiple(() =>
        {
            Assert.That((string?)hintCard.Attribute("BackgroundColor"),
                Is.EqualTo("{StaticResource OverlayScrimDark}"));
            var label = hintCard.Descendants(MauiNs + "Label").Single();
            Assert.That((string?)label.Attribute("TextColor"),
                Is.EqualTo("{StaticResource TextPrimaryDark}"));
        });
    }

    [Test]
    public void GalleryPageCodeBehind_DoesNotOverrideAppTheme()
    {
        var source = File.ReadAllText(Locate(GalleryPageCodeBehind));

        Assert.That(source, Does.Not.Contain("UserAppTheme"),
            "Opening the gallery must not change the app-wide theme.");
    }

    private static XDocument LoadXaml(string relativePath) => XDocument.Load(Locate(relativePath));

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

        throw new FileNotFoundException($"Could not locate {relativePath} from test directory.");
    }
}
