using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadarUnitTests.Domain;

/// <summary>
/// T19.1 (BR-ADM-01..03): Domain invariants for Landlord approval/rejection and Admin account lock/unlock.
/// </summary>
[TestFixture]
public class UserAdminManagementTests
{
    private static readonly DateTime FixedNow = new(2026, 12, 8, 9, 0, 0, DateTimeKind.Utc);

    [Test]
    public void RegisterLocal_Landlord_StartsWithPendingVerificationStatus()
    {
        var landlord = CreatePendingLandlord();

        Assert.Multiple(() =>
        {
            Assert.That(landlord.IsVerified, Is.False);
            Assert.That(landlord.LandlordVerificationStatus, Is.EqualTo(LandlordVerificationStatus.Pending));
            Assert.That(landlord.LandlordRejectionReason, Is.Null);
        });
    }

    [Test]
    public void ApproveLandlord_PendingLandlord_SetsApprovedAndIsVerified()
    {
        var landlord = CreatePendingLandlord();

        landlord.ApproveLandlord(FixedNow.AddMinutes(5));

        Assert.Multiple(() =>
        {
            Assert.That(landlord.IsVerified, Is.True);
            Assert.That(landlord.LandlordVerificationStatus, Is.EqualTo(LandlordVerificationStatus.Approved));
            Assert.That(landlord.LandlordRejectionReason, Is.Null);
            Assert.That(landlord.UpdatedAtUtc, Is.EqualTo(FixedNow.AddMinutes(5)));
        });
    }

    [Test]
    public void ApproveLandlord_AlreadyApprovedOrRejected_ThrowsInvalidStateTransition()
    {
        var approved = CreatePendingLandlord();
        approved.ApproveLandlord(FixedNow.AddMinutes(1));

        var rejected = CreatePendingLandlord();
        rejected.RejectLandlord("Invalid phone number", FixedNow.AddMinutes(1));

        Assert.Throws<InvalidStateTransitionException>(() => approved.ApproveLandlord(FixedNow.AddMinutes(2)));
        Assert.Throws<InvalidStateTransitionException>(() => rejected.ApproveLandlord(FixedNow.AddMinutes(2)));
    }

    // UC-40 E1, BR-ADM-01: non-landlord accounts cannot be approved as landlords.
    [Test]
    public void ApproveLandlord_NonLandlord_ThrowsDomainValidation()
    {
        var student = CreateStudent();

        Assert.Throws<DomainValidationException>(() => student.ApproveLandlord(FixedNow));
    }

    [Test]
    public void RejectLandlord_PendingLandlord_SetsRejectedWithTrimmedReason()
    {
        var landlord = CreatePendingLandlord();

        landlord.RejectLandlord("  Could not reach landlord by phone  ", FixedNow.AddMinutes(10));

        Assert.Multiple(() =>
        {
            Assert.That(landlord.IsVerified, Is.False);
            Assert.That(landlord.LandlordVerificationStatus, Is.EqualTo(LandlordVerificationStatus.Rejected));
            Assert.That(landlord.LandlordRejectionReason, Is.EqualTo("Could not reach landlord by phone"));
            Assert.That(landlord.UpdatedAtUtc, Is.EqualTo(FixedNow.AddMinutes(10)));
        });
    }

    [Test]
    public void RejectLandlord_NonLandlord_ThrowsDomainValidation()
    {
        var student = CreateStudent();

        Assert.Throws<DomainValidationException>(() => student.RejectLandlord("Not a landlord", FixedNow));
    }

    [Test]
    public void RejectLandlord_BlankOrTooLongReason_ThrowsDomainValidation()
    {
        var landlord = CreatePendingLandlord();

        Assert.Throws<DomainValidationException>(() => landlord.RejectLandlord("   ", FixedNow));
        Assert.Throws<DomainValidationException>(() => landlord.RejectLandlord(new string('x', 501), FixedNow));
    }

    [Test]
    public void RejectLandlord_AlreadyProcessed_ThrowsInvalidStateTransition()
    {
        var landlord = CreatePendingLandlord();
        landlord.RejectLandlord("Fake listing info", FixedNow.AddMinutes(1));

        Assert.Throws<InvalidStateTransitionException>(() => landlord.RejectLandlord("Again", FixedNow.AddMinutes(2)));
    }

    [Test]
    public void LockByAdmin_ValidNonAdmin_LocksAccountAndRevokesAllRefreshTokens()
    {
        var student = CreateStudent();
        student.IssueRefreshToken("hash-1", "jti-1", FixedNow, TimeSpan.FromDays(7));
        student.IssueRefreshToken("hash-2", "jti-2", FixedNow, TimeSpan.FromDays(7));

        var lockTime = FixedNow.AddMinutes(15);
        student.LockByAdmin("admin-1", "  Repeated scam reports  ", lockTime);

        Assert.Multiple(() =>
        {
            Assert.That(student.IsLockedByAdmin, Is.True);
            Assert.That(student.AdminLockReason, Is.EqualTo("Repeated scam reports"));
            Assert.That(student.AdminLockedAtUtc, Is.EqualTo(lockTime));
            Assert.That(student.IsLockedOut(lockTime.AddYears(1)), Is.True);
            Assert.That(student.RefreshTokens.All(t => t.IsRevoked), Is.True);
        });

        var ex = Assert.Throws<AccountLockedException>(() => student.EnsureNotLockedOut(lockTime.AddHours(1)));
        Assert.Multiple(() =>
        {
            Assert.That(ex!.IsLockedByAdmin, Is.True);
            Assert.That(ex.LockoutEndUtc, Is.Null);
            Assert.That(ex.LockReason, Is.EqualTo("Repeated scam reports"));
        });
    }

    [Test]
    public void LockByAdmin_SelfOrAnotherAdmin_ThrowsForbiddenRole()
    {
        var admin = CreateAdmin("admin-1");
        var otherAdmin = CreateAdmin("admin-2");

        Assert.Throws<ForbiddenRoleException>(() => admin.LockByAdmin("admin-1", "Self lock", FixedNow));
        Assert.Throws<ForbiddenRoleException>(() => otherAdmin.LockByAdmin("admin-1", "Lock peer", FixedNow));
    }

    [Test]
    public void LockByAdmin_AlreadyLocked_ThrowsInvalidStateTransition()
    {
        var student = CreateStudent();
        student.LockByAdmin("admin-1", "First lock", FixedNow);

        Assert.Throws<InvalidStateTransitionException>(() => student.LockByAdmin("admin-1", "Second lock", FixedNow.AddMinutes(1)));
    }

    // BR-ADM-02: lock reason is required and trimmed to 1-500 characters.
    [Test]
    public void LockByAdmin_BlankOrTooLongReason_ThrowsDomainValidation()
    {
        var student = CreateStudent();

        Assert.Throws<DomainValidationException>(() => student.LockByAdmin("admin-1", "   ", FixedNow));
        Assert.Throws<DomainValidationException>(() => student.LockByAdmin("admin-1", new string('a', 501), FixedNow));
    }

    [Test]
    public void UnlockByAdmin_AdminLockedOrAutoLocked_ClearsBothAndResetsFailedAttempts()
    {
        var student = CreateStudent();
        for (var i = 0; i < User.MaxFailedLoginAttempts; i++)
        {
            student.RecordLoginFailure(FixedNow);
        }

        student.LockByAdmin("admin-1", "Manual hold", FixedNow.AddMinutes(1));
        Assert.That(student.IsLockedOut(FixedNow.AddMinutes(2)), Is.True);

        student.UnlockByAdmin(FixedNow.AddMinutes(3));

        Assert.Multiple(() =>
        {
            Assert.That(student.IsLockedByAdmin, Is.False);
            Assert.That(student.AdminLockReason, Is.Null);
            Assert.That(student.AdminLockedAtUtc, Is.Null);
            Assert.That(student.FailedLoginCount, Is.Zero);
            Assert.That(student.LockoutEndUtc, Is.Null);
            Assert.That(student.IsLockedOut(FixedNow.AddMinutes(3)), Is.False);
        });
    }

    // BR-ADM-03: unlocking a purely auto-locked (BR-AUTH-05) account clears LockoutEndUtc and FailedLoginCount.
    [Test]
    public void UnlockByAdmin_AutoLockedOnly_ClearsLockoutAndResetsFailedAttempts()
    {
        var student = CreateStudent();
        for (var i = 0; i < User.MaxFailedLoginAttempts; i++)
        {
            student.RecordLoginFailure(FixedNow);
        }

        Assert.That(student.IsLockedByAdmin, Is.False);
        Assert.That(student.IsLockedOut(FixedNow.AddMinutes(1)), Is.True);

        student.UnlockByAdmin(FixedNow.AddMinutes(2));

        Assert.Multiple(() =>
        {
            Assert.That(student.IsLockedByAdmin, Is.False);
            Assert.That(student.FailedLoginCount, Is.Zero);
            Assert.That(student.LockoutEndUtc, Is.Null);
            Assert.That(student.IsLockedOut(FixedNow.AddMinutes(2)), Is.False);
        });
    }

    [Test]
    public void UnlockByAdmin_NotLocked_ThrowsInvalidStateTransition()
    {
        var student = CreateStudent();

        Assert.Throws<InvalidStateTransitionException>(() => student.UnlockByAdmin(FixedNow));
    }

    private static User CreatePendingLandlord() =>
        User.RegisterLocal(
            email: "landlord@example.com",
            passwordHash: "hashed-pw",
            fullName: "Nguyen Van Chu",
            role: UserRole.Landlord,
            phoneNumber: "0912345678",
            studentCode: null,
            utcNow: FixedNow);

    private static User CreateStudent() =>
        User.RegisterLocal(
            email: "student@ictu.edu.vn",
            passwordHash: "hashed-pw",
            fullName: "Tran Thi Sinh Vien",
            role: UserRole.Student,
            phoneNumber: null,
            studentCode: "DTC22001",
            utcNow: FixedNow);

    private static User CreateAdmin(string id) =>
        User.Reconstitute(
            id: id,
            email: $"{id}@ictu.edu.vn",
            fullName: "Admin User",
            passwordHash: "hashed-pw",
            role: UserRole.Admin,
            authProvider: AuthProvider.Local,
            ssoSubjectId: null,
            phoneNumber: null,
            studentCode: null,
            isVerified: true,
            failedLoginCount: 0,
            lockoutEndUtc: null,
            createdAtUtc: FixedNow,
            updatedAtUtc: FixedNow);
}
