using NUnit.Framework;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadarUnitTests.Domain;

[TestFixture]
public sealed class EmailVerificationCodeTests
{
    private static readonly DateTime Now = new(2026, 12, 9, 10, 0, 0, DateTimeKind.Utc);

    [Test]
    public void Create_ValidInputs_SetsDefaultExpiryAndVersion()
    {
        var code = EmailVerificationCode.Create("user-1", "HASH123", Now);

        Assert.That(code.Id, Is.Not.Empty);
        Assert.That(code.UserId, Is.EqualTo("user-1"));
        Assert.That(code.CodeHash, Is.EqualTo("HASH123"));
        Assert.That(code.AttemptCount, Is.EqualTo(0));
        Assert.That(code.ExpiresAtUtc, Is.EqualTo(Now.AddMinutes(EmailVerificationCode.DefaultExpiryMinutes)));
        Assert.That(code.Version, Is.EqualTo(1));
        Assert.That(code.IsActive(Now), Is.True);
        Assert.That(code.IsExpired(Now.AddMinutes(10)), Is.True);
    }

    [Test]
    public void Create_BlankUserIdOrHash_ThrowsDomainValidationException()
    {
        Assert.Throws<DomainValidationException>(() => EmailVerificationCode.Create(" ", "HASH", Now));
        Assert.Throws<DomainValidationException>(() => EmailVerificationCode.Create("user-1", " ", Now));
    }

    [Test]
    public void RecordFailedAttempt_FiveFailures_RevokesCodeOnFifthAttempt()
    {
        var code = EmailVerificationCode.Create("user-1", "HASH123", Now);

        for (var i = 1; i < EmailVerificationCode.MaxFailedAttempts; i++)
        {
            var revoked = code.RecordFailedAttempt(Now.AddSeconds(i));
            Assert.That(revoked, Is.False);
            Assert.That(code.AttemptCount, Is.EqualTo(i));
            Assert.That(code.IsRevoked, Is.False);
        }

        var fifthRevoked = code.RecordFailedAttempt(Now.AddSeconds(10));
        Assert.That(fifthRevoked, Is.True);
        Assert.That(code.AttemptCount, Is.EqualTo(EmailVerificationCode.MaxFailedAttempts));
        Assert.That(code.IsRevoked, Is.True);
        Assert.That(code.RevokedAtUtc, Is.EqualTo(Now.AddSeconds(10)));
    }

    [Test]
    public void MarkUsed_RevokedCode_ThrowsDomainValidationException()
    {
        var code = EmailVerificationCode.Create("user-1", "HASH123", Now);
        code.Revoke(Now.AddSeconds(5));

        Assert.Throws<DomainValidationException>(() => code.MarkUsed(Now.AddSeconds(6)));
    }

    [Test]
    public void GetRemainingCooldownSeconds_WithinAndAfterWindow_ReturnsExpectedSeconds()
    {
        var code = EmailVerificationCode.Create("user-1", "HASH123", Now);

        Assert.That(code.GetRemainingCooldownSeconds(Now.AddSeconds(15)), Is.EqualTo(45));
        Assert.That(code.GetRemainingCooldownSeconds(Now.AddSeconds(60)), Is.EqualTo(0));
        Assert.That(code.GetRemainingCooldownSeconds(Now.AddSeconds(90)), Is.EqualTo(0));
    }

    [Test]
    public void UserRegisterLocal_StartsUnverifiedEmail_AndMarkEmailVerifiedDoesNotAlterLandlordApproval()
    {
        var landlord = User.RegisterLocal(
            email: "landlord@example.com",
            passwordHash: "hashed-password",
            fullName: "Nguyen Van A",
            role: UserRole.Landlord,
            phoneNumber: "0912345678",
            studentCode: null,
            utcNow: Now);

        Assert.That(landlord.IsEmailVerified, Is.False);
        Assert.That(landlord.EmailVerifiedAtUtc, Is.Null);
        Assert.That(landlord.IsVerified, Is.False);

        var verifiedAt = Now.AddMinutes(2);
        landlord.MarkEmailVerified(verifiedAt);

        Assert.That(landlord.IsEmailVerified, Is.True);
        Assert.That(landlord.EmailVerifiedAtUtc, Is.EqualTo(verifiedAt));
        // BR-AUTH-09: verifying email must never auto-approve landlord status.
        Assert.That(landlord.IsVerified, Is.False);
        Assert.That(landlord.LandlordVerificationStatus, Is.EqualTo(LandlordVerificationStatus.Pending));
    }

    [Test]
    public void UserRegisterGoogle_StartsWithEmailVerifiedTrue()
    {
        var googleUser = User.RegisterGoogle(
            email: "student@ictu.edu.vn",
            fullName: "Nguyen Van B",
            ssoSubjectId: "google-sub-1",
            role: UserRole.Student,
            phoneNumber: null,
            studentCode: null,
            isIctuHostedDomain: true,
            utcNow: Now);

        Assert.That(googleUser.IsEmailVerified, Is.True);
        Assert.That(googleUser.EmailVerifiedAtUtc, Is.EqualTo(Now));
    }
}
