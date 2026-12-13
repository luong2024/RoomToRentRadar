using System.Globalization;
using System.Net;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.PageModels.Base;
using RoomToRentRadar.Ports.Contracts.Requests.Admin;
using RoomToRentRadar.Ports.Contracts.Responses.Admin;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Device.Core;
using RoomToRentRadar.Services.Navigation.Core;

namespace RoomToRentRadarUnitTests.PageModels;

/// <summary>
/// US19 / T19.2 & T19.3 — Unit tests for <see cref="AdminUserDetailPageModel"/> (UC-40, UC-45, BR-ADM-01..04, US15).
/// </summary>
[TestFixture]
public class AdminUserDetailPageModelTests
{
    private static readonly DateTime FixedNowUtc = new(2026, 12, 8, 9, 0, 0, DateTimeKind.Utc);

    private IAdminGateway _adminGateway = null!;
    private INavigationService _navigation = null!;
    private IDeviceActions _deviceActions = null!;
    private AdminUserDetailPageModel _sut = null!;

    [SetUp]
    public void SetUp()
    {
        LocalizedStrings.Instance.SetCulture(new CultureInfo("en-US"));

        _adminGateway = Substitute.For<IAdminGateway>();
        _navigation = Substitute.For<INavigationService>();
        _deviceActions = Substitute.For<IDeviceActions>();

        _sut = new AdminUserDetailPageModel(_adminGateway, _navigation, _deviceActions);
    }

    [Test]
    public async Task InitializeAsync_BlankUserId_SetsEmptyStateWithoutCallingGateway()
    {
        await _sut.InitializeAsync("   ");

        Assert.That(_sut.State, Is.EqualTo(ViewState.Empty));
        await _adminGateway.DidNotReceive().GetAdminUserAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task InitializeAsync_AdminAccount_HidesLockControlsAndMarksProtected()
    {
        _adminGateway.GetAdminUserAsync("admin-1", Arg.Any<CancellationToken>())
            .Returns(SampleDetail("admin-1", UserRole.Admin, version: 1));

        await _sut.InitializeAsync("admin-1");

        Assert.Multiple(() =>
        {
            Assert.That(_sut.State, Is.EqualTo(ViewState.Content));
            Assert.That(_sut.IsAdminAccount, Is.True);
            Assert.That(_sut.CanLockAccount, Is.False);
            Assert.That(_sut.CanUnlockAccount, Is.False);
        });
    }

    [Test]
    public async Task LockAccountCommand_ValidatesReasonAndLocksWithExpectedVersion()
    {
        _adminGateway.GetAdminUserAsync("u-1", Arg.Any<CancellationToken>())
            .Returns(SampleDetail("u-1", UserRole.Student, version: 2));
        _adminGateway.LockUserAsync("u-1", Arg.Any<ReasonRequest>(), 2, Arg.Any<CancellationToken>())
            .Returns(SampleDetail("u-1", UserRole.Student, version: 3, isLocked: true, isLockedByAdmin: true, adminLockReason: "Abuse"));

        await _sut.InitializeAsync("u-1");

        // Blank reason blocked
        _sut.LockReason = "";
        await _sut.LockAccountCommand.ExecuteAsync(null);
        Assert.That(_sut.HasLockReasonError, Is.True);
        await _adminGateway.DidNotReceive().LockUserAsync(Arg.Any<string>(), Arg.Any<ReasonRequest>(), Arg.Any<long>(), Arg.Any<CancellationToken>());

        // Valid reason succeeds
        _sut.LockReason = "  Abuse  ";
        await _sut.LockAccountCommand.ExecuteAsync(null);

        await _adminGateway.Received(1).LockUserAsync(
            "u-1",
            Arg.Is<ReasonRequest>(r => r.Reason == "Abuse"),
            2,
            Arg.Any<CancellationToken>());
        Assert.Multiple(() =>
        {
            Assert.That(_sut.IsLocked, Is.True);
            Assert.That(_sut.CanLockAccount, Is.False);
            Assert.That(_sut.CanUnlockAccount, Is.True);
            Assert.That(_sut.AdminLockReason, Is.EqualTo("Abuse"));
            Assert.That(_sut.IsFeedbackError, Is.False);
        });
    }

    [Test]
    public async Task UnlockAccountCommand_OnConcurrencyError_ShowsLocalizedErrorAndRefreshesDetail()
    {
        _adminGateway.GetAdminUserAsync("u-1", Arg.Any<CancellationToken>())
            .Returns(SampleDetail("u-1", UserRole.Student, version: 3, isLocked: true, isLockedByAdmin: true, adminLockReason: "Abuse"));
        _adminGateway.UnlockUserAsync("u-1", 3, Arg.Any<CancellationToken>())
            .Returns<AdminUserDetailDto>(_ => throw new ApiException("Stale", HttpStatusCode.PreconditionFailed, "ETAG_MISMATCH"));

        await _sut.InitializeAsync("u-1");
        await _sut.UnlockAccountCommand.ExecuteAsync(null);

        await _adminGateway.Received(2).GetAdminUserAsync("u-1", Arg.Any<CancellationToken>());
        Assert.Multiple(() =>
        {
            Assert.That(_sut.HasFeedback, Is.True);
            Assert.That(_sut.IsFeedbackError, Is.True);
        });
    }

    [Test]
    public async Task PendingLandlord_ApproveFromDetail_UpdatesVerificationStatus()
    {
        _adminGateway.GetAdminUserAsync("ll-1", Arg.Any<CancellationToken>())
            .Returns(SampleDetail("ll-1", UserRole.Landlord, version: 1, isVerified: false, verificationStatus: LandlordVerificationStatus.Pending));
        _adminGateway.ApproveLandlordAdminAsync("ll-1", 1, Arg.Any<CancellationToken>())
            .Returns(SampleDetail("ll-1", UserRole.Landlord, version: 2, isVerified: true, verificationStatus: LandlordVerificationStatus.Approved));

        await _sut.InitializeAsync("ll-1");
        Assert.That(_sut.CanVerifyLandlord, Is.True);

        await _sut.ApproveLandlordCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.CanVerifyLandlord, Is.False);
            Assert.That(_sut.VerificationStatusLabel, Is.EqualTo("Verified"));
            Assert.That(_sut.IsFeedbackError, Is.False);
        });
    }

    [Test]
    public async Task AutoLockoutAndAuthProvider_FormatsTimeAndLocalizesOnCultureSwitch()
    {
        var futureLockoutUtc = DateTime.UtcNow.AddMinutes(15);
        _adminGateway.GetAdminUserAsync("u-lockout", Arg.Any<CancellationToken>())
            .Returns(SampleDetail("u-lockout", UserRole.Student, version: 1, isLocked: true, lockoutEndUtc: futureLockoutUtc));

        await _sut.InitializeAsync("u-lockout");

        Assert.Multiple(() =>
        {
            Assert.That(_sut.AuthProviderLabel, Is.EqualTo("Email & password"));
            Assert.That(_sut.HasAutoLockoutText, Is.True);
            Assert.That(_sut.AutoLockoutText, Does.Match(@"\d{2}:\d{2}"));
        });

        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));
        Assert.Multiple(() =>
        {
            Assert.That(_sut.AuthProviderLabel, Is.EqualTo("Email & mật khẩu"));
            Assert.That(_sut.AutoLockoutText, Does.Contain("Tạm khóa tự động đến"));
            Assert.That(_sut.AutoLockoutText, Does.Match(@"\d{2}:\d{2}"));
        });
    }

    [Test]
    public async Task SessionRoleChanged_ToNonAdmin_ClearsAllUserPiiAndFormState()
    {
        var session = Substitute.For<IAppSession>();
        session.CurrentRole.Returns("Admin");
        var sut = new AdminUserDetailPageModel(_adminGateway, _navigation, _deviceActions, session);

        _adminGateway.GetAdminUserAsync("u-1", Arg.Any<CancellationToken>())
            .Returns(SampleDetail("u-1", UserRole.Student, version: 1));

        await sut.InitializeAsync("u-1");
        sut.LockReason = "Policy violation";

        session.CurrentRole.Returns("Student");
        session.RoleChanged += Raise.Event();

        Assert.Multiple(() =>
        {
            Assert.That(sut.FullName, Is.Empty);
            Assert.That(sut.Email, Is.Empty);
            Assert.That(sut.PhoneNumber, Is.Empty);
            Assert.That(sut.StudentCode, Is.Empty);
            Assert.That(sut.LockReason, Is.Empty);
            Assert.That(sut.HasContent, Is.False);
            Assert.That(sut.State, Is.EqualTo(ViewState.Empty));
        });
    }

    [Test]
    public async Task SessionEnded_ClearsAllUserPiiAndFormState()
    {
        var session = Substitute.For<IAppSession>();
        session.CurrentRole.Returns("Admin");
        var sut = new AdminUserDetailPageModel(_adminGateway, _navigation, _deviceActions, session);

        _adminGateway.GetAdminUserAsync("ll-1", Arg.Any<CancellationToken>())
            .Returns(SampleDetail("ll-1", UserRole.Landlord, version: 2, isVerified: false, verificationStatus: LandlordVerificationStatus.Pending));

        await sut.InitializeAsync("ll-1");
        sut.ToggleRejectFormCommand.Execute(null);
        sut.RejectReason = "Missing info";

        session.SessionEnded += Raise.Event();

        Assert.Multiple(() =>
        {
            Assert.That(sut.FullName, Is.Empty);
            Assert.That(sut.Initials, Is.Empty);
            Assert.That(sut.Email, Is.Empty);
            Assert.That(sut.FormattedPhoneNumber, Is.Empty);
            Assert.That(sut.IsRejectFormVisible, Is.False);
            Assert.That(sut.RejectReason, Is.Empty);
            Assert.That(sut.HasContent, Is.False);
            Assert.That(sut.State, Is.EqualTo(ViewState.Empty));
        });
    }

    [Test]
    public async Task InitializeAsync_ComputesInitialsAndFormattedPhoneNumber()
    {
        _adminGateway.GetAdminUserAsync("ll-1", Arg.Any<CancellationToken>())
            .Returns(SampleDetail("ll-1", UserRole.Landlord, version: 1, isVerified: false, verificationStatus: LandlordVerificationStatus.Pending));

        await _sut.InitializeAsync("ll-1");

        Assert.Multiple(() =>
        {
            Assert.That(_sut.Initials, Is.EqualTo("NB"));
            Assert.That(_sut.FormattedPhoneNumber, Is.EqualTo("0912 345 678"));
        });
    }

    private static AdminUserDetailDto SampleDetail(
        string id,
        UserRole role,
        int version,
        bool isVerified = true,
        LandlordVerificationStatus? verificationStatus = null,
        bool isLocked = false,
        bool isLockedByAdmin = false,
        string? adminLockReason = null,
        DateTime? lockoutEndUtc = null) => new(
        id,
        "user@example.com",
        "Nguyen Van B",
        role,
        AuthProvider.Local,
        "0912345678",
        role == UserRole.Student ? "DTC220001" : null,
        isVerified,
        verificationStatus,
        null,
        isLocked,
        isLockedByAdmin,
        adminLockReason,
        isLockedByAdmin ? FixedNowUtc : null,
        lockoutEndUtc,
        lockoutEndUtc.HasValue ? 5 : 0,
        "en",
        FixedNowUtc,
        FixedNowUtc,
        version);
}
