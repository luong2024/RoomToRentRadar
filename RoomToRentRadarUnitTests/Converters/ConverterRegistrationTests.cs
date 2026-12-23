using System.Globalization;
using System.Xml.Linq;
using RoomToRentRadar.Converters;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadarUnitTests.Converters;

/// <summary>
/// US15/T00.18 — App.xaml resource-registration contract for the converters resolved by XAML
/// (<c>{StaticResource &lt;Name&gt;Converter}</c>). The keys must map to compilable types in the
/// <c>RoomToRentRadar.Converters</c> namespace, which this fixture also smoke-tests directly.
/// </summary>
[TestFixture]
public class ConverterRegistrationTests
{
    private const string AppXamlRelativePath = "RoomToRentRadar/App.xaml";
    private const string ConvertersClrNamespace = "clr-namespace:RoomToRentRadar.Converters";

    private static readonly XNamespace MauiNs = "http://schemas.microsoft.com/dotnet/2021/maui";
    private static readonly XNamespace XNs = "http://schemas.microsoft.com/winfx/2009/xaml";
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");

    [Test]
    public void AppXaml_ConvertersXmlns_ResolvesToConvertersClrNamespace()
    {
        var root = LoadAppXaml().Root!;

        Assert.That((string?)root.Attribute(XNamespace.Xmlns + "converters"), Is.EqualTo(ConvertersClrNamespace),
            "App.xaml must declare the converters prefix for the RoomToRentRadar.Converters namespace.");
    }

    [TestCase("CurrencyConverter")]
    [TestCase("NumberConverter")]
    [TestCase("DateConverter")]
    [TestCase("TimeConverter")]
    [TestCase("AreaConverter")]
    [TestCase("DistanceConverter")]
    [TestCase("EnumLabelConverter")]
    [TestCase("InverseBoolConverter")]
    public void AppXaml_ConverterKey_IsRegisteredOnceInResourceDictionaryWithMatchingConvertersType(string key)
    {
        var matches = LoadAppXaml().Descendants()
            .Where(element => (string?)element.Attribute(XNs + "Key") == key)
            .ToList();

        Assert.That(matches, Has.Count.EqualTo(1), $"App.xaml must register '{key}' exactly once.");

        var registration = matches[0];
        Assert.Multiple(() =>
        {
            Assert.That(registration.Name.LocalName, Is.EqualTo(key));
            Assert.That(registration.Name.NamespaceName, Is.EqualTo(ConvertersClrNamespace));
            Assert.That(registration.Parent?.Name, Is.EqualTo(MauiNs + "ResourceDictionary"),
                $"'{key}' must be a direct entry of the application ResourceDictionary.");
        });
    }

    [Test]
    public void AppXaml_ResourceDictionaryKeys_HaveNoDuplicates()
    {
        var duplicateKeys = LoadAppXaml().Descendants()
            .Select(element => (string?)element.Attribute(XNs + "Key"))
            .Where(key => key is not null)
            .GroupBy(key => key!, StringComparer.Ordinal)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .ToList();

        Assert.That(duplicateKeys, Is.Empty, $"Duplicate x:Key values in App.xaml: {string.Join(", ", duplicateKeys)}");
    }

    [Test]
    public void EnumLabelConverter_CompiledType_ImplementsValueAndMultiValueContractsAndFormatsRoomType()
    {
        var converter = new EnumLabelConverter();

        Assert.Multiple(() =>
        {
            Assert.That(converter, Is.InstanceOf<IValueConverter>());
            Assert.That(converter, Is.InstanceOf<IMultiValueConverter>());
        });
        Assert.That(converter.Convert(RoomType.BoardingRoom, typeof(string), null, English), Is.EqualTo("Boarding room"));
    }

    [Test]
    public void InverseBoolConverter_CompiledType_ImplementsValueContractAndInvertsBool()
    {
        var converter = new InverseBoolConverter();

        Assert.That(converter, Is.InstanceOf<IValueConverter>());
        Assert.That(converter.Convert(true, typeof(bool), null, English), Is.EqualTo(false));
    }

    private static XDocument LoadAppXaml() => XDocument.Load(LocateAppXaml());

    private static string LocateAppXaml()
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, AppXamlRelativePath);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        throw new FileNotFoundException($"Could not locate {AppXamlRelativePath} from test directory.");
    }
}
