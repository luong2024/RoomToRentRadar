using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace RoomToRentRadarUnitTests.Resources;

/// <summary>
/// A StaticResource key that is defined nowhere builds fine and then crashes the screen that uses it.
/// </summary>
[TestFixture]
public sealed class MapScreensResourceKeyTests
{
    private static readonly XName KeyAttribute = XName.Get("Key", "http://schemas.microsoft.com/winfx/2009/xaml");

    private static readonly Regex ResourceReference = new(
        @"\{(?:StaticResource|DynamicResource)\s+(?:Key=)?(?<key>\w+)\}", RegexOptions.Compiled);

    [Test]
    public void MapScreens_ResourceReferences_AreDefined()
    {
        var app = Path.Combine(FindRepositoryRoot(), "RoomToRentRadar");
        var controls = Path.Combine(app, "Pages", "Controls");
        string[] screens =
        [
            Path.Combine(app, "Pages", "MapPage.xaml"),
            .. Directory.GetFiles(Path.Combine(controls, "MapPanels"), "*.xaml"),
            .. Directory.GetFiles(Path.Combine(controls, "RoomDetail"), "*.xaml"),
            Path.Combine(controls, "ListingEditor", "LocationStepView.xaml"),
            Path.Combine(controls, "MapAttributionPill.xaml")
        ];
        var shared = new[] { Path.Combine(app, "App.xaml") }
            .Concat(Directory.GetFiles(Path.Combine(app, "Resources", "Styles"), "*.xaml"))
            .SelectMany(KeysOf)
            .ToHashSet(StringComparer.Ordinal);

        var missing = screens
            .SelectMany(screen =>
            {
                var local = KeysOf(screen).ToHashSet(StringComparer.Ordinal);
                return XDocument.Load(screen).Descendants()
                    .SelectMany(element => element.Attributes())
                    .SelectMany(attribute => ResourceReference.Matches(attribute.Value))
                    .Select(match => match.Groups["key"].Value)
                    .Where(key => !shared.Contains(key) && !local.Contains(key))
                    .Select(key => $"{Path.GetFileName(screen)}: {key}");
            })
            .Distinct()
            .ToList();

        Assert.That(missing, Is.Empty);
    }

    private static IEnumerable<string> KeysOf(string path) =>
        XDocument.Load(path).Descendants()
            .Select(element => element.Attribute(KeyAttribute)?.Value)
            .OfType<string>();

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "RoomToRentRadar.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
