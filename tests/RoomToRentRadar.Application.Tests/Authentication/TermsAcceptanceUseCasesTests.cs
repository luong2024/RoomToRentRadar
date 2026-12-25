using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Options;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Application.UseCases.Authentication;
using RoomToRentRadar.Application.UseCases.Terms;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadar.Application.Tests.Authentication;

public class TermsAcceptanceUseCasesTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    private InMemoryFakeUserRepository _userRepository = null!;
    private InMemoryFakeTermsAcceptanceRepository _termsRepository = null!;
    private FakeTermsProvider _termsProvider = null!;
    private FakeUnitOfWork _unitOfWork = null!;
    private FixedTimeProvider _timeProvider = null!;

    [SetUp]
    public void SetUp()
    {
        _userRepository = new InMemoryFakeUserRepository();
        _termsRepository = new InMemoryFakeTermsAcceptanceRepository();
        _termsProvider = new FakeTermsProvider();
        _unitOfWork = new FakeUnitOfWork();
        _timeProvider = new FixedTimeProvider(FixedNow);
    }

    [Test]
    public void ComputeDocumentHash_ShouldBeIdenticalForCrlfAndLf()
    {
        var crlf = TermsOptions.ComputeDocumentHash("2026-01", "line1\r\nline2");
        var lf = TermsOptions.ComputeDocumentHash("2026-01", "line1\nline2");
        Assert.That(crlf, Is.EqualTo(lf));
    }

    [Test]
    public void RegisterUser_WhenMissingAllConsents_ShouldThrowLegalAcceptanceRequiredWithAllFields()
    {
        var useCase = new RegisterUserUseCase(
            _userRepository,
            _termsRepository,
            _termsProvider,
            new FakePasswordHasher(),
            _unitOfWork,
            _timeProvider);

        var ex = Assert.ThrowsAsync<LegalAcceptanceRequiredException>(async () =>
            await useCase.ExecuteAsync(new RegisterUserCommand("new@example.com", "Password123", "STUDENT")));

        Assert.Multiple(() =>
        {
            Assert.That(ex!.Errors.ContainsKey("termsAccepted"), Is.True);
            Assert.That(ex.Errors.ContainsKey("privacyAccepted"), Is.True);
            Assert.That(ex.Errors.ContainsKey("ageConfirmed"), Is.True);
        });
    }

    [Test]
    public void LoginWithGoogle_WhenRoleMissingAndVersionOutdated_ShouldThrowLegalVersionMismatchWithBothErrors()
    {
        var verifier = new FakeGoogleIdentityVerifier();
        verifier.SetVerifiedIdentity("tok", new VerifiedGoogleIdentity("sub-1", "u@gmail.com", true));

        var useCase = new LoginWithGoogleUseCase(
            _userRepository,
            new InMemoryFakeRefreshTokenRepository(),
            _termsRepository,
            _termsProvider,
            verifier,
            new FakeTokenService(),
            _unitOfWork,
            _timeProvider);

        var ex = Assert.ThrowsAsync<LegalVersionMismatchException>(async () =>
            await useCase.ExecuteAsync(new LoginWithGoogleCommand(
                "tok",
                Role: null,
                TermsAccepted: true,
                TermsVersion: "2025-01",
                PrivacyAccepted: true,
                PrivacyVersion: "2026-01",
                AgeConfirmed: true)));

        Assert.Multiple(() =>
        {
            Assert.That(ex!.Errors.ContainsKey("role"), Is.True);
            Assert.That(ex.Errors.ContainsKey("termsVersion"), Is.True);
            Assert.That(ex.CurrentTermsVersion, Is.EqualTo("2026-01"));
            Assert.That(ex.CurrentPrivacyVersion, Is.EqualTo("2026-01"));
        });
    }

    [Test]
    public async Task AcceptTermsUseCase_WhenNotNeededButInvalidVersionSent_ShouldThrowMismatch()
    {
        var user = User.RegisterLocalUser(EmailAddress.Create("uptodate@example.com"), "hash", UserRole.Student, FixedNow);
        user.AcceptTerms("2026-01", FixedNow);
        user.AcceptPrivacy("2026-01", FixedNow);
        await _userRepository.AddAsync(user);

        var useCase = new AcceptTermsUseCase(_userRepository, _termsRepository, _termsProvider, _unitOfWork, _timeProvider);
        Assert.ThrowsAsync<LegalVersionMismatchException>(async () =>
            await useCase.ExecuteAsync(new AcceptTermsCommand(
                user.Id,
                TermsAccepted: false,
                TermsVersion: "outdated-v0",
                PrivacyAccepted: false,
                PrivacyVersion: null)));
    }

    [Test]
    public async Task AcceptTermsUseCase_WhenOnlyPrivacyUpdated_ShouldOnlyRecordPrivacyAndClearFlag()
    {
        var user = User.RegisterLocalUser(EmailAddress.Create("u@example.com"), "hash", UserRole.Student, FixedNow);
        user.AcceptTerms("2026-01", FixedNow);
        user.AcceptPrivacy("2025-12", FixedNow);
        await _userRepository.AddAsync(user);

        var useCase = new AcceptTermsUseCase(_userRepository, _termsRepository, _termsProvider, _unitOfWork, _timeProvider);
        var result = await useCase.ExecuteAsync(new AcceptTermsCommand(
            UserId: user.Id,
            TermsAccepted: false,
            TermsVersion: null,
            PrivacyAccepted: true,
            PrivacyVersion: "2026-01",
            PrivacyDocumentHash: FakeTermsProvider.DefaultPrivacyHash));

        Assert.Multiple(() =>
        {
            Assert.That(result.Status.RequiresTermsAcceptance, Is.False);
            Assert.That(result.Status.RequiresPrivacyAcceptance, Is.False);
            Assert.That(result.Status.RequiresLegalAcceptance, Is.False);
            Assert.That(result.Recorded, Has.Count.EqualTo(1));
            Assert.That(result.Recorded[0].DocumentType, Is.EqualTo("PRIVACY"));
        });
    }

    [Test]
    public async Task AcceptTermsUseCase_WhenAdmin_ShouldNoOpAndReturnExemptStatus()
    {
        var admin = User.ProvisionAdminUser(EmailAddress.Create("admin@example.com"), "hash", FixedNow);
        await _userRepository.AddAsync(admin);

        var useCase = new AcceptTermsUseCase(_userRepository, _termsRepository, _termsProvider, _unitOfWork, _timeProvider);
        var result = await useCase.ExecuteAsync(new AcceptTermsCommand(
            UserId: admin.Id,
            TermsAccepted: false,
            TermsVersion: null,
            PrivacyAccepted: false,
            PrivacyVersion: null));

        Assert.Multiple(() =>
        {
            Assert.That(result.Status.RequiresLegalAcceptance, Is.False);
            Assert.That(result.Recorded, Is.Empty);
            Assert.That(_termsRepository.Records, Is.Empty);
        });
    }

    [Test]
    public async Task AcceptTermsUseCase_WhenHybridStateHasRecordButUserUnsynced_ShouldSyncUserAndKeepOriginalAcceptedAt()
    {
        var earlier = FixedNow.AddHours(-2);
        var user = User.RegisterLocalUser(EmailAddress.Create("hybrid@example.com"), "hash", UserRole.Student, earlier);
        user.RecordSuccessfulLogin(FixedNow.AddMinutes(-10));
        await _userRepository.AddAsync(user);

        var current = _termsProvider.GetCurrentTerms();
        await _termsRepository.AddAsync(TermsAcceptanceRecord.Create(
            user.Id, LegalDocumentType.TermsOfService, current.Terms.Version, earlier, TermsAcceptanceSource.ReAcceptance, current.Terms.DocumentHash));
        await _termsRepository.AddAsync(TermsAcceptanceRecord.Create(
            user.Id, LegalDocumentType.PrivacyPolicy, current.Privacy.Version, earlier, TermsAcceptanceSource.ReAcceptance, current.Privacy.DocumentHash));

        var useCase = new AcceptTermsUseCase(_userRepository, _termsRepository, _termsProvider, _unitOfWork, _timeProvider);
        var result = await useCase.ExecuteAsync(new AcceptTermsCommand(
            user.Id,
            TermsAccepted: true,
            TermsVersion: "2026-01",
            PrivacyAccepted: true,
            PrivacyVersion: "2026-01",
            TermsDocumentHash: FakeTermsProvider.DefaultTermsHash,
            PrivacyDocumentHash: FakeTermsProvider.DefaultPrivacyHash));

        Assert.Multiple(() =>
        {
            Assert.That(result.Status.RequiresLegalAcceptance, Is.False);
            Assert.That(user.TermsAcceptedAt, Is.EqualTo(earlier));
            Assert.That(user.PrivacyAcceptedAt, Is.EqualTo(earlier));
            Assert.That(user.UpdatedAt, Is.EqualTo(FixedNow));
            Assert.That(_termsRepository.Records, Has.Count.EqualTo(2));
        });
    }

    [Test]
    public async Task AcceptTermsUseCase_WhenAuditWriteFails_ShouldNeverUpdateUserDocument()
    {
        var user = User.RegisterLocalUser(EmailAddress.Create("auditfail@example.com"), "hash", UserRole.Student, FixedNow);
        await _userRepository.AddAsync(user);

        _unitOfWork.SimulatedSaveChangesException = new InvalidOperationException("Simulated audit container failure");

        var useCase = new AcceptTermsUseCase(_userRepository, _termsRepository, _termsProvider, _unitOfWork, _timeProvider);
        Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await useCase.ExecuteAsync(new AcceptTermsCommand(
                user.Id,
                TermsAccepted: true,
                TermsVersion: "2026-01",
                PrivacyAccepted: true,
                PrivacyVersion: "2026-01",
                TermsDocumentHash: FakeTermsProvider.DefaultTermsHash,
                PrivacyDocumentHash: FakeTermsProvider.DefaultPrivacyHash)));

        Assert.Multiple(() =>
        {
            Assert.That(user.AcceptedTermsVersion, Is.Null);
            Assert.That(user.AcceptedPrivacyVersion, Is.Null);
            Assert.That(user.RequiresLegalAcceptance("2026-01", "2026-01"), Is.True);
        });
    }

    [Test]
    public async Task AcceptTermsUseCase_WhenSameVersionButDocumentHashChanged_ShouldThrowLegalVersionMismatch()
    {
        var user = User.RegisterLocalUser(EmailAddress.Create("hashmismatch@example.com"), "hash", UserRole.Student, FixedNow);
        await _userRepository.AddAsync(user);

        var staleHash = FakeTermsProvider.DefaultTermsHash;
        _termsProvider.TermsContent = "Updated legal content under the same version";

        var useCase = new AcceptTermsUseCase(_userRepository, _termsRepository, _termsProvider, _unitOfWork, _timeProvider);
        var ex = Assert.ThrowsAsync<LegalVersionMismatchException>(async () =>
            await useCase.ExecuteAsync(new AcceptTermsCommand(
                user.Id,
                TermsAccepted: true,
                TermsVersion: "2026-01",
                PrivacyAccepted: true,
                PrivacyVersion: "2026-01",
                TermsDocumentHash: staleHash,
                PrivacyDocumentHash: FakeTermsProvider.DefaultPrivacyHash)));

        Assert.Multiple(() =>
        {
            Assert.That(ex!.Errors.ContainsKey("termsDocumentHash"), Is.True);
            Assert.That(user.AcceptedTermsVersion, Is.Null);
        });
    }

    [Test]
    public async Task AcceptTermsUseCase_WhenVersionUpgradesDuringRetry_ShouldRejectStaleV1AndNotDowngradeUser()
    {
        var user = User.RegisterLocalUser(EmailAddress.Create("hotreload@example.com"), "hash", UserRole.Student, FixedNow);
        await _userRepository.AddAsync(user);

        var saveAttempt = 0;
        _unitOfWork.OnSaveChanges = () =>
        {
            saveAttempt++;
            if (saveAttempt == 1)
            {
                // Simulate concurrent hot-reload from 2026-01 -> 2026-02 and user accepting 2026-02
                _termsProvider.TermsVersion = "2026-02";
                _termsProvider.PrivacyVersion = "2026-02";
                user.AcceptTerms("2026-02", FixedNow.AddSeconds(1));
                user.AcceptPrivacy("2026-02", FixedNow.AddSeconds(1));
                throw new RoomToRentRadar.Application.Exceptions.ConcurrencyConflictException("ETag mismatch");
            }
        };

        var useCase = new AcceptTermsUseCase(_userRepository, _termsRepository, _termsProvider, _unitOfWork, _timeProvider);
        Assert.ThrowsAsync<LegalVersionMismatchException>(async () =>
            await useCase.ExecuteAsync(new AcceptTermsCommand(
                user.Id,
                TermsAccepted: true,
                TermsVersion: "2026-01",
                PrivacyAccepted: true,
                PrivacyVersion: "2026-01",
                TermsDocumentHash: FakeTermsProvider.DefaultTermsHash,
                PrivacyDocumentHash: FakeTermsProvider.DefaultPrivacyHash)));

        Assert.Multiple(() =>
        {
            Assert.That(user.AcceptedTermsVersion, Is.EqualTo("2026-02"));
            Assert.That(user.AcceptedPrivacyVersion, Is.EqualTo("2026-02"));
        });
    }
}
