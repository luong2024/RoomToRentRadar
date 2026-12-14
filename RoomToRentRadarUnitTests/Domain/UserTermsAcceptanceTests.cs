using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadarUnitTests.Domain;

[TestFixture]
public class UserTermsAcceptanceTests
{
    private static readonly DateTime Now = new(2026, 12, 7, 12, 0, 0, DateTimeKind.Utc);

    [Test]
    public void RegisterLocal_AcceptedCurrentTerms_RecordsServerTimestampAndVersion()
    {
        var user = User.RegisterLocal(
            email: "student@ictu.edu.vn",
            passwordHash: "hash",
            fullName: "Nguyen Van A",
            role: UserRole.Student,
            phoneNumber: null,
            studentCode: "DTC225180",
            utcNow: Now,
            acceptedTerms: true,
            termsVersion: User.CurrentTermsVersion);

        Assert.Multiple(() =>
        {
            Assert.That(user.TermsAcceptedAtUtc, Is.EqualTo(Now));
            Assert.That(user.TermsVersion, Is.EqualTo(User.CurrentTermsVersion));
        });
    }

    [Test]
    public void RegisterLocal_TermsNotAccepted_ThrowsDomainValidationException()
    {
        Assert.Throws<DomainValidationException>(() =>
            User.RegisterLocal(
                email: "student@ictu.edu.vn",
                passwordHash: "hash",
                fullName: "Nguyen Van A",
                role: UserRole.Student,
                phoneNumber: null,
                studentCode: null,
                utcNow: Now,
                acceptedTerms: false,
                termsVersion: User.CurrentTermsVersion));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    [TestCase("0.9")]
    [TestCase("2.0")]
    public void RegisterLocal_InvalidTermsVersion_ThrowsDomainValidationException(string? version)
    {
        Assert.Throws<DomainValidationException>(() =>
            User.RegisterLocal(
                email: "student@ictu.edu.vn",
                passwordHash: "hash",
                fullName: "Nguyen Van A",
                role: UserRole.Student,
                phoneNumber: null,
                studentCode: null,
                utcNow: Now,
                acceptedTerms: true,
                termsVersion: version));
    }

    [Test]
    public void RegisterGoogle_AcceptedCurrentTerms_RecordsServerTimestampAndVersion()
    {
        var user = User.RegisterGoogle(
            email: "student@gmail.com",
            fullName: "Nguyen Van B",
            ssoSubjectId: "sub-123",
            role: UserRole.Student,
            phoneNumber: null,
            studentCode: null,
            isIctuHostedDomain: false,
            utcNow: Now,
            acceptedTerms: true,
            termsVersion: User.CurrentTermsVersion);

        Assert.Multiple(() =>
        {
            Assert.That(user.TermsAcceptedAtUtc, Is.EqualTo(Now));
            Assert.That(user.TermsVersion, Is.EqualTo(User.CurrentTermsVersion));
        });
    }

    [Test]
    public void RegisterGoogle_TermsNotAccepted_ThrowsDomainValidationException()
    {
        Assert.Throws<DomainValidationException>(() =>
            User.RegisterGoogle(
                email: "student@gmail.com",
                fullName: "Nguyen Van B",
                ssoSubjectId: "sub-123",
                role: UserRole.Student,
                phoneNumber: null,
                studentCode: null,
                isIctuHostedDomain: false,
                utcNow: Now,
                acceptedTerms: false,
                termsVersion: User.CurrentTermsVersion));
    }

    [Test]
    public void Reconstitute_LegacyUserWithoutTerms_PreservesNullTermsFields()
    {
        var user = User.Reconstitute(
            id: "legacy-1",
            email: "legacy@ictu.edu.vn",
            fullName: "Legacy User",
            passwordHash: "hash",
            role: UserRole.Student,
            authProvider: AuthProvider.Local,
            ssoSubjectId: null,
            phoneNumber: null,
            studentCode: null,
            isVerified: true,
            failedLoginCount: 0,
            lockoutEndUtc: null,
            createdAtUtc: Now.AddDays(-30),
            updatedAtUtc: Now.AddDays(-30));

        Assert.Multiple(() =>
        {
            Assert.That(user.TermsAcceptedAtUtc, Is.Null);
            Assert.That(user.TermsVersion, Is.Null);
        });
    }
}
