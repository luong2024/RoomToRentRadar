using System.Xml.Linq;

namespace RoomToRentRadarUnitTests.Resources;

/// <summary>
/// US08 / T08.12 — Static XAML, compiled-binding (<c>x:DataType</c>), zero-emoji icon,
/// and EN/VI resource guards ensuring the retired per-listing approval flow stays removed
/// from <c>SCR-LL-01</c>, <c>SCR-LL-02</c>, and <c>SCR-ADM-01</c> (ADR-011).
/// </summary>
[TestFixture]
public class DirectPublishXamlAndResourceGuardTests
{
    private static readonly XNamespace MauiNs = "http://schemas.microsoft.com/dotnet/2021/maui";
    private static readonly XNamespace XNs = "http://schemas.microsoft.com/winfx/2009/xaml";

    private static readonly string[][] DirectPublishXamlFiles =
    [
        ["RoomToRentRadar", "Pages", "Controls", "ListingEditor", "ReviewStepView.xaml"],
        ["RoomToRentRadar", "Pages", "ListingEditorPage.xaml"],
        ["RoomToRentRadar", "Pages", "MyListingsPage.xaml"],
        ["RoomToRentRadar", "Pages", "AdminModerationPage.xaml"],
        ["RoomToRentRadar", "AppShell.xaml"]
    ];

    private static readonly string[] RetiredXamlTokens =
    [
        "ResubmitCommand",
        "CanResubmit",
        "IsResubmitEnabled",
        "NeedsReReview",
        "ReviewStatusPendingText"
    ];

    private static readonly string[] RetiredResourcePhrases =
    [
        "24 hours",
        "24 giờ",
        "pending review",
        "Submit for review",
        "resubmitting",
        "gửi duyệt",
        "chờ duyệt",
        "kiểm duyệt"
    ];

    [Test]
    public void DirectPublishXaml_ContainsNoRetiredListingApprovalUi_AndDeclaresCompiledBindings()
    {
        Assert.Multiple(() =>
        {
            foreach (var relativeParts in DirectPublishXamlFiles)
            {
                AssertXamlContract(relativeParts);
            }

            // SCR-LL-02 review step shows direct publication, not a pending-review wait.
            var reviewStepRaw = ReadText("RoomToRentRadar", "Pages", "Controls", "ListingEditor", "ReviewStepView.xaml");
            Assert.That(
                reviewStepRaw.Contains("clock_24_regular", StringComparison.Ordinal),
                Is.False,
                "ReviewStepView.xaml must not contain the retired pending-review clock icon.");
            Assert.That(
                reviewStepRaw.Contains("checkmark_circle_24_regular", StringComparison.Ordinal),
                Is.True,
                "ReviewStepView.xaml must show the direct-publish checkmark icon.");
            Assert.That(
                reviewStepRaw.Contains("ReviewPublishStatusText", StringComparison.Ordinal),
                Is.True,
                "ReviewStepView.xaml must bind to ReviewPublishStatusText.");
        });
    }

    [Test]
    public void DirectPublishResources_ActiveListingCopy_HasNoRetiredReviewPhrases()
    {
        var en = GetResxValues(LoadXml("RoomToRentRadar", "Resources", "Strings", "AppResources.resx"));
        var vi = GetResxValues(LoadXml("RoomToRentRadar", "Resources", "Strings", "AppResources.vi.resx"));

        Assert.Multiple(() =>
        {
            AssertActiveListingCopy("en-US", en);
            AssertActiveListingCopy("vi-VN", vi);
        });
    }

    private static void AssertXamlContract(string[] relativeParts)
    {
        var fileName = relativeParts[^1];
        var raw = ReadText(relativeParts);
        var doc = LoadXml(relativeParts);

        foreach (var token in RetiredXamlTokens)
        {
            Assert.That(
                raw.Contains(token, StringComparison.Ordinal),
                Is.False,
                $"{fileName} must not contain retired listing approval UI token '{token}'.");
        }

        if (!string.Equals(fileName, "AppShell.xaml", StringComparison.Ordinal))
        {
            Assert.That(
                (string?)doc.Root!.Attribute(XNs + "DataType"),
                Is.Not.Null.And.Not.Empty,
                $"{fileName} root element must declare x:DataType (Compiled Bindings).");
        }

        foreach (var dataTemplate in doc.Descendants(MauiNs + "DataTemplate"))
        {
            Assert.That(
                (string?)dataTemplate.Attribute(XNs + "DataType"),
                Is.Not.Null.And.Not.Empty,
                $"Every DataTemplate in {fileName} must declare x:DataType.");
        }

        Assert.That(ContainsEmoji(raw), Is.False, $"{fileName} must not use emoji characters as icons.");
    }

    private static void AssertActiveListingCopy(string language, Dictionary<string, string> values)
    {
        var activeKeys = values.Keys
            .Where(name => name.StartsWith("ListingEditor_", StringComparison.Ordinal)
                || name == "MyListings_Pending_Message")
            .ToList();

        Assert.That(activeKeys, Is.Not.Empty, $"{language} must define active listing editor resources.");
        Assert.That(activeKeys, Does.Contain("MyListings_Pending_Message"), $"{language} must define MyListings_Pending_Message.");
        Assert.That(
            activeKeys,
            Does.Contain("ListingEditor_Review_PublishStatus"),
            $"{language} must define ListingEditor_Review_PublishStatus.");
        Assert.That(
            values.ContainsKey("ListingEditor_Review_StatusPending"),
            Is.False,
            $"{language} must not contain retired key ListingEditor_Review_StatusPending.");

        foreach (var key in activeKeys)
        {
            var value = values[key];
            Assert.That(value, Is.Not.Empty, $"{language} resource '{key}' must be non-empty.");
            if (value.Length == 0)
            {
                continue;
            }

            foreach (var phrase in RetiredResourcePhrases)
            {
                Assert.That(
                    value.Contains(phrase, StringComparison.OrdinalIgnoreCase),
                    Is.False,
                    $"{language} resource '{key}' must not contain retired review phrase '{phrase}': {value}");
            }
        }
    }

    private static Dictionary<string, string> GetResxValues(XDocument resx) =>
        resx.Descendants("data")
            .Where(data => !string.IsNullOrWhiteSpace((string?)data.Attribute("name")))
            .ToDictionary(
                data => (string)data.Attribute("name")!,
                data => data.Element("value")?.Value.Trim() ?? string.Empty,
                StringComparer.Ordinal);

    private static XDocument LoadXml(params string[] relativeParts) => XDocument.Load(ResolvePath(relativeParts));

    private static string ReadText(params string[] relativeParts) => File.ReadAllText(ResolvePath(relativeParts));

    private static string ResolvePath(params string[] relativeParts)
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine([dir.FullName, .. relativeParts]);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        throw new FileNotFoundException($"Could not locate {Path.Combine(relativeParts)}.");
    }

    private static bool ContainsEmoji(string text)
    {
        foreach (var rune in text.EnumerateRunes())
        {
            var cp = rune.Value;
            if ((cp >= 0x1F300 && cp <= 0x1FAFF) ||
                (cp >= 0x2600 && cp <= 0x27BF) ||
                cp == 0xFE0F)
            {
                return true;
            }
        }

        return false;
    }
}
