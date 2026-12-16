using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace RoomToRentRadarUnitTests.Resources;

/// <summary>
/// US20 / T20.2 — Static XAML, compiled-binding (<c>x:DataType</c>), design-token (zero hex),
/// zero-emoji icon, 48 dp touch-target, and EN/VI localization completeness guards for
/// <c>SCR-ADM-01</c> (<c>AdminModerationPage.xaml</c>) and <c>SCR-ADM-03</c> (<c>AdminReportDetailPage.xaml</c>).
/// </summary>
[TestFixture]
public class AdminReportCenterStyleTests
{
    private static readonly XNamespace MauiNs = "http://schemas.microsoft.com/dotnet/2021/maui";
    private static readonly XNamespace XNs = "http://schemas.microsoft.com/winfx/2009/xaml";
    private static readonly Regex HexColorRegex = new(@"#[0-9A-Fa-f]{6}([0-9A-Fa-f]{2})?\b", RegexOptions.Compiled);

    private static readonly string[] AllowedMinTouchHeights =
    [
        "{StaticResource MinTouchTarget}",
        "{StaticResource Space48}",
        "48",
        "50",
        "52",
        "64"
    ];

    [TestCase("AdminModerationPage.xaml", "vm:AdminModerationPageModel")]
    [TestCase("AdminReportDetailPage.xaml", "vm:AdminReportDetailPageModel")]
    public void Us20AdminPages_DeclareDataTypeEverywhere_UseTokensNotHex_AndContainZeroEmojiIcons(
        string pageFileName,
        string expectedRootDataType)
    {
        var doc = LoadXml("RoomToRentRadar", "Pages", pageFileName);
        var root = doc.Root!;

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

        var hexMatches = doc.Descendants()
            .SelectMany(el => el.Attributes()
                .Where(attr => HexColorRegex.IsMatch(attr.Value))
                .Select(attr => $"{el.Name.LocalName}.{attr.Name.LocalName}={attr.Value}")
                .Concat(el.Nodes().OfType<XText>()
                    .Where(t => HexColorRegex.IsMatch(t.Value))
                    .Select(t => $"{el.Name.LocalName}={t.Value.Trim()}")))
            .ToList();
        Assert.That(hexMatches, Is.Empty, $"Found hard-coded hex colors in {pageFileName}: {string.Join(", ", hexMatches)}");

        var rawText = doc.ToString();
        Assert.That(ContainsEmoji(rawText), Is.False, $"{pageFileName} must not use emoji characters as icons.");
    }

    [Test]
    public void AdminReportDetailPage_InteractiveTargets_MeetMinimum48DpTouchTargetAndUseFluentIcons()
    {
        var doc = LoadXml("RoomToRentRadar", "Pages", "AdminReportDetailPage.xaml");

        var tapTargets = doc.Descendants(MauiNs + "TapGestureRecognizer")
            .Select(t => t.Parent?.Parent)
            .OfType<XElement>()
            .ToList();

        var buttons = doc.Descendants(MauiNs + "Button").ToList();
        var fluentUsages = doc.Descendants()
            .SelectMany(el => el.Attributes())
            .Count(attr => attr.Value.Contains("fonts:FluentUI.", StringComparison.Ordinal));

        Assert.Multiple(() =>
        {
            Assert.That(tapTargets, Is.Not.Empty);
            foreach (var target in tapTargets)
            {
                var height = (string?)target.Attribute("HeightRequest") ?? (string?)target.Attribute("MinimumHeightRequest");
                Assert.That(
                    AllowedMinTouchHeights,
                    Does.Contain(height),
                    $"Interactive tap target <{target.Name.LocalName}> in AdminReportDetailPage.xaml must be >= 48dp (was '{height ?? "<unset>"}').");
            }

            Assert.That(buttons, Is.Not.Empty);
            foreach (var button in buttons)
            {
                var height = (string?)button.Attribute("HeightRequest") ?? (string?)button.Attribute("MinimumHeightRequest");
                Assert.That(
                    AllowedMinTouchHeights,
                    Does.Contain(height),
                    $"Button in AdminReportDetailPage.xaml must be >= 48dp (was '{height ?? "<unset>"}').");
            }

            Assert.That(fluentUsages, Is.GreaterThanOrEqualTo(8), "AdminReportDetailPage.xaml should use FluentUI glyphs.");
        });
    }

    [Test]
    public void AdminModerationPage_ReportsInteractiveTargets_Meet48DpAndDeclareAccessibilityDescriptions()
    {
        var doc = LoadXml("RoomToRentRadar", "Pages", "AdminModerationPage.xaml");

        string[] reportCommands =
        [
            "FilterReportStatusCommand",
            "FilterReportTargetTypeCommand",
            "SelectReportReasonCommand",
            "OpenReportDetailCommand"
        ];

        var reportTapTargets = doc.Descendants(MauiNs + "TapGestureRecognizer")
            .Where(t => reportCommands.Any(cmd => ((string?)t.Attribute("Command") ?? string.Empty).Contains(cmd, StringComparison.Ordinal)))
            .ToList();

        Assert.Multiple(() =>
        {
            foreach (var cmd in reportCommands)
            {
                Assert.That(
                    reportTapTargets.Any(t => ((string?)t.Attribute("Command") ?? string.Empty).Contains(cmd, StringComparison.Ordinal)),
                    Is.True,
                    $"Expected TapGestureRecognizer bound to '{cmd}' in AdminModerationPage.xaml.");
            }

            foreach (var target in reportTapTargets.Select(t => t.Parent?.Parent).OfType<XElement>())
            {
                var height = (string?)target.Attribute("HeightRequest") ?? (string?)target.Attribute("MinimumHeightRequest");
                Assert.That(
                    AllowedMinTouchHeights,
                    Does.Contain(height),
                    $"Report tap target <{target.Name.LocalName}> in AdminModerationPage.xaml must be >= 48dp (was '{height ?? "<unset>"}').");

                var semDesc = target.Attributes()
                    .FirstOrDefault(a => a.Name.LocalName == "SemanticProperties.Description")?.Value;
                Assert.That(
                    semDesc,
                    Is.Not.Null.And.Not.Empty,
                    $"Report tap target <{target.Name.LocalName}> in AdminModerationPage.xaml must declare SemanticProperties.Description.");
            }
        });
    }

    [Test]
    public void AdminReportDetailPage_UsesMutuallyExclusiveBadgesSafeDestructiveSubmitAndAaDarkContrast()
    {
        var doc = LoadXml("RoomToRentRadar", "Pages", "AdminReportDetailPage.xaml");
        var raw = doc.ToString();

        var whiteTextSetters = doc.Descendants(MauiNs + "Setter")
            .Where(s => (string?)s.Attribute("Property") == "TextColor"
                && string.Equals((string?)s.Attribute("Value"), "{StaticResource White}", StringComparison.Ordinal))
            .ToList();

        Assert.Multiple(() =>
        {
            Assert.That(raw, Does.Contain("IsDestructiveSubmitEnabled"));
            Assert.That(raw, Does.Contain("IsLandlordVerifiedBadge"));
            Assert.That(raw, Does.Contain("IsTargetUserVerifiedBadge"));
            Assert.That(raw, Does.Contain("HasChatMessages"));
            Assert.That(raw, Does.Not.Contain("ChatMessagesLoaded"));
            Assert.That(raw, Does.Not.Contain("Binding=\"{Binding IsDestructiveActionSelected}\""));
            Assert.That(whiteTextSetters, Is.Empty, "Danger surfaces in Dark Mode must use TextInverseLight/TextInverseDark (4.96:1), never StaticResource White (3.76:1).");
            Assert.That(raw, Does.Contain("TextInverseDark"));
        });
    }

    [Test]
    public void Us20AppResources_AllAdminReportCenterKeysExistAndAreNonEmptyInEnglishAndVietnamese()
    {
        var appEn = LoadXml("RoomToRentRadar", "Resources", "Strings", "AppResources.resx");
        var appVi = LoadXml("RoomToRentRadar", "Resources", "Strings", "AppResources.vi.resx");

        string[] requiredKeys =
        [
            "Error_ETAG_MISMATCH",
            "Error_CONCURRENCY_CONFLICT",
            "ReportUser_ChatContextNotice",
            "AdminMod_Reports_EmptyTitle",
            "AdminMod_Reports_EmptyMessage",
            "AdminMod_Reports_FilteredEmpty_Title",
            "AdminMod_Reports_FilteredEmpty_Message",
            "AdminMod_Reports_Filter_TypeLabel",
            "AdminMod_Reports_Filter_ReasonLabel",
            "AdminMod_Reports_Status_Open",
            "AdminMod_Reports_Status_ActionTaken",
            "AdminMod_Reports_Status_Dismissed",
            "AdminMod_Reports_Target_Listing",
            "AdminMod_Reports_Target_User",
            "AdminMod_Reports_ChatBadge",
            "AdminMod_Enforcement_SuspendListing",
            "AdminMod_Enforcement_WarnUser",
            "AdminMod_Enforcement_LockUser",
            "AdminReport_OpenUser_Description",
            "AdminReport_CallSubject_Description",
            "AdminReport_Section_TargetListing",
            "AdminReport_Section_Landlord",
            "AdminReport_Section_TargetUser",
            "AdminReport_Section_ReportDetails",
            "AdminReport_Section_ChatSnippet",
            "AdminReport_Section_ResolutionSummary",
            "AdminReport_Metric_OpenReports_One",
            "AdminReport_Metric_OpenReports_Many",
            "AdminReport_Metric_Violations_Zero",
            "AdminReport_Metric_Violations_One",
            "AdminReport_Metric_Violations_Many",
            "AdminReport_MemberSinceFormat",
            "AdminReport_NoNote",
            "AdminReport_Chat_RoomContextFormat",
            "AdminReport_Chat_ReportedUserTag",
            "AdminReport_Chat_ReporterTag",
            "AdminReport_Chat_ViewRoom",
            "AdminReport_Chat_EmptyMessages",
            "AdminReport_Enforcement_Heading",
            "AdminReport_Action_WarnLandlord",
            "AdminReport_Action_WarnLandlord_Desc",
            "AdminReport_Action_SuspendListing",
            "AdminReport_Action_SuspendListing_Desc",
            "AdminReport_Action_WarnUser",
            "AdminReport_Action_WarnUser_Desc",
            "AdminReport_Action_LockUser",
            "AdminReport_Action_LockUser_Desc",
            "AdminReport_Action_RequiredError",
            "AdminReport_Impact_Suspend",
            "AdminReport_Impact_Lock",
            "AdminReport_Hint_AlreadySuspended",
            "AdminReport_Hint_AlreadyLocked",
            "AdminReport_Note_OptionalLabel",
            "AdminReport_Note_RequiredLabel",
            "AdminReport_Note_OptionalPlaceholder",
            "AdminReport_Note_RequiredPlaceholder",
            "AdminReport_Note_SuspendPlaceholder",
            "AdminReport_Note_MinSuspendError",
            "AdminReport_Button_Dismiss",
            "AdminReport_Button_Warn",
            "AdminReport_Button_Suspend",
            "AdminReport_Button_Lock",
            "AdminReport_Toast_Dismissed",
            "AdminReport_Toast_Warned",
            "AdminReport_Toast_Suspended",
            "AdminReport_Toast_Locked",
            "AdminReport_ResolvedByFormat",
            "AdminReport_ResolvedOnFormat",
            "AdminReport_ResolutionNote_Label",
            "AdminReport_NotFound_Title",
            "AdminReport_NotFound_Message",
            "AdminReport_ForbiddenRoleError"
        ];

        Assert.Multiple(() =>
        {
            foreach (var key in requiredKeys)
            {
                Assert.That(GetResxValue(appEn, key), Is.Not.Null.And.Not.Empty, $"Missing/empty EN AppResources key '{key}'.");
                Assert.That(GetResxValue(appVi, key), Is.Not.Null.And.Not.Empty, $"Missing/empty VI AppResources key '{key}'.");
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
