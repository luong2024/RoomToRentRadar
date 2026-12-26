using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace RoomToRentRadarUnitTests.Resources;

/// <summary>
/// T18.4 / US18 — Static XAML, compiled-binding (<c>x:DataType</c>), zero-emoji icon,
/// 48dp touch-target, design-token, and EN/VI localization completeness guards for
/// <c>SCR-ACC-04</c> (<c>MyReportsPage.xaml</c>) and <c>SCR-ROOM-04</c> (<c>ReportListingPage.xaml</c>).
/// </summary>
[TestFixture]
public class MyReportsAndReportPageStyleTests
{
    private static readonly XNamespace MauiNs = "http://schemas.microsoft.com/dotnet/2021/maui";
    private static readonly XNamespace XNs = "http://schemas.microsoft.com/winfx/2009/xaml";
    private static readonly Regex HexColorRegex = new(@"#[0-9A-Fa-f]{6}([0-9A-Fa-f]{2})?\b", RegexOptions.Compiled);

    [TestCase("MyReportsPage.xaml", "vm:MyReportsPageModel")]
    [TestCase("ReportListingPage.xaml", "vm:ReportListingPageModel")]
    public void Us18Pages_DeclareDataTypeEverywhere_UseTokensNotHex_AndContainZeroEmojiIcons(
        string pageFileName,
        string expectedRootDataType)
    {
        var doc = LoadXml("RoomToRentRadar", "Pages", pageFileName);
        var root = doc.Root!;

        // 1. Root ContentPage and every DataTemplate must declare x:DataType (AGENTS.md §6).
        var dataTemplates = doc.Descendants(MauiNs + "DataTemplate").ToList();
        Assert.Multiple(() =>
        {
            Assert.That((string?)root.Attribute(XNs + "DataType"), Is.EqualTo(expectedRootDataType));
            Assert.That(dataTemplates, Is.Not.Empty);
            foreach (var dt in dataTemplates)
            {
                Assert.That(
                    (string?)dt.Attribute(XNs + "DataType"),
                    Is.Not.Null.And.Not.Empty,
                    $"Every DataTemplate in {pageFileName} must declare x:DataType.");
            }
        });

        // 2. Zero hard-coded hex colors in XAML attributes (tokens only — AGENTS.md §6).
        var hexMatches = doc.Descendants()
            .SelectMany(el => el.Attributes())
            .Where(attr => HexColorRegex.IsMatch(attr.Value))
            .Select(attr => $"{attr.Parent?.Name.LocalName}.{attr.Name.LocalName}={attr.Value}")
            .ToList();
        Assert.That(hexMatches, Is.Empty, $"Found hard-coded hex colors in {pageFileName}: {string.Join(", ", hexMatches)}");

        // 3. Zero Unicode emoji/pictograph icons (GUARDRAILS §1.4; FluentUI glyphs only).
        var rawText = doc.ToString();
        Assert.That(ContainsEmoji(rawText), Is.False, $"{pageFileName} must not use emoji characters as icons.");
    }

    [Test]
    public void MyReportsPage_InteractiveTargets_MeetMinimum48DpTouchTargetAndUseFluentIcons()
    {
        var doc = LoadXml("RoomToRentRadar", "Pages", "MyReportsPage.xaml");

        var backButton = doc.Descendants(MauiNs + "Grid")
            .Single(g => (string?)g.Attribute("AutomationId") == "MyReportsBackButton");

        var tapGrids = doc.Descendants(MauiNs + "TapGestureRecognizer")
            .Select(t => t.Parent?.Parent)
            .OfType<XElement>()
            .ToList();

        var fluentUsages = doc.Descendants()
            .SelectMany(el => el.Attributes())
            .Count(attr => attr.Value.Contains("fonts:FluentUI.", StringComparison.Ordinal));

        Assert.Multiple(() =>
        {
            Assert.That((string?)backButton.Attribute("WidthRequest"), Is.EqualTo("{StaticResource Space48}"));
            Assert.That((string?)backButton.Attribute("HeightRequest"), Is.EqualTo("{StaticResource Space48}"));
            Assert.That(tapGrids, Is.Not.Empty);
            foreach (var target in tapGrids)
            {
                var height = (string?)target.Attribute("HeightRequest") ?? (string?)target.Attribute("MinimumHeightRequest");
                Assert.That(
                    height,
                    Is.EqualTo("{StaticResource Space48}").Or.EqualTo("48").Or.EqualTo("52"),
                    $"Interactive tap target in MyReportsPage.xaml must be >= 48dp (was '{height ?? "<unset>"}').");
            }

            Assert.That(fluentUsages, Is.GreaterThanOrEqualTo(3), "MyReportsPage.xaml should use FluentUI glyphs.");
        });
    }

    [Test]
    public void ReportListingPage_InteractiveTargets_MeetMinimum48DpTouchTargetAndUseFluentIcons()
    {
        var doc = LoadXml("RoomToRentRadar", "Pages", "ReportListingPage.xaml");

        var tapGrids = doc.Descendants(MauiNs + "TapGestureRecognizer")
            .Select(t => t.Parent?.Parent)
            .OfType<XElement>()
            .ToList();

        var buttons = doc.Descendants(MauiNs + "Button").ToList();
        var fluentUsages = doc.Descendants()
            .SelectMany(el => el.Attributes())
            .Count(attr => attr.Value.Contains("fonts:FluentUI.", StringComparison.Ordinal));

        Assert.Multiple(() =>
        {
            Assert.That(tapGrids, Is.Not.Empty);
            foreach (var target in tapGrids)
            {
                var height = (string?)target.Attribute("HeightRequest") ?? (string?)target.Attribute("MinimumHeightRequest");
                Assert.That(
                    height,
                    Is.EqualTo("{StaticResource Space48}").Or.EqualTo("48").Or.EqualTo("52"),
                    $"Interactive tap target in ReportListingPage.xaml must be >= 48dp (was '{height ?? "<unset>"}').");
            }

            Assert.That(buttons, Is.Not.Empty);
            foreach (var button in buttons)
            {
                var height = (string?)button.Attribute("HeightRequest") ?? (string?)button.Attribute("MinimumHeightRequest");
                Assert.That(
                    height,
                    Is.EqualTo("{StaticResource Space48}").Or.EqualTo("48").Or.EqualTo("52"),
                    $"Button in ReportListingPage.xaml must be >= 48dp (was '{height ?? "<unset>"}').");
            }

            Assert.That(fluentUsages, Is.GreaterThanOrEqualTo(5), "ReportListingPage.xaml should use FluentUI glyphs.");
        });
    }

    [Test]
    public void Us18AppAndNotificationResources_AllKeysExistAndAreNonEmptyInEnglishAndVietnamese()
    {
        var appEn = LoadXml("RoomToRentRadar", "Resources", "Strings", "AppResources.resx");
        var appVi = LoadXml("RoomToRentRadar", "Resources", "Strings", "AppResources.vi.resx");
        var notiEn = LoadXml("RoomToRentRadar.Application", "Resources", "NotificationTexts.resx");
        var notiVi = LoadXml("RoomToRentRadar.Application", "Resources", "NotificationTexts.vi.resx");

        string[] appKeys =
        [
            "Account_Item_MyReports",
            "Report_Confirmation_ViewMyReports",
            "RoomDetail_ReportLandlord",
            "Chat_ReportUser_Description",
            "ReportReason_Scam",
            "ReportReason_IncorrectInformation",
            "ReportReason_AlreadyRented",
            "ReportReason_Duplicate",
            "ReportReason_InappropriateContent",
            "ReportReason_Harassment",
            "ReportReason_Spam",
            "ReportReason_FakeProfile",
            "ReportReason_Other",
            "ReportUser_Title",
            "ReportUser_NotePlaceholder",
            "ReportUser_Guest_Title",
            "ReportUser_Guest_Message",
            "ReportUser_InvalidTarget_Title",
            "ReportUser_InvalidTarget_Message",
            "ReportUser_SelfReport_Title",
            "ReportUser_SelfReport_Message",
            "Report_OwnListing_Title",
            "Report_OwnListing_Message",
            "ReportUser_Error_AlreadyReported",
            "ReportUser_Error_NotFound",
            "ReportUser_TargetCard_Accessibility",
            "ReportUser_TargetCard_NameOnly_Accessibility",
            "MyReports_Title",
            "MyReports_Back_Description",
            "MyReports_FilterLabel_Status",
            "MyReports_FilterLabel_Type",
            "MyReports_Filter_All",
            "MyReports_Filter_AllTypes",
            "MyReports_Status_Open",
            "MyReports_Status_ActionTaken",
            "MyReports_Status_Dismissed",
            "MyReports_TargetType_Listing",
            "MyReports_TargetType_User",
            "MyReports_SubmittedOnFormat",
            "MyReports_ResolvedOnFormat",
            "MyReports_YourNote_Heading",
            "MyReports_AdminResponse_Heading",
            "MyReports_ViewListing",
            "MyReports_Empty_Title",
            "MyReports_Empty_Message",
            "MyReports_FilteredEmpty_Title",
            "MyReports_FilteredEmpty_Message",
            "MyReports_ClearFilters"
        ];

        string[] notificationKeys =
        [
            "ReportResolved_Reporter_Title",
            "ReportResolved_Reporter_Dismissed_Body",
            "ReportResolved_Reporter_ActionTaken_Body",
            "ReportResolved_LandlordFix_Title",
            "ReportResolved_LandlordFix_Body",
            "ReportResolved_Reporter_User_Dismissed_Body",
            "ReportResolved_Reporter_User_ActionTaken_Body",
            "ReportResolved_UserWarning_Title",
            "ReportResolved_UserWarning_Body"
        ];

        Assert.Multiple(() =>
        {
            foreach (var key in appKeys)
            {
                Assert.That(GetResxValue(appEn, key), Is.Not.Null.And.Not.Empty, $"Missing/empty EN AppResources key '{key}'.");
                Assert.That(GetResxValue(appVi, key), Is.Not.Null.And.Not.Empty, $"Missing/empty VI AppResources key '{key}'.");
            }

            foreach (var key in notificationKeys)
            {
                Assert.That(GetResxValue(notiEn, key), Is.Not.Null.And.Not.Empty, $"Missing/empty EN NotificationTexts key '{key}'.");
                Assert.That(GetResxValue(notiVi, key), Is.Not.Null.And.Not.Empty, $"Missing/empty VI NotificationTexts key '{key}'.");
            }
        });
    }

    private static string? GetResxValue(XDocument resx, string key) =>
        resx.Descendants("data")
            .FirstOrDefault(d => (string?)d.Attribute("name") == key)
            ?.Element("value")
            ?.Value
            ?.Trim();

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

    private static XDocument LoadXml(params string[] relativeParts)
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine([dir.FullName, .. relativeParts]);
            if (File.Exists(candidate))
            {
                return XDocument.Load(candidate);
            }

            dir = dir.Parent;
        }

        throw new FileNotFoundException($"Could not locate {Path.Combine(relativeParts)}.");
    }
}
