using System.Globalization;
using System.Text.RegularExpressions;
using RoomToRentRadar.Resources.Strings;

namespace RoomToRentRadarUnitTests.Resources;

[TestFixture]
public class AppCultureTests
{
    private CultureInfo? _originalAppCulture;
    private CultureInfo _originalCurrentCulture = null!;
    private CultureInfo _originalCurrentUiCulture = null!;

    [SetUp]
    public void SetUp()
    {
        _originalAppCulture = AppResources.Culture;
        _originalCurrentCulture = Thread.CurrentThread.CurrentCulture;
        _originalCurrentUiCulture = Thread.CurrentThread.CurrentUICulture;
    }

    [TearDown]
    public void TearDown()
    {
        AppResources.Culture = _originalAppCulture;
        Thread.CurrentThread.CurrentCulture = _originalCurrentCulture;
        Thread.CurrentThread.CurrentUICulture = _originalCurrentUiCulture;
    }

    [Test]
    public void Current_WhenAppResourcesCultureSet_ReturnsAppResourcesCulture()
    {
        var french = CultureInfo.GetCultureInfo("fr-FR");
        AppResources.Culture = french;
        Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("vi-VN");
        Thread.CurrentThread.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");

        Assert.That(AppCulture.Current, Is.EqualTo(french));
    }

    [Test]
    public void Current_WhenAppResourcesCultureNull_FallsBackToThreadCurrentCulture()
    {
        var vi = CultureInfo.GetCultureInfo("vi-VN");
        var en = CultureInfo.GetCultureInfo("en-US");
        AppResources.Culture = null;
        Thread.CurrentThread.CurrentCulture = vi;
        Thread.CurrentThread.CurrentUICulture = en;

        Assert.That(AppCulture.Current, Is.EqualTo(vi));
    }

    [Test]
    public void CurrentUI_WhenAppResourcesCultureSet_ReturnsAppResourcesCulture()
    {
        var french = CultureInfo.GetCultureInfo("fr-FR");
        AppResources.Culture = french;
        Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("vi-VN");
        Thread.CurrentThread.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");

        Assert.That(AppCulture.CurrentUI, Is.EqualTo(french));
    }

    [Test]
    public void CurrentUI_WhenAppResourcesCultureNull_FallsBackToThreadCurrentUICulture()
    {
        var vi = CultureInfo.GetCultureInfo("vi-VN");
        var en = CultureInfo.GetCultureInfo("en-US");
        AppResources.Culture = null;
        Thread.CurrentThread.CurrentCulture = vi;
        Thread.CurrentThread.CurrentUICulture = en;

        Assert.That(AppCulture.CurrentUI, Is.EqualTo(en));
    }

    [Test]
    public void Resolve_WhenExplicitCultureProvided_ReturnsExplicitCulture()
    {
        var vi = CultureInfo.GetCultureInfo("vi-VN");
        var en = CultureInfo.GetCultureInfo("en-US");
        AppResources.Culture = vi;

        Assert.That(AppCulture.Resolve(en), Is.EqualTo(en));
    }

    [Test]
    public void Resolve_WhenExplicitCultureNull_FallsBackToAppCultureCurrent()
    {
        var vi = CultureInfo.GetCultureInfo("vi-VN");
        AppResources.Culture = vi;

        Assert.That(AppCulture.Resolve(null), Is.EqualTo(vi));
    }

    [Test]
    public void ProductionCode_DoesNotRepeatAppResourcesCultureFallback()
    {
        var repoRoot = FindRepoRoot();
        var appDir = Path.Combine(repoRoot, "RoomToRentRadar");
        var pattern = new Regex(@"AppResources\.Culture\s*\?\?", RegexOptions.CultureInvariant);

        var offenders = Directory.EnumerateFiles(appDir, "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                && !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                && !path.EndsWith($"{Path.DirectorySeparatorChar}AppCulture.cs", StringComparison.OrdinalIgnoreCase))
            .Where(path => pattern.IsMatch(File.ReadAllText(path)))
            .Select(path => Path.GetRelativePath(repoRoot, path))
            .ToList();

        Assert.That(offenders, Is.Empty);
    }

    private static string FindRepoRoot()
    {
        var current = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (current is not null)
        {
            if (File.Exists(Path.Combine(current.FullName, "RoomToRentRadar.slnx")))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate RoomToRentRadar.slnx.");
    }
}
