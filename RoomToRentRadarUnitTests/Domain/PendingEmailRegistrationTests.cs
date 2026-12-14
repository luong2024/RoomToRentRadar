using NUnit.Framework;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadarUnitTests.Domain;

[TestFixture]
public sealed class PendingEmailRegistrationTests
{
    private static readonly DateTime Now = new(2026, 12, 9, 10, 0, 0, DateTimeKind.Utc);

    [Test]
    public void Create_ValidStudent_SetsDefaultsAndExpiry()
    {
        var pending = PendingEmailRegistration.Create(
            email: "Student@ictu.edu.vn",
            fullName: "Nguyen Van A",
            passwordHash: "hashed-pw",
            role: UserRole.Student,
            phoneNumber: null,
            studentCode: "dtc123",
            termsVersion: "1.0",
            termsAcceptedAtUtc: Now,
            codeHash: "OTP_HASH",
            utcNow: Now);

        Assert.Multiple(() =>
        {
            Assert.That(pending.Email.Value, Is.EqualTo("student@ictu.edu.vn"));
            Assert.That(pending.StudentCode, Is.EqualTo("DTC123"));
            Assert.That(pending.ExpiresAtUtc, Is.EqualTo(Now.AddMinutes(10)));
            Assert.That(pending.Version, Is.EqualTo(1));
            Assert.That(pending.IsActive(Now), Is.True);
            Assert.That(pending.IsExpired(Now.AddMinutes(10)), Is.True);
        });
    }

    [Test]
    public void Create_AdminRole_ThrowsForbiddenRoleException()
    {
        Assert.Throws<ForbiddenRoleException>(() => PendingEmailRegistration.Create(
            "admin@example.com", "Admin", "hash", UserRole.Admin, null, null, "1.0", Now, "OTP_HASH", Now));
    }

    [Test]
    public void RecordFailedAttempt_FiveFailures_RevokesPendingRegistration()
    {
        var pending = PendingEmailRegistration.Create(
            "st@ictu.edu.vn", "Student", "hash", UserRole.Student, null, null, "1.0", Now, "OTP_HASH", Now);

        for (var i = 1; i < PendingEmailRegistration.MaxFailedAttempts; i++)
        {
            Assert.That(pending.RecordFailedAttempt(Now.AddSeconds(i)), Is.False);
            Assert.That(pending.IsRevoked, Is.False);
        }

        Assert.That(pending.RecordFailedAttempt(Now.AddSeconds(10)), Is.True);
        Assert.That(pending.IsRevoked, Is.True);
        Assert.Throws<DomainValidationException>(() => pending.MarkCompleted(Now.AddSeconds(11)));
    }

    [Test]
    public void MaterializeUser_Landlord_PreservesTermsTimestampAndPendingLandlordStatus()
    {
        var pending = PendingEmailRegistration.Create(
            "ll@example.com", "Chu Tro", "hash", UserRole.Landlord, "0912345678", null, "1.0", Now, "OTP_HASH", Now);

        var verifiedAt = Now.AddMinutes(2);
        var user = pending.MaterializeUser(verifiedAt);

        Assert.Multiple(() =>
        {
            Assert.That(user.Email.Value, Is.EqualTo("ll@example.com"));
            Assert.That(user.Role, Is.EqualTo(UserRole.Landlord));
            Assert.That(user.IsVerified, Is.False);
            Assert.That(user.LandlordVerificationStatus, Is.EqualTo(LandlordVerificationStatus.Pending));
            Assert.That(user.TermsAcceptedAtUtc, Is.EqualTo(Now));
            Assert.That(user.EmailVerifiedAtUtc, Is.EqualTo(verifiedAt));
            Assert.That(user.Version, Is.EqualTo(1));
        });
    }
}
