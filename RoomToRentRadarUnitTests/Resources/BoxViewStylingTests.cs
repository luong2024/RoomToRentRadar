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
