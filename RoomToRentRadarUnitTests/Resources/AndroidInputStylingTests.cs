using System.Xml.Linq;

namespace RoomToRentRadarUnitTests.Resources;

/// <summary>
/// BUG-F3 regressions: Android native input chrome must never leak default .NET MAUI purple
/// (#512BD4 / #2B0B98) or EditText underlines inside rounded Border containers, and
/// ValidatedEntry password toggle uses the 24px Fluent eye glyph pair with 48x48 dp touch target.
/// </summary>
[TestFixture]
public class AndroidInputStylingTests
{
    private static readonly XNamespace MauiNs = "http://schemas.microsoft.com/dotnet/2021/maui";
    private static readonly XNamespace XNs = "http://schemas.microsoft.com/winfx/2009/xaml";

    [Test]
    public void AndroidColorsXml_UsesWarmCampusTrustBrandColors_AndContainsNoMauiTemplatePurple()
    {
        var doc = XDocument.Load(Locate("RoomToRentRadar/Platforms/Android/Resources/values/colors.xml"));
        var colors = doc.Descendants("color")
            .ToDictionary(
                el => (string)el.Attribute("name")!,
                el => el.Value.Trim(),
                StringComparer.Ordinal);

        Assert.Multiple(() =>
        {
            Assert.That(colors.GetValueOrDefault("colorPrimary"), Is.EqualTo("#134E4A"));
            Assert.That(colors.GetValueOrDefault("colorPrimaryDark"), Is.EqualTo("#0F3F3C"));
            Assert.That(colors.GetValueOrDefault("colorAccent"), Is.EqualTo("#C24A28"));
            Assert.That(colors.Values, Does.Not.Contain("#512BD4"));
            Assert.That(colors.Values, Does.Not.Contain("#2B0B98"));
        });
    }

    [Test]
    public void MauiProgram_RegistersAndroidBorderlessInputMappersForEntryAndEditor()
    {
        var source = File.ReadAllText(Locate("RoomToRentRadar/MauiProgram.cs"));

        Assert.Multiple(() =>
        {
            Assert.That(source, Does.Contain("#if ANDROID"),
                "MauiProgram must configure Android-specific input handlers.");
            Assert.That(source, Does.Contain("EntryHandler.Mapper.AppendToMapping(\"BorderlessInput\""),
                "EntryHandler must strip Android native underline inside outlined Borders.");
            Assert.That(source, Does.Contain("EditorHandler.Mapper.AppendToMapping(\"BorderlessInput\""),
                "EditorHandler must strip Android native underline inside outlined Borders.");
            Assert.That(source, Does.Contain("handler.PlatformView.Background = null;"),
                "Android BorderlessInput mapping must clear PlatformView.Background.");
            Assert.That(source, Does.Contain("handler.PlatformView.SetPadding(0, 0, 0, 0);"),
                "Android BorderlessInput mapping must reset native 9-patch EditText padding to prevent 48dp clipping.");
        });
    }

    [Test]
    public void ValidatedEntry_PasswordToggle_Uses24pxFluentEyeGlyphs_AndKeeps48DpTarget()
    {
        var xaml = XDocument.Load(Locate("RoomToRentRadar/Pages/Controls/Inputs/ValidatedEntry.xaml"));
        var code = File.ReadAllText(Locate("RoomToRentRadar/Pages/Controls/Inputs/ValidatedEntry.xaml.cs"));

        var toggleButton = xaml.Descendants(MauiNs + "Button")
            .Single(b => (string?)b.Attribute(XNs + "Name") == "PasswordToggleButton");

        Assert.Multiple(() =>
        {
            Assert.That(code, Does.Contain("FluentUI.eye_24_regular"));
            Assert.That(code, Does.Contain("FluentUI.eye_off_24_regular"));
            Assert.That(code, Does.Not.Contain("FluentUI.eye_20_regular"));
            Assert.That(code, Does.Not.Contain("FluentUI.eye_off_20_regular"));
            Assert.That(code, Does.Contain("var preservedText = Text;"));
            Assert.That(code, Does.Contain("InnerEntry.CursorPosition = preservedText?.Length ?? 0;"));
            Assert.That((string?)toggleButton.Attribute("FontSize"), Is.EqualTo("22"));
            Assert.That((string?)toggleButton.Attribute("WidthRequest"), Is.EqualTo("48"));
            Assert.That((string?)toggleButton.Attribute("HeightRequest"), Is.EqualTo("48"));
            Assert.That((string?)toggleButton.Attribute("MinimumWidthRequest"), Is.EqualTo("48"));
            Assert.That((string?)toggleButton.Attribute("MinimumHeightRequest"), Is.EqualTo("48"));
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
