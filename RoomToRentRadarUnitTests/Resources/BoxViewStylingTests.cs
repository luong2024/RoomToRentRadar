using System.Text.RegularExpressions;
using System.Xml;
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
            var doc = XDocument.Load(file, LoadOptions.SetLineInfo);
            offenders.AddRange(FindTransparentBoxViewOffenders(doc, Path.GetRelativePath(mauiRoot, file)));
        }

        Assert.That(offenders, Is.Empty,
            $"BoxView elements with transparent Color must also use a transparent BackgroundColor or a layout spacer. Offenders: {string.Join(", ", offenders)}");
    }

    [Test]
    public void FindTransparentBoxViewOffenders_CatchesMarkupHexPropertyElementsAndStyleSetters_AndAllowsResourceTransparentBackground()
    {
        const string sampleXaml = """
            <ContentPage xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                         xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml">
                <ContentPage.Resources>
                    <Style TargetType="BoxView">
                        <Setter Property="Color" Value="{StaticResource Transparent}" />
                    </Style>
                </ContentPage.Resources>
                <VerticalStackLayout>
                    <BoxView Color="{StaticResource Transparent}" />
                    <BoxView Color="#00000000" />
                    <BoxView>
                        <BoxView.Color>Transparent</BoxView.Color>
                    </BoxView>
                    <BoxView Color="Transparent" BackgroundColor="{StaticResource Transparent}" />
                    <BoxView Color="#134E4A">
                        <BoxView.Triggers>
                            <DataTrigger TargetType="BoxView" Binding="{Binding Hidden}" Value="True">
                                <Setter Property="Color" Value="Transparent" />
                            </DataTrigger>
                        </BoxView.Triggers>
                    </BoxView>
                </VerticalStackLayout>
            </ContentPage>
            """;

        var doc = XDocument.Parse(sampleXaml, LoadOptions.SetLineInfo);
        var offenders = FindTransparentBoxViewOffenders(doc, "Sample.xaml");

        Assert.Multiple(() =>
        {
            Assert.That(offenders, Has.Count.EqualTo(5),
                $"Expected 5 offenders (Style setter, StaticResource Color, #00000000 Color, BoxView.Color element, DataTrigger setter) and 0 false positives. Actual: {string.Join("; ", offenders)}");
            Assert.That(offenders, Has.All.StartsWith("Sample.xaml:"));
        });
    }

    private static IReadOnlyList<string> FindTransparentBoxViewOffenders(XDocument doc, string relativePath)
    {
        var offenders = new List<string>();

        foreach (var boxView in doc.Descendants(MauiNs + "BoxView"))
        {
            var color = GetElementPropertyValue(boxView, "Color");
            var background = GetElementPropertyValue(boxView, "BackgroundColor");
            if (IsTransparentColorExpression(color) && !IsTransparentColorExpression(background))
            {
                offenders.Add(FormatLocation(relativePath, boxView));
            }
        }

        foreach (var container in doc.Descendants().Where(IsBoxViewSetterContainer))
        {
            var setters = container.Elements(MauiNs + "Setter").ToList();
            var colorSetter = setters.FirstOrDefault(s => (string?)s.Attribute("Property") == "Color");
            if (colorSetter is null)
            {
                continue;
            }

            var color = GetSetterValue(colorSetter);
            var backgroundSetter = setters.FirstOrDefault(s => (string?)s.Attribute("Property") == "BackgroundColor");
            var background = backgroundSetter is not null ? GetSetterValue(backgroundSetter) : null;

            if (IsTransparentColorExpression(color) && !IsTransparentColorExpression(background))
            {
                offenders.Add(FormatLocation(relativePath, colorSetter));
            }
        }

        return offenders;
    }

    private static bool IsBoxViewSetterContainer(XElement element)
    {
        var name = element.Name.LocalName;
        if (name is not ("Style" or "Trigger" or "DataTrigger" or "MultiTrigger"))
        {
            return false;
        }

        return string.Equals((string?)element.Attribute("TargetType"), "BoxView", StringComparison.Ordinal);
    }

    private static string? GetElementPropertyValue(XElement element, string propertyName)
    {
        var attr = (string?)element.Attribute(propertyName);
        if (!string.IsNullOrWhiteSpace(attr))
        {
            return attr.Trim();
        }

        var propElement = element.Element(MauiNs + $"{element.Name.LocalName}.{propertyName}");
        return propElement?.Value.Trim();
    }

    private static string? GetSetterValue(XElement setter)
    {
        var attr = (string?)setter.Attribute("Value");
        if (!string.IsNullOrWhiteSpace(attr))
        {
            return attr.Trim();
        }

        var propElement = setter.Element(MauiNs + "Setter.Value");
        return propElement?.Value.Trim();
    }

    private static bool IsTransparentColorExpression(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var trimmed = value.Trim();
        if (string.Equals(trimmed, "Transparent", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // Zero-alpha hex literals: #0000 (ARGB shorthand) or #00RRGGBB.
        if (Regex.IsMatch(trimmed, "^#0(?:[0-9A-Fa-f]{3})$")
            || Regex.IsMatch(trimmed, "^#00(?:[0-9A-Fa-f]{6})$"))
        {
            return true;
        }

        // Markup extensions such as {StaticResource Transparent}, {DynamicResource Transparent},
        // or {AppThemeBinding Light=Transparent, ...}.
        if (trimmed.StartsWith('{') && trimmed.EndsWith('}'))
        {
            return Regex.IsMatch(trimmed, @"\bTransparent\b", RegexOptions.IgnoreCase);
        }

        return false;
    }

    private static string FormatLocation(string relativePath, XObject node)
    {
        var lineInfo = (IXmlLineInfo)node;
        return lineInfo.HasLineInfo() ? $"{relativePath}:{lineInfo.LineNumber}" : relativePath;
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
