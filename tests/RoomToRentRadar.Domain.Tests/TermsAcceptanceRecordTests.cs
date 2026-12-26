using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadar.Domain.Tests;

public class TermsAcceptanceRecordTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 6, 1, 10, 0, 0, TimeSpan.Zero);
    private static readonly string ValidHash = new('a', 64);

    [Test]
    public void BuildId_ShouldCanonicalizeCaseAndIncludeDocumentType()
    {
        var userId = Guid.NewGuid();
        var lower = TermsAcceptanceRecord.BuildId(userId, LegalDocumentType.TermsOfService, "2026-v1");
        var upper = TermsAcceptanceRecord.BuildId(userId, LegalDocumentType.TermsOfService, "2026-V1");
        var privacy = TermsAcceptanceRecord.BuildId(userId, LegalDocumentType.PrivacyPolicy, "2026-v1");

        Assert.Multiple(() =>
        {
            Assert.That(lower, Is.EqualTo(upper));
            Assert.That(lower, Is.Not.EqualTo(privacy));
            Assert.That(lower, Is.EqualTo($"{userId:D}:TERMS:2026-v1"));
        });
    }

    [TestCase(".")]
    [TestCase("..")]
    [TestCase(".2026")]
    [TestCase("2026.")]
    [TestCase("2026+1")]
    [TestCase("2026/01")]
    [TestCase("")]
    [TestCase("   ")]
    public void Create_WhenInvalidTermsVersion_ShouldThrow(string invalidVersion)
    {
        Assert.Throws<InvalidUserStateException>(() =>
            TermsAcceptanceRecord.Create(
                Guid.NewGuid(),
                LegalDocumentType.TermsOfService,
                invalidVersion,
                BaseTime,
                TermsAcceptanceSource.LocalRegister,
                ValidHash));
    }

    [Test]
    public void Create_WhenAgeConfirmationUsesWrongVersion_ShouldThrow()
    {
        Assert.Throws<InvalidUserStateException>(() =>
            TermsAcceptanceRecord.Create(
                Guid.NewGuid(),
                LegalDocumentType.AgeConfirmation18Plus,
                "2026-01",
                BaseTime,
                TermsAcceptanceSource.LocalRegister));
    }

    [Test]
    public void Create_WhenAgeConfirmationUsesCanonicalVersion_ShouldSucceed()
    {
        var userId = Guid.NewGuid();
        var record = TermsAcceptanceRecord.Create(
            userId,
            LegalDocumentType.AgeConfirmation18Plus,
            LegalDocumentTypeExtensions.AgeConfirmationVersion,
            BaseTime,
            TermsAcceptanceSource.LocalRegister);

        Assert.Multiple(() =>
        {
            Assert.That(record.Id, Is.EqualTo($"{userId:D}:AGE_18_PLUS:18+"));
            Assert.That(record.DocumentHash, Is.Null);
            Assert.That(record.TermsVersion, Is.EqualTo("18+"));
        });
    }

    [Test]
    public void Create_WhenDocumentHashIsNotSha256Hex_ShouldThrow()
    {
        Assert.Throws<InvalidUserStateException>(() =>
            TermsAcceptanceRecord.Create(
                Guid.NewGuid(),
                LegalDocumentType.TermsOfService,
                "2026-01",
                BaseTime,
                TermsAcceptanceSource.LocalRegister,
                "not-a-valid-hash"));
    }

    [Test]
    public void Reconstitute_WhenCorruptFields_ShouldThrow()
    {
        Assert.Throws<InvalidUserStateException>(() =>
            TermsAcceptanceRecord.Reconstitute(
                "",
                Guid.NewGuid(),
                LegalDocumentType.TermsOfService,
                "2026-01",
                BaseTime,
                TermsAcceptanceSource.LocalRegister));

        Assert.Throws<InvalidUserStateException>(() =>
            TermsAcceptanceRecord.Reconstitute(
                "valid-id",
                Guid.Empty,
                LegalDocumentType.TermsOfService,
                "2026-01",
                BaseTime,
                TermsAcceptanceSource.LocalRegister));

        Assert.Throws<InvalidUserStateException>(() =>
            TermsAcceptanceRecord.Reconstitute(
                "valid-id",
                Guid.NewGuid(),
                (LegalDocumentType)99,
                "2026-01",
                BaseTime,
                TermsAcceptanceSource.LocalRegister));
    }

    [Test]
    public void User_ConfirmAge18Plus_ShouldPreserveOriginalTimestamp()
    {
        var user = User.RegisterLocalUser(EmailAddress.Create("age@example.com"), "hash", UserRole.Student, BaseTime);
        user.ConfirmAge18Plus(BaseTime.AddMinutes(1));
        var original = user.AgeConfirmedAt;

        user.ConfirmAge18Plus(BaseTime.AddDays(5));

        Assert.That(user.AgeConfirmedAt, Is.EqualTo(original));
    }

    [Test]
    public void User_AcceptTerms_ShouldNotMoveUpdatedAtBackwards()
    {
        var user = User.RegisterLocalUser(EmailAddress.Create("time@example.com"), "hash", UserRole.Student, BaseTime);
        var newerLogin = BaseTime.AddHours(3);
        user.RecordSuccessfulLogin(newerLogin);

        user.AcceptTerms("2026-01", BaseTime.AddMinutes(5));

        Assert.Multiple(() =>
        {
            Assert.That(user.TermsAcceptedAt, Is.EqualTo(BaseTime.AddMinutes(5)));
            Assert.That(user.UpdatedAt, Is.EqualTo(newerLogin));
        });
    }

    [Test]
    public void User_Admin_ShouldAlwaysBeExemptFromLegalAcceptanceGate()
    {
        var admin = User.ProvisionAdminUser(EmailAddress.Create("admin@example.com"), "hash", BaseTime);

        Assert.Multiple(() =>
        {
            Assert.That(admin.RequiresTermsAcceptance("2026-01"), Is.False);
            Assert.That(admin.RequiresPrivacyAcceptance("2026-01"), Is.False);
            Assert.That(admin.RequiresLegalAcceptance("2026-01", "2026-01"), Is.False);
        });
    }

    [Test]
    public void User_Reconstitute_ShouldNormalizeBlankVersionsToNull()
    {
        var user = User.Reconstitute(
            id: Guid.NewGuid(),
            email: EmailAddress.Create("legacy@example.com"),
            passwordHash: "hash",
            role: UserRole.Student,
            isActive: true,
            securityStamp: "stamp",
            createdAt: BaseTime,
            updatedAt: BaseTime,
            lastLoginAt: null,
            acceptedTermsVersion: "   ",
            acceptedPrivacyVersion: "");

        Assert.Multiple(() =>
        {
            Assert.That(user.AcceptedTermsVersion, Is.Null);
            Assert.That(user.AcceptedPrivacyVersion, Is.Null);
        });
    }
}
