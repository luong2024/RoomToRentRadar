using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace RoomToRentRadarUnitTests.Resources;

/// <summary>
/// US13/T13.6 — regression guards for <c>RadaButton</c> outline/variant styling (SCR-AUTH-01, UC-22).
/// Ensures <c>Border.StrokeProperty</c> binds to <c>SolidColorBrush</c> resources and local values
/// from the default <c>Primary</c> variant do not shadow <c>SetDynamicResource</c> on <c>Outline</c>/<c>Accent</c>/<c>Ghost</c>.
/// </summary>
[TestFixture]
public class RadaButtonStyleTests
{
    private static readonly XNamespace MauiNs = "http://schemas.microsoft.com/dotnet/2021/maui";
    private static readonly XNamespace XNs = "http://schemas.microsoft.com/winfx/2009/xaml";

    private const string RadaButtonCodeBehind = "RoomToRentRadar/Pages/Controls/Common/RadaButton.xaml.cs";
    private const string ColorsXaml = "RoomToRentRadar/Resources/Styles/Colors.xaml";

    [Test]
    public void ApplyVariantStyle_BorderStrokeDynamicResources_ReferenceSolidColorBrushesInColorsXaml()
    {
        var source = File.ReadAllText(Locate(RadaButtonCodeBehind));
        var colorsDoc = XDocument.Load(Locate(ColorsXaml));

        var brushKeys = colorsDoc.Descendants(MauiNs + "SolidColorBrush")
            .Select(el => (string?)el.Attribute(XNs + "Key"))
            .Where(key => !string.IsNullOrWhiteSpace(key))
            .ToHashSet(StringComparer.Ordinal);

        var strokeCalls = Regex.Matches(
            source,
            @"SetDynamicResource\(\s*Border\.StrokeProperty\s*,(?<expr>[^;]+)\);");

        Assert.That(strokeCalls.Count, Is.GreaterThanOrEqualTo(1),
            "RadaButton must bind Border.StrokeProperty via SetDynamicResource for Outline.");

        var referencedKeys = new List<string>();
        foreach (Match call in strokeCalls)
        {
            foreach (Match keyMatch in Regex.Matches(call.Groups["expr"].Value, "\"([^\"]+)\""))
            {
                referencedKeys.Add(keyMatch.Groups[1].Value);
            }
        }

        Assert.That(referencedKeys, Is.Not.Empty,
            "Border.StrokeProperty SetDynamicResource must reference explicit resource keys.");

        foreach (var key in referencedKeys)
        {
            Assert.That(brushKeys, Does.Contain(key),
                $"Border.StrokeProperty expects a Brush, so '{key}' must be declared as a <SolidColorBrush> in Colors.xaml.");
        }
    }

    [Test]
    public void ApplyVariantStyle_ClearsLocalValuesBeforeApplyingVariantResources()
    {
        var source = File.ReadAllText(Locate(RadaButtonCodeBehind));
        var applyStart = source.IndexOf("private void ApplyVariantStyle()", StringComparison.Ordinal);
        Assert.That(applyStart, Is.GreaterThanOrEqualTo(0));

        var switchStart = source.IndexOf("switch (Variant)", applyStart, StringComparison.Ordinal);
        Assert.That(switchStart, Is.GreaterThan(applyStart));

        var preamble = source[applyStart..switchStart];

        Assert.Multiple(() =>
        {
            Assert.That(preamble, Does.Contain("ButtonBorder.ClearValue(VisualElement.BackgroundColorProperty);"),
                "BackgroundColor local values must be cleared before variant DynamicResource bindings.");
            Assert.That(preamble, Does.Contain("ButtonBorder.ClearValue(Border.StrokeProperty);"),
                "Border.Stroke local values must be cleared before Outline DynamicResource binding.");
            Assert.That(preamble, Does.Contain("ClearValue(TextColorProperty);"),
                "TextColor local values (e.g., Colors.White from Primary) must be cleared before Outline/Accent/Ghost DynamicResource bindings.");
        });
    }

    [Test]
    public void ApplyVariantStyle_PrimaryAndAccentVariants_UseThemeAwareInverseTextColor()
    {
        var source = File.ReadAllText(Locate(RadaButtonCodeBehind));
        var primaryStart = source.IndexOf("case RadaButtonVariant.Primary:", StringComparison.Ordinal);
        var secondaryStart = source.IndexOf("case RadaButtonVariant.Secondary:", primaryStart, StringComparison.Ordinal);
        var accentStart = source.IndexOf("case RadaButtonVariant.Accent:", secondaryStart, StringComparison.Ordinal);
        var outlineStart = source.IndexOf("case RadaButtonVariant.Outline:", accentStart, StringComparison.Ordinal);

        var primaryBlock = source[primaryStart..secondaryStart];
        var accentBlock = source[accentStart..outlineStart];

        Assert.Multiple(() =>
        {
            Assert.That(primaryBlock, Does.Contain("SetDynamicResource(TextColorProperty, isDark ? \"TextInverseDark\" : \"TextInverseLight\")"));
            Assert.That(accentBlock, Does.Contain("SetDynamicResource(TextColorProperty, isDark ? \"TextInverseDark\" : \"TextInverseLight\")"));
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

        throw new FileNotFoundException($"Could not locate {relativePath} from test directory.");
    }
}
