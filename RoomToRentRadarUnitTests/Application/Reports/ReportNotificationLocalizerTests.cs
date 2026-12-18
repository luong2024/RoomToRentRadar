using System.Text.RegularExpressions;
using System.Xml.Linq;
using RoomToRentRadar.Application.UseCases.Reports;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Requests.Reports;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadarUnitTests.Application.Admin;

namespace RoomToRentRadarUnitTests.Application.Reports;

[TestFixture]
public class ReportNotificationLocalizerTests
{
    private static readonly DateTime Now = new(2026, 12, 16, 10, 0, 0, DateTimeKind.Utc);
    private static readonly Regex PlaceholderRegex = new(@"\{\d+\}", RegexOptions.Compiled);

    private static readonly string[] Us20NotificationKeys =
    [
        "ListingSuspended_Title",
        "ListingSuspended_Body",
        "ReportResolved_Reporter_Title",
        "ReportResolved_Reporter_Dismissed_Body",
        "ReportResolved_Reporter_ActionTaken_Body",
        "ReportResolved_LandlordFix_Title",
        "ReportResolved_LandlordFix_Body",
        "ReportResolved_Reporter_User_Dismissed_Body",
        "ReportResolved_Reporter_User_ActionTaken_Body",
        "ReportResolved_UserWarning_Title",
        "ReportResolved_UserWarning_Body",
        "ReportResolved_UserLocked_Title",
        "ReportResolved_UserLocked_Body"
    ];

    [Test]
    public void NotificationTextsResx_Us20ReportAndSuspendKeys_ExistNonEmptyWithMatchingFormatPlaceholdersInEnAndVi()
    {
        var enDoc = LoadApplicationResourceXml("NotificationTexts.resx");
        var viDoc = LoadApplicationResourceXml("NotificationTexts.vi.resx");

        Assert.Multiple(() =>
        {
            foreach (var key in Us20NotificationKeys)
            {
                var enValue = GetResxValue(enDoc, key);
                var viValue = GetResxValue(viDoc, key);

                Assert.That(enValue, Is.Not.Null.And.Not.Empty, $"Missing EN key '{key}'.");
                Assert.That(viValue, Is.Not.Null.And.Not.Empty, $"Missing VI key '{key}'.");
                Assert.That(viValue, Is.Not.EqualTo(enValue), $"VI key '{key}' should be localized rather than identical to EN.");

                var enPlaceholders = ExtractPlaceholders(enValue!);
                var viPlaceholders = ExtractPlaceholders(viValue!);
                Assert.That(viPlaceholders, Is.EquivalentTo(enPlaceholders), $"Placeholder mismatch for key '{key}'.");
            }
        });
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("fr")]
    [TestCase("EN")]
    [TestCase("Vi")]
    public void UserPreferredLanguage_NullOrUnsupportedLanguage_RejectedByDomainInvariant(string? unsupportedLanguage)
    {
        Assert.Throws<DomainValidationException>(() =>
            AdminModerationTestData.Landlord(preferredLanguage: unsupportedLanguage!));
    }

    [TestCase("en", ReportResolution.Dismissed, null, "Report reviewed", "dismissed", null, null, null)]
    [TestCase("vi", ReportResolution.Dismissed, null, "Báo cáo đã được xử lý", "bác bỏ", null, null, null)]
    [TestCase("en", ReportResolution.ActionTaken, ReportEnforcementAction.WarnUser, "Report reviewed", "action was taken", "Action required on your listing", "Please update rent.", NotificationType.ReportResolved)]
    [TestCase("vi", ReportResolution.ActionTaken, ReportEnforcementAction.WarnUser, "Báo cáo đã được xử lý", "biện pháp xử lý", "Cần kiểm tra lại tin đăng", "Please update rent.", NotificationType.ReportResolved)]
    [TestCase("en", ReportResolution.ActionTaken, ReportEnforcementAction.SuspendListing, "Report reviewed", "action was taken", "Listing suspended", "Confirmed deposit scam.", NotificationType.ListingSuspended)]
    [TestCase("vi", ReportResolution.ActionTaken, ReportEnforcementAction.SuspendListing, "Báo cáo đã được xử lý", "biện pháp xử lý", "Tin đăng bị tạm ngưng", "Confirmed deposit scam.", NotificationType.ListingSuspended)]
    public async Task ResolveReport_ListingReportLocalizationMatrix_FormatsExpectedTitleBodyAndTargetMetadata(
        string language,
        ReportResolution resolution,
        ReportEnforcementAction? action,
        string expectedReporterTitle,
        string expectedReporterBodyFragment,
        string? expectedLandlordTitle,
        string? expectedLandlordBodyFragment,
        NotificationType? expectedLandlordType)
    {
        var captured = new List<Notification>();
        var useCase = CreateUseCase(
            reporterLanguage: language,
            subjectLanguage: language,
            targetType: ReportTargetType.Listing,
            capturedNotifications: captured);

        var note = action == ReportEnforcementAction.SuspendListing
            ? "Confirmed deposit scam."
            : action == ReportEnforcementAction.WarnUser
                ? "Please update rent."
                : null;

        await useCase.ExecuteAsync(new ResolveReportCommand(
            "admin-1",
            "rpt-loc-1",
            "\"1\"",
            new ResolveReportRequest(resolution, action, note)));

        var reporterNotif = captured.Single(n => n.UserId == "student-1");
        var landlordNotif = captured.SingleOrDefault(n => n.UserId == "landlord-1");

        Assert.Multiple(() =>
        {
            Assert.That(reporterNotif.Type, Is.EqualTo(NotificationType.ReportResolved));
            Assert.That(reporterNotif.TargetType, Is.EqualTo(NotificationTargetType.Report));
            Assert.That(reporterNotif.TargetId, Is.EqualTo("rpt-loc-1"));
            Assert.That(reporterNotif.Title, Is.EqualTo(expectedReporterTitle));
            Assert.That(reporterNotif.Body, Does.Contain("Phong tro gan ICTU"));
            Assert.That(reporterNotif.Body, Does.Contain(expectedReporterBodyFragment));

            if (expectedLandlordType is null)
            {
                Assert.That(landlordNotif, Is.Null);
            }
            else
            {
                Assert.That(landlordNotif, Is.Not.Null);
                Assert.That(landlordNotif!.Type, Is.EqualTo(expectedLandlordType.Value));
                Assert.That(landlordNotif.TargetType, Is.EqualTo(NotificationTargetType.Room));
                Assert.That(landlordNotif.TargetId, Is.EqualTo("room-1"));
                Assert.That(landlordNotif.Title, Is.EqualTo(expectedLandlordTitle));
                Assert.That(landlordNotif.Body, Does.Contain("Phong tro gan ICTU"));
                Assert.That(landlordNotif.Body, Does.Contain(expectedLandlordBodyFragment!));
            }
        });
    }

    [TestCase("en", ReportResolution.Dismissed, null, "Report reviewed", "dismissed", null, null)]
    [TestCase("vi", ReportResolution.Dismissed, null, "Báo cáo đã được xử lý", "bác bỏ", null, null)]
    [TestCase("en", ReportResolution.ActionTaken, ReportEnforcementAction.WarnUser, "Report reviewed", "action was taken", "Account moderation notice", "Keep chat civil.")]
    [TestCase("vi", ReportResolution.ActionTaken, ReportEnforcementAction.WarnUser, "Báo cáo đã được xử lý", "biện pháp xử lý", "Thông báo kiểm duyệt tài khoản", "Keep chat civil.")]
    [TestCase("en", ReportResolution.ActionTaken, ReportEnforcementAction.LockUser, "Report reviewed", "action was taken", "Account locked", "Confirmed scam account.")]
    [TestCase("vi", ReportResolution.ActionTaken, ReportEnforcementAction.LockUser, "Báo cáo đã được xử lý", "biện pháp xử lý", "Tài khoản đã bị khóa", "Confirmed scam account.")]
    public async Task ResolveReport_UserReportLocalizationMatrix_FormatsExpectedTitleBodyAndTargetMetadata(
        string language,
        ReportResolution resolution,
        ReportEnforcementAction? action,
        string expectedReporterTitle,
        string expectedReporterBodyFragment,
        string? expectedTargetTitle,
        string? expectedTargetBodyFragment)
    {
        var captured = new List<Notification>();
        var useCase = CreateUseCase(
            reporterLanguage: language,
            subjectLanguage: language,
            targetType: ReportTargetType.User,
            capturedNotifications: captured);

        var note = action == ReportEnforcementAction.LockUser
            ? "Confirmed scam account."
            : action == ReportEnforcementAction.WarnUser
                ? "Keep chat civil."
                : null;

        await useCase.ExecuteAsync(new ResolveReportCommand(
            "admin-1",
            "rpt-loc-1",
            "\"1\"",
            new ResolveReportRequest(resolution, action, note)));

        var reporterNotif = captured.Single(n => n.UserId == "student-1");
        var targetNotif = captured.SingleOrDefault(n => n.UserId == "landlord-1");

        Assert.Multiple(() =>
        {
            Assert.That(reporterNotif.Type, Is.EqualTo(NotificationType.ReportResolved));
            Assert.That(reporterNotif.TargetType, Is.EqualTo(NotificationTargetType.Report));
            Assert.That(reporterNotif.TargetId, Is.EqualTo("rpt-loc-1"));
            Assert.That(reporterNotif.Title, Is.EqualTo(expectedReporterTitle));
            Assert.That(reporterNotif.Body, Does.Contain("Nguyen Van Chu"));
            Assert.That(reporterNotif.Body, Does.Contain(expectedReporterBodyFragment));

            if (expectedTargetTitle is null)
            {
                Assert.That(targetNotif, Is.Null);
            }
            else
            {
                Assert.That(targetNotif, Is.Not.Null);
                Assert.That(targetNotif!.Type, Is.EqualTo(NotificationType.ReportResolved));
                Assert.That(targetNotif.TargetType, Is.Null);
                Assert.That(targetNotif.TargetId, Is.Null);
                Assert.That(targetNotif.Title, Is.EqualTo(expectedTargetTitle));
                Assert.That(targetNotif.Body, Does.Contain(expectedTargetBodyFragment!));
            }
        });
    }

    [TestCase("en", "vi", ReportTargetType.Listing, ReportEnforcementAction.SuspendListing, "Report reviewed", "Tin đăng bị tạm ngưng")]
    [TestCase("vi", "en", ReportTargetType.Listing, ReportEnforcementAction.WarnUser, "Báo cáo đã được xử lý", "Action required on your listing")]
    [TestCase("en", "vi", ReportTargetType.User, ReportEnforcementAction.LockUser, "Report reviewed", "Tài khoản đã bị khóa")]
    [TestCase("vi", "en", ReportTargetType.User, ReportEnforcementAction.WarnUser, "Báo cáo đã được xử lý", "Account moderation notice")]
    public async Task ResolveReport_CrossLanguageReporterAndSubject_LocalizesEachRecipientIndependently(
        string reporterLanguage,
        string subjectLanguage,
        ReportTargetType targetType,
        ReportEnforcementAction action,
        string expectedReporterTitle,
        string expectedSubjectTitle)
    {
        var captured = new List<Notification>();
        var useCase = CreateUseCase(reporterLanguage, subjectLanguage, targetType, captured);

        await useCase.ExecuteAsync(new ResolveReportCommand(
            "admin-1",
            "rpt-loc-1",
            "\"1\"",
            new ResolveReportRequest(ReportResolution.ActionTaken, action, "Confirmed violation details.")));

        var reporterNotif = captured.Single(n => n.UserId == "student-1");
        var subjectNotif = captured.Single(n => n.UserId == "landlord-1");

        Assert.Multiple(() =>
        {
            Assert.That(reporterNotif.Title, Is.EqualTo(expectedReporterTitle));
            Assert.That(subjectNotif.Title, Is.EqualTo(expectedSubjectTitle));
        });
    }

    private static ResolveReportUseCase CreateUseCase(
        string reporterLanguage,
        string subjectLanguage,
        ReportTargetType targetType,
        List<Notification> capturedNotifications)
    {
        var reports = Substitute.For<IListingReportRepository>();
        var rooms = Substitute.For<IRoomRepository>();
        var users = Substitute.For<IUserRepository>();
        var unitOfWork = new InlineUnitOfWork();
        var audit = Substitute.For<IAuditLogRepository>();
        var notifications = Substitute.For<INotificationRepository>();
        var devices = Substitute.For<IDeviceRegistrationRepository>();
        var push = Substitute.For<IPushNotificationPort>();
        var clock = Substitute.For<IClock>();

        clock.UtcNow.Returns(Now);
        var report = targetType == ReportTargetType.Listing
            ? ListingReport.CreateForListing("rpt-loc-1", "room-1", "student-1", ReportReason.Scam, "Evidence", Now.AddHours(-1))
            : ListingReport.CreateForUser("rpt-loc-1", "landlord-1", "student-1", ReportReason.Harassment, "Evidence", Now.AddHours(-1));

        reports.GetByIdAsync("rpt-loc-1", Arg.Any<CancellationToken>()).Returns(report);
        rooms.GetByIdAsync("room-1", Arg.Any<CancellationToken>())
            .Returns(AdminModerationTestData.NewRoom(id: "room-1", landlordId: "landlord-1", status: ListingStatus.Available));
        users.GetByIdAsync("student-1", Arg.Any<CancellationToken>())
            .Returns(AdminModerationTestData.Landlord(id: "student-1", preferredLanguage: reporterLanguage, role: UserRole.Student));
        users.GetByIdAsync("landlord-1", Arg.Any<CancellationToken>())
            .Returns(AdminModerationTestData.Landlord(id: "landlord-1", preferredLanguage: subjectLanguage, role: UserRole.Landlord));
        devices.ListByUserIdAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Array.Empty<DeviceRegistration>());
        notifications.AddAsync(Arg.Do<Notification>(capturedNotifications.Add), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);

        return new ResolveReportUseCase(reports, rooms, users, unitOfWork, audit, notifications, devices, push, clock);
    }

    private static XDocument LoadApplicationResourceXml(string fileName)
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "RoomToRentRadar.Application", "Resources", fileName);
            if (File.Exists(candidate))
            {
                return XDocument.Load(candidate);
            }

            dir = dir.Parent;
        }

        throw new FileNotFoundException($"Could not locate RoomToRentRadar.Application/Resources/{fileName}.");
    }

    private static string? GetResxValue(XDocument doc, string key) =>
        doc.Descendants("data")
            .FirstOrDefault(d => string.Equals((string?)d.Attribute("name"), key, StringComparison.Ordinal))
            ?.Element("value")
            ?.Value
            ?.Trim();

    private static string[] ExtractPlaceholders(string template) =>
        PlaceholderRegex.Matches(template)
            .Select(m => m.Value)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(v => v, StringComparer.Ordinal)
            .ToArray();
}
