using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadarUnitTests.Domain;

[TestFixture]
public class UserGoogleAuthTests
{
    private static readonly DateTime Now = new(2026, 12, 7, 10, 0, 0, DateTimeKind.Utc);

    [Test]
    public void RegisterGoogle_PersonalGmailStudent_SetsGoogleProviderAndVerified()
    {
        // BR-AUTH-04a
        var user = User.RegisterGoogle(
            email: "Minh.Student@Gmail.com",
            fullName: "Nguyen Minh",
            ssoSubjectId: "google-sub-001",
            role: UserRole.Student,
            phoneNumber: null,
            studentCode: "dtc235001",
            isIctuHostedDomain: false,
            utcNow: Now);

        Assert.Multiple(() =>
        {
            Assert.That(user.Email.Value, Is.EqualTo("minh.student@gmail.com"));
            Assert.That(user.FullName, Is.EqualTo("Nguyen Minh"));
            Assert.That(user.Role, Is.EqualTo(UserRole.Student));
            Assert.That(user.AuthProvider, Is.EqualTo(AuthProvider.Google));
            Assert.That(user.SsoSubjectId, Is.EqualTo("google-sub-001"));
            Assert.That(user.IsVerified, Is.True);
            Assert.That(user.StudentCode, Is.EqualTo("DTC235001"));
            Assert.That(user.PasswordHash, Is.Null);
        });
    }

    [Test]
    public void RegisterGoogle_IctuHostedDomainStudent_SetsUnifiedGoogleProviderAndDerivesStudentCode()
    {
        // BR-AUTH-04 (T13.6 unified Google Sign-In)
        var user = User.RegisterGoogle(
            email: "dtc235210045@ictu.edu.vn",
            fullName: "Le Thi Lan",
            ssoSubjectId: "google-sub-ictu-1",
            role: UserRole.Student,
            phoneNumber: null,
            studentCode: null,
            isIctuHostedDomain: true,
            utcNow: Now);

        Assert.Multiple(() =>
        {
            Assert.That(user.AuthProvider, Is.EqualTo(AuthProvider.Google));
            Assert.That(user.IsVerified, Is.True);
            Assert.That(user.StudentCode, Is.EqualTo("DTC235210045"));
        });
    }

    [Test]
    public void RegisterGoogle_LandlordWithValidVietnamesePhone_SetsGoogleProviderAndUnverified()
    {
        // BR-AUTH-03, BR-AUTH-04a
        var user = User.RegisterGoogle(
            email: "co.hoa@gmail.com",
            fullName: "Co Hoa",
            ssoSubjectId: "google-sub-ll-1",
            role: UserRole.Landlord,
            phoneNumber: "0912345678",
            studentCode: null,
            isIctuHostedDomain: false,
            utcNow: Now);

        Assert.Multiple(() =>
        {
            Assert.That(user.Role, Is.EqualTo(UserRole.Landlord));
            Assert.That(user.AuthProvider, Is.EqualTo(AuthProvider.Google));
            Assert.That(user.PhoneNumber, Is.EqualTo("0912345678"));
            Assert.That(user.IsVerified, Is.False);
        });
    }

    [Test]
    public void RegisterGoogle_LandlordWithoutPhone_ThrowsDomainValidationException()
    {
        // BR-AUTH-03
        Assert.Throws<DomainValidationException>(() =>
            User.RegisterGoogle(
                email: "landlord@gmail.com",
                fullName: "Chu Tro",
                ssoSubjectId: "google-sub-ll-2",
                role: UserRole.Landlord,
                phoneNumber: null,
                studentCode: null,
                isIctuHostedDomain: false,
                utcNow: Now));
    }

    [Test]
    public void RegisterGoogle_AdminRole_ThrowsForbiddenRoleException()
    {
        // BR-AUTH-02, BR-AUTH-04a
        Assert.Throws<ForbiddenRoleException>(() =>
            User.RegisterGoogle(
                email: "evil@gmail.com",
                fullName: "Not Admin",
                ssoSubjectId: "google-sub-admin",
                role: UserRole.Admin,
                phoneNumber: null,
                studentCode: null,
                isIctuHostedDomain: false,
                utcNow: Now));
    }

    [Test]
    public void LinkGoogleAccount_PendingLandlord_PreservesUnverifiedStatus()
    {
        // BR-AUTH-03, BR-AUTH-04a: linking Google must never auto-verify a pending Landlord.
        var landlord = User.RegisterLocal(
            email: "landlord@gmail.com",
            passwordHash: "hashed-pw",
            fullName: "Chu Tro",
            role: UserRole.Landlord,
            phoneNumber: "0987654321",
            studentCode: null,
            utcNow: Now.AddDays(-1));

        landlord.LinkGoogleAccount("google-sub-ll-9", isIctuHostedDomain: false, studentCode: null, utcNow: Now);

        Assert.Multiple(() =>
        {
            Assert.That(landlord.SsoSubjectId, Is.EqualTo("google-sub-ll-9"));
            Assert.That(landlord.Role, Is.EqualTo(UserRole.Landlord));
            Assert.That(landlord.IsVerified, Is.False);
        });
    }

    [Test]
    public void LinkGoogleAccount_ExistingAdmin_ThrowsForbiddenRoleException()
    {
        // BR-AUTH-02, BR-AUTH-04a: Admin accounts are strictly blocked from Google Sign-In.
        var admin = User.Reconstitute(
            id: "seed-admin",
            email: "admin@gmail.com",
            fullName: "Admin",
            passwordHash: "hashed",
            role: UserRole.Admin,
            authProvider: AuthProvider.Local,
            ssoSubjectId: null,
            phoneNumber: null,
            studentCode: null,
            isVerified: true,
            failedLoginCount: 0,
            lockoutEndUtc: null,
            createdAtUtc: Now.AddDays(-10),
            updatedAtUtc: Now.AddDays(-10));

        Assert.Throws<ForbiddenRoleException>(() =>
            admin.LinkGoogleAccount("google-sub-admin-2", isIctuHostedDomain: false, studentCode: null, utcNow: Now));
    }

    [Test]
    public void LinkGoogleAccount_DifferentExistingSubjectId_ThrowsInvalidTokenException()
    {
        // Anti-hijacking: cannot overwrite an existing linked Google subject with a different subject.
        var student = User.RegisterGoogle(
            email: "student@gmail.com",
            fullName: "Student One",
            ssoSubjectId: "google-sub-original",
            role: UserRole.Student,
            phoneNumber: null,
            studentCode: null,
            isIctuHostedDomain: false,
            utcNow: Now.AddDays(-1));

        Assert.Throws<InvalidTokenException>(() =>
            student.LinkGoogleAccount("google-sub-attacker", isIctuHostedDomain: false, studentCode: null, utcNow: Now));
    }
}
